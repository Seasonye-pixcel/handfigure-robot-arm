using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

/// <summary>
/// Unity twin of robot_gesture_control.py (the physical-arm controller).
/// Listens for gesture UDP packets from the recognition program on
/// 127.0.0.1:5005, one JSON object per datagram:
///   {"gesture": 1, "confidence": 0.94}
///
/// Confirmed gesture table (from robot_gesture_control.py):
///   1 = FIST  / CLOSE   -> gripper close
///   2 = ONE   / APPROACH -> move to approach pose
///   3 = TWO   / RETURN  -> move to home pose
///   4 = THUMB / OPEN    -> gripper open
///   0 = no gesture (or confidence too low) -> hold
///
/// Control logic mirrors the Python code:
///   - confidence threshold 0.75
///   - a gesture must be stable for 0.4 s before it activates
///   - no packet for 1.0 s -> hold (stop stepping)
///   - movement steps every 0.1 s toward the target pose
/// Note: the Python code uses a 0.35 s timeout, but that is shorter
/// than the 0.4 s stability window, so a sparse or bursty packet
/// stream can never activate (the candidate is cleared before it
/// becomes stable). The timeout here must stay longer than
/// stableSeconds.
///
/// Do NOT run robot_gesture_control.py at the same time as Unity:
/// both bind UDP port 5005, only one can own it.
///
/// Attach to the arm root (armwithout), together with ArmDriveSetup.
/// Drag each link's ArticulationBody into the matching field.
/// HOME pose = the arm's targets when Play starts. APPROACH pose =
/// home + the offsets below; tune them in the Inspector.
/// Physical axes (confirmed 2026-11-30, corrected order): B = base,
/// Y = shoulder, Z = wrist, in order from root to tip; elbow has no
/// physical counterpart in the gesture scheme and stays at home.
/// APPROACH deltas from robot_gesture_control.py: B +10, Y +83, Z -10;
/// verified 2026-11-30: only the wrist (closest to the gripper)
/// rotates opposite to the servo direction, so only its sign flips.
/// </summary>
public class GestureReceiver : MonoBehaviour
{
    [Header("UDP")]
    public int port = 5005;

    public bool ControlsEnabled { get; private set; }
    public bool IsListening { get { return isListening; } }
    public string ListenerError { get { return listenerError; } }
    public int ActiveGesture { get { return active; } }
    public float LastConfidence { get; private set; }
    volatile bool isListening;
    volatile string listenerError;

    public void SetControlEnabled(bool enabled)
    {
        ControlsEnabled = enabled;
        candidate = active = 0;
        candidateSince = stepTimer = 0f;
        lastPacketTime = -100f;
        LastConfidence = 0f;
        lock (queueLock) queue.Clear();
    }

    [Header("Filtering (same as robot_gesture_control.py, except Timeout)")]
    public float minConfidence = 0.75f;
    public float stableSeconds = 0.4f;
    public float timeoutSeconds = 1.0f; // must stay longer than Stable Seconds, see note above
    public float stepSeconds = 0.1f;

    [Header("Debug")]
    public bool debugLog = true; // logs every received gesture + activation to the Console

    [Header("Manual test (bypasses UDP)")]
    [Tooltip("Set to 1-4 during Play to pretend that gesture is arriving steadily. 0 = off (use UDP).")]
    public int testGesture = 0;

    [Header("Joints (drag the link GameObjects here)")]
    public ArticulationBody baseJoint;      // Revolute 13, high_base_1
    public ArticulationBody shoulderJoint;  // Revolute 12, ARM1_1
    public ArticulationBody elbowJoint;     // Revolute 2, arm2_1
    public ArticulationBody wristJoint;     // Revolute 3, arm3_1
    public ArticulationBody gripperJointA;  // Revolute 4, s_connect_rod1_1
    public ArticulationBody gripperJointB;  // Revolute 7, s_connect_rod2_1

    [Header("Home pose (deg) — set to the physical arm's initial angles")]
    [Tooltip("Off: home is captured from the scene pose at Play start. On: home is these angles (URDF joint angles, degrees).")]
    public bool useCustomHomePose = false;
    public float homeBase = 0f;
    public float homeShoulder = 0f;
    public float homeElbow = 0f;
    public float homeWrist = 0f;

    [Header("Gripper (deg)")]
    // 注意：实测这个夹爪是反的——0° 是合拢，±45° 是张开，
    // 和原来假设的（0° 张开、45° 合拢）正好相反。
    public float gripperOpenAngle = 45f;
    public float gripperClosedAngle = 0f;
    public float gripperSpeed = 45f;        // deg/s, same as T axis in Python

    [Header("Approach pose: offsets from home (deg) — tune in Inspector")]
    // 实体臂对应关系（2026-11-30 同学确认，顺序从根部到末端是 B、Y、Z）：
    // B = base（根部）、Y = shoulder（第一关节）、Z = wrist（夹爪前最后一个关节）。
    // B 和 Y 在 ONE 手势里同向增大，Z 反向，与 py 文件一致。
    // elbow 在实体臂手势控制里没有对应轴，保持 home 不动。
    // 偏移量按 robot_gesture_control.py 的 APPROACH 目标换算：
    // B 90→100 (+10)、Y 90→173 (+83)、Z 90→80 (−10)。
    // 方向实测结论（2026-11-30，最终确认）：只有最靠近夹爪的腕关节
    // 与舵机方向相反；base 和 shoulder 与舵机同向。所以只有 wrist
    // 一项的符号取反（Z 90→80 是 −10，Unity 里取 +10）。
    public float approachBase = 10f;
    public float approachShoulder = 83f;
    public float approachElbow = 0f;
    public float approachWrist = 10f;

    [Header("Pose step speeds (deg/s)")]
    public float baseSpeed = 4f;       // B 轴速度 4°/s
    public float shoulderSpeed = 30f;  // Y 轴速度 30°/s
    public float elbowSpeed = 30f;     // elbow 不参与手势动作
    public float wristSpeed = 3.3f;    // Z 轴速度 3.3°/s

    [Serializable]
    class GestureMessage
    {
        public int gesture;
        public float confidence;
    }

    // Joint order used everywhere below: base, shoulder, elbow, wrist, gripA, gripB.
    ArticulationBody[] joints;
    float[] home;      // targets captured at Play start
    float[] approach;  // home + offsets (gripper joints unchanged)
    float[] speeds;    // deg/s per joint

    UdpClient udp;
    Thread listenerThread;
    readonly Queue<GestureMessage> queue = new Queue<GestureMessage>();
    readonly object queueLock = new object();

    int candidate = 0, active = 0;
    float candidateSince = 0f, lastPacketTime = -100f, stepTimer = 0f;

    void Start()
    {
        joints = new[] { baseJoint, shoulderJoint, elbowJoint, wristJoint, gripperJointA, gripperJointB };
        speeds = new[] { baseSpeed, shoulderSpeed, elbowSpeed, wristSpeed, gripperSpeed, gripperSpeed };
        home = new float[joints.Length];
        approach = new float[joints.Length];
        float[] offsets = { approachBase, approachShoulder, approachElbow, approachWrist, 0f, 0f };
        float[] customHome = { homeBase, homeShoulder, homeElbow, homeWrist, 0f, 0f };
        for (int i = 0; i < joints.Length; i++)
        {
            if (joints[i] == null) { home[i] = 0f; approach[i] = offsets[i]; continue; }
            // Play 开始时 xDrive.target 会被重置为 0，不能用它当初始姿态；
            // 默认用关节当前真实角度（jointPosition 是弧度，转成度）当 home，并写回 drive.target。
            // 勾上 useCustomHomePose 后，改用上面填的实体臂初始角度。
            home[i] = useCustomHomePose ? customHome[i] : joints[i].jointPosition[0] * Mathf.Rad2Deg;
            var drive = joints[i].xDrive;
            drive.target = Mathf.Clamp(home[i], drive.lowerLimit, drive.upperLimit);
            joints[i].xDrive = drive;
            approach[i] = home[i] + offsets[i];
            if (debugLog) Debug.Log("[GestureReceiver] home[" + i + "] = " + home[i]);
        }

        listenerThread = new Thread(ListenLoop) { IsBackground = true };
        listenerThread.Start();
    }

    void ListenLoop()
    {
        try
        {
            udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
            isListening = true;
            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
            while (true)
            {
                byte[] data = udp.Receive(ref remote);
                string line = Encoding.UTF8.GetString(data).Trim();
                if (line.Length == 0) continue;
                try
                {
                    var msg = JsonUtility.FromJson<GestureMessage>(line);
                    if (msg.gesture < 0 || msg.gesture > 4 || float.IsNaN(msg.confidence)
                        || float.IsInfinity(msg.confidence) || msg.confidence < 0f || msg.confidence > 1f)
                        continue;
                    lock (queueLock) { queue.Clear(); queue.Enqueue(msg); }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[GestureReceiver] bad packet: " + line + " (" + e.Message + ")");
                }
            }
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.Interrupted)
        {
            // Expected: OnDestroy closed the socket when Play stopped.
        }
        catch (ObjectDisposedException)
        {
            // Expected: socket closed during shutdown.
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            listenerError = "UDP port " + port + " is already in use. Close other gesture receivers and restart Play mode.";
            Debug.LogWarning("[GestureReceiver] port " + port + " is already in use — is robot_gesture_control.py still running? Close it and press Play again.");
        }
        catch (Exception e)
        {
            listenerError = e.Message;
            Debug.LogWarning("[GestureReceiver] listener stopped: " + e.Message);
        }
        finally { isListening = false; }
    }

    void Update()
    {
        GestureMessage msg = null;
        lock (queueLock)
        {
            while (queue.Count > 0) msg = queue.Dequeue(); // keep only the newest
        }
        if (!ControlsEnabled) return;
        float now = Time.time;
        if (testGesture >= 1 && testGesture <= 4)
        {
            // Manual test from the Inspector: bypass UDP, pretend this gesture is arriving steadily.
            lastPacketTime = now;
            if (testGesture != candidate)
            {
                candidate = testGesture;
                candidateSince = now;
                active = 0;
                if (debugLog) Debug.Log("[GestureReceiver] test gesture " + testGesture);
            }
        }
        else if (msg != null)
        {
            LastConfidence = msg.confidence;
            lastPacketTime = now;
            int g = (msg.confidence >= minConfidence && msg.gesture >= 1 && msg.gesture <= 4)
                ? msg.gesture : 0;
            if (g != candidate)
            {
                candidate = g;
                candidateSince = now;
                active = 0; // gesture changed -> stop until the new one is stable
                if (debugLog) Debug.Log("[GestureReceiver] gesture " + g + " received (raw " + msg.gesture + ", conf " + msg.confidence + ")");
            }
        }
        if (now - lastPacketTime > timeoutSeconds)
        {
            candidate = 0;
            active = 0; // no fresh packets -> hold
        }
        if (candidate != 0 && active == 0 && now - candidateSince >= stableSeconds)
        {
            active = candidate;
            if (debugLog) Debug.Log("[GestureReceiver] gesture " + active + " active");
        }
        if (active != 0)
        {
            stepTimer += Time.deltaTime;
            if (stepTimer >= stepSeconds)
            {
                stepTimer = 0f;
                Step(active);
            }
        }
    }

    // Move every joint one step toward the active gesture's goals.
    // NaN in a goal slot means "leave this joint alone".
    void Step(int gesture)
    {
        float[] goals = new float[joints.Length];
        for (int i = 0; i < goals.Length; i++) goals[i] = float.NaN;
        switch (gesture)
        {
            case 1: // FIST / CLOSE
                goals[4] = gripperClosedAngle;
                goals[5] = -gripperClosedAngle;
                break;
            case 4: // THUMB / OPEN
                goals[4] = gripperOpenAngle;
                goals[5] = -gripperOpenAngle;
                break;
            case 2: // ONE / APPROACH
                goals[0] = approach[0];
                goals[1] = approach[1];
                goals[2] = approach[2];
                goals[3] = approach[3];
                break;
            case 3: // TWO / RETURN
                goals[0] = home[0];
                goals[1] = home[1];
                goals[2] = home[2];
                goals[3] = home[3];
                break;
        }
        for (int i = 0; i < joints.Length; i++)
        {
            if (joints[i] == null || float.IsNaN(goals[i])) continue;
            var drive = joints[i].xDrive;
            float delta = Mathf.Clamp(goals[i] - drive.target, -speeds[i] * stepSeconds, speeds[i] * stepSeconds);
            drive.target = Mathf.Clamp(drive.target + delta, drive.lowerLimit, drive.upperLimit);
            joints[i].xDrive = drive;
        }
    }

    void OnDestroy()
    {
        try { udp?.Close(); } catch { }
    }
}
