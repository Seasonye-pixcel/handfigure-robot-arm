using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Owns the optional local inference process and the control-mode UI.</summary>
public sealed class GestureSessionController : MonoBehaviour
{
    public GestureReceiver receiver;
    public FreeObservationCamera observationCamera;
    public GameObject menuPanel;
    public GameObject previewPanel;
    public GameObject observationHud;
    public Button enableButton;
    public Button observeButton;
    public Button changeModeButton;
    public Button stopButton;
    public TMP_Dropdown cameraDropdown;
    public TMP_Text statusText;
    public TMP_Text menuMessage;
    public TMP_Text gestureText;
    public TMP_Text confidenceText;
    public RawImage cameraPreview;

    public bool IsGestureRunning { get; private set; }
    public bool IsStarting { get; private set; }
    public string Status { get; private set; } = "Choose a control mode";

    Process worker;
    WebCamTexture webcam;
    Texture2D captureTexture;
    Color32[] cameraPixels;
    WebCamDevice[] cameraDevices;
    Task sendFrameTask;
    bool modelReady;
    float lastSentFrameAt;
    readonly object messageLock = new object();
    string pendingFrame;
    string pendingEvent;
    string lastWorkerError;
    float launchedAt;
    float lastFrameAt;

    [Serializable]
    sealed class WorkerMessage
    {
        public string state;
        public string message;
        public int gesture;
        public string label;
        public float confidence;
        public bool hand;
        public bool stable;
    }

    void Awake()
    {
        enableButton.onClick.AddListener(EnableGestureRecognition);
        observeButton.onClick.AddListener(ContinueWithoutGestures);
        changeModeButton.onClick.AddListener(ShowModeSelection);
        stopButton.onClick.AddListener(ContinueWithoutGestures);
        receiver.SetControlEnabled(false);
        RefreshCameras();
    }

    void Start() => ShowModeSelection();

    public void ShowModeSelection()
    {
        StopWorker();
        RefreshCameras();
        menuPanel.SetActive(true);
        observationHud.SetActive(false);
        previewPanel.SetActive(false);
        observationCamera.enabled = false;
        menuMessage.text = "Your camera stays off until you enable gesture recognition.";
        menuMessage.color = new Color32(173, 192, 206, 255);
        SetStatus("Choose a control mode");
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    public void ContinueWithoutGestures()
    {
        StopWorker();
        menuPanel.SetActive(false);
        observationHud.SetActive(true);
        previewPanel.SetActive(false);
        observationCamera.enabled = true;
        SetStatus("Observation mode  /  Camera off");
    }

    public void EnableGestureRecognition()
    {
        StopWorker();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        string directory = Path.Combine(Application.streamingAssetsPath, "GestureRecognition");
        string runtime = Path.Combine(directory, "runtime", "python.exe");
#if UNITY_EDITOR
        runtime = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "GestureRuntime", "python.exe"));
#endif
        string script = Path.Combine(directory, "gesture_worker.py");
        cameraDevices = WebCamTexture.devices;
        if (cameraDevices.Length == 0 || cameraDropdown.value >= cameraDevices.Length)
        {
            ShowFailure("No camera is available. Connect a webcam, check Windows camera permissions, then select Control mode to retry.");
            return;
        }
        if (!File.Exists(runtime) || !File.Exists(script))
        {
            ShowFailure("Gesture runtime is missing. Restore GestureRuntime and the GestureRecognition assets, then try again.");
            return;
        }
        if (!string.IsNullOrEmpty(receiver.ListenerError) || !receiver.IsListening)
        {
            ShowFailure(receiver.ListenerError ?? "Gesture receiver is not ready. Please restart Play mode.");
            return;
        }
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = runtime,
                Arguments = "-u \"" + script + "\" --port " + receiver.port + " --threshold "
                    + receiver.minConfidence.ToString(CultureInfo.InvariantCulture),
                WorkingDirectory = directory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true
            };
            start.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            start.EnvironmentVariables["PYTHONDONTWRITEBYTECODE"] = "1";
            worker = new Process { StartInfo = start };
            worker.OutputDataReceived += ReadOutput;
            worker.ErrorDataReceived += ReadError;
            worker.Start();
            worker.BeginOutputReadLine();
            worker.BeginErrorReadLine();
            webcam = new WebCamTexture(cameraDevices[cameraDropdown.value].name, 640, 480, 30);
            webcam.Play();
            launchedAt = lastFrameAt = Time.realtimeSinceStartup;
            IsStarting = true;
            menuPanel.SetActive(false);
            observationHud.SetActive(true);
            previewPanel.SetActive(true);
            observationCamera.enabled = true;
            cameraPreview.texture = webcam;
            cameraPreview.uvRect = new Rect(1f, 0f, -1f, 1f);
            gestureText.text = "Waiting for camera...";
            confidenceText.text = "Hold one gesture steadily to activate it.";
            SetStatus("Starting camera and gesture model...");
        }
        catch (Exception error) { ShowFailure("Could not start recognition: " + error.Message); }
#else
        ShowFailure("The bundled gesture runtime supports Windows desktop builds.");
#endif
    }

    void ReadOutput(object sender, DataReceivedEventArgs args)
    {
        if (string.IsNullOrEmpty(args.Data)) return;
        lock (messageLock)
        {
            // Retain only the latest recognition result.
            if (args.Data.StartsWith("{\"state\":\"frame\"")) pendingFrame = args.Data;
            else pendingEvent = args.Data;
        }
    }

    void ReadError(object sender, DataReceivedEventArgs args)
    {
        if (string.IsNullOrEmpty(args.Data)) return;
        lock (messageLock) lastWorkerError = args.Data;
    }

    void Update()
    {
        if (worker == null) return;
        SendCameraFrame();
        string frame;
        string notification;
        lock (messageLock)
        {
            frame = pendingFrame;
            notification = pendingEvent;
            pendingFrame = pendingEvent = null;
        }
        if (notification != null && !ApplyMessage(notification)) return;
        if (frame != null && !ApplyMessage(frame)) return;
        if (worker == null) return;
        if (worker.HasExited)
        {
            string detail;
            lock (messageLock) detail = lastWorkerError;
            ShowFailure("Gesture recognition stopped. " + (detail ?? "Try enabling the camera again."));
        }
        else if (IsStarting && Time.realtimeSinceStartup - launchedAt > 30f)
            ShowFailure(modelReady ? "The camera did not provide frames. Close other camera apps, check Windows camera permissions, or select another camera."
                : "Gesture startup timed out. Please try enabling recognition again.");
        else if (IsGestureRunning && Time.realtimeSinceStartup - lastFrameAt > 5f)
            ShowFailure("Camera frames stopped arriving. Reconnect the camera and try again.");
    }

    bool ApplyMessage(string json)
    {
        WorkerMessage message;
        try { message = JsonUtility.FromJson<WorkerMessage>(json); }
        catch (Exception) { return true; }
        if (message == null) return true;
        if (message.state == "loading" || message.state == "tracking" || message.state == "opening")
            SetStatus(message.message);
        if (message.state == "error")
        {
            ShowFailure(message.message);
            return false;
        }
        if (message.state == "ready")
        {
            modelReady = true;
            SetStatus("Waiting for camera frames...");
        }
        if (message.state == "frame")
        {
            IsStarting = false;
            IsGestureRunning = true;
            lastFrameAt = Time.realtimeSinceStartup;
            if (!receiver.ControlsEnabled) receiver.SetControlEnabled(true);
            SetStatus("Gesture recognition active  /  " + cameraDevices[cameraDropdown.value].name);
        }
        if (message.state != "frame") return true;
        gestureText.text = !message.hand ? "No hand detected" : GestureName(message.label);
        confidenceText.text = !message.hand ? "Place one hand in view. The arm will hold position."
            : (message.confidence * 100f).ToString("F0") + "% confidence  /  "
                + (message.stable && message.gesture == 0 ? "Hold position"
                    : receiver.ActiveGesture != 0 ? "Command active" : message.stable ? "Stabilizing..." : "Hold steady...");
        return true;
    }

    static string GestureName(string gesture)
    {
        switch (gesture)
        {
            case "palm": return "Open palm  /  Hold position";
            case "fist": return "Fist  /  Close gripper";
            case "one": return "One finger  /  Approach";
            case "two": return "Two fingers  /  Return home";
            case "thumb": return "Thumb  /  Open gripper";
            default: return "Hold a gesture in view";
        }
    }

    void ShowFailure(string message)
    {
        StopWorker();
        menuPanel.SetActive(true);
        observationHud.SetActive(false);
        previewPanel.SetActive(false);
        observationCamera.enabled = false;
        menuMessage.text = message;
        menuMessage.color = new Color32(255, 197, 120, 255);
        SetStatus("Camera unavailable  /  You can continue without gestures");
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    void SetStatus(string text)
    {
        Status = text;
        statusText.text = text;
    }

    void RefreshCameras()
    {
        cameraDevices = WebCamTexture.devices;
        int previous = cameraDropdown.value;
        var names = new System.Collections.Generic.List<string>();
        foreach (var device in cameraDevices) names.Add(device.name);
        if (names.Count == 0) names.Add("No camera connected");
        cameraDropdown.ClearOptions();
        cameraDropdown.AddOptions(names);
        cameraDropdown.value = Mathf.Clamp(previous, 0, names.Count - 1);
    }

    void SendCameraFrame()
    {
        if (!modelReady || webcam == null || !webcam.isPlaying || !webcam.didUpdateThisFrame
            || webcam.width <= 16 || webcam.height <= 16 || Time.realtimeSinceStartup - lastSentFrameAt < 0.08f
            || (sendFrameTask != null && !sendFrameTask.IsCompleted)) return;
        if (captureTexture == null || captureTexture.width != webcam.width || captureTexture.height != webcam.height)
        {
            if (captureTexture != null) Destroy(captureTexture);
            captureTexture = new Texture2D(webcam.width, webcam.height, TextureFormat.RGB24, false);
            cameraPixels = new Color32[webcam.width * webcam.height];
        }
        webcam.GetPixels32(cameraPixels);
        cameraPreview.uvRect = new Rect(1f, webcam.videoVerticallyMirrored ? 1f : 0f,
            -1f, webcam.videoVerticallyMirrored ? -1f : 1f);
        cameraPreview.rectTransform.localEulerAngles = new Vector3(0f, 0f, -webcam.videoRotationAngle);
        captureTexture.SetPixels32(cameraPixels);
        captureTexture.Apply(false, false);
        string frame = Convert.ToBase64String(captureTexture.EncodeToJPG(70));
        string json = "{\"frame\":\"" + frame + "\",\"rotation\":" + webcam.videoRotationAngle
            + ",\"flip\":" + (webcam.videoVerticallyMirrored ? "true" : "false") + "}";
        var input = worker.StandardInput;
        sendFrameTask = Task.Run(() =>
        {
            try { input.WriteLine(json); input.Flush(); }
            catch (Exception) { /* Process exit and frame timeout are handled on the main thread. */ }
        });
        lastSentFrameAt = Time.realtimeSinceStartup;
    }

    void StopWorker()
    {
        if (receiver != null) receiver.SetControlEnabled(false);
        IsStarting = IsGestureRunning = false;
        modelReady = false;
        if (cameraPreview != null)
        {
            cameraPreview.texture = null;
            cameraPreview.uvRect = new Rect(0f, 0f, 1f, 1f);
            cameraPreview.rectTransform.localEulerAngles = Vector3.zero;
        }
        if (webcam != null)
        {
            webcam.Stop();
            Destroy(webcam);
            webcam = null;
        }
        if (worker != null)
        {
            try
            {
                if (!worker.HasExited)
                {
                    if (sendFrameTask != null && !sendFrameTask.IsCompleted && !sendFrameTask.Wait(100))
                    {
                        worker.Kill();
                    }
                    else
                    {
                        worker.StandardInput.WriteLine("stop");
                        worker.StandardInput.Flush();
                        worker.StandardInput.Close();
                    }
                    if (!worker.WaitForExit(400)) worker.Kill();
                }
            }
            catch (Exception) { try { if (!worker.HasExited) worker.Kill(); } catch (Exception) { } }
            finally
            {
                worker.OutputDataReceived -= ReadOutput;
                worker.ErrorDataReceived -= ReadError;
                worker.Dispose();
                worker = null;
            }
        }
        lock (messageLock) { pendingEvent = pendingFrame = lastWorkerError = null; }
        sendFrameTask = null;
        if (captureTexture != null) { Destroy(captureTexture); captureTexture = null; }
        cameraPixels = null;
        if (cameraPreview != null) cameraPreview.texture = null;
    }

    void OnDisable() => StopWorker();
    void OnApplicationQuit() => StopWorker();
}
