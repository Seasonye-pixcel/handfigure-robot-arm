using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>Keyboard and mouse observation controls for a desktop camera.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Camera))]
public sealed class FreeObservationCamera : MonoBehaviour
{
    [Header("Movement (Unity units / second)")]
    [Min(0.01f)] public float moveSpeed = 0.5f;
    [Min(1f)] public float fastMultiplier = 3f;

    [Header("Look")]
    [Min(0.01f)] public float mouseSensitivity = 0.12f;
    [Min(1f)] public float keyboardLookSpeed = 60f;

    [Header("Arm clearance")]
    [Tooltip("Root of the robot arm. Its visible renderers define the protected volume.")]
    public Transform observationTarget;
    [Tooltip("Minimum clearance outside the arm's world-space bounding box, in Unity units.")]
    [Min(0.01f)] public float minimumDistance = 0.1f;

    const float ClearanceSkin = 0.001f;
    readonly Vector3[] nearCorners = new Vector3[4];
    Camera viewCamera;
    Transform cachedTarget;
    Renderer[] targetRenderers;

    Vector3 initialPosition;
    Quaternion initialRotation;
    float yaw;
    float pitch;
    bool looking;
    CursorLockMode previousCursorLock;
    bool previousCursorVisible;

    void Awake()
    {
        viewCamera = GetComponent<Camera>();
        initialPosition = transform.position;
        initialRotation = transform.rotation;
        SyncAngles();
    }

    void OnEnable() => SyncAngles();

    void SyncAngles()
    {
        yaw = transform.eulerAngles.y;
        pitch = Mathf.DeltaAngle(0f, transform.eulerAngles.x);
    }

    void Update()
    {
        if (!Application.isFocused)
        {
            ReleaseMouse();
            return;
        }

        var keyboard = Keyboard.current;
        var mouse = Mouse.current;
        if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
        {
            ReleaseMouse();
            return;
        }

        // Let UI text fields receive keyboard input without moving the camera.
        var selected = EventSystem.current != null
            ? EventSystem.current.currentSelectedGameObject : null;
        if (selected != null && (selected.GetComponent<UnityEngine.UI.InputField>() != null
            || selected.GetComponent("TMP_InputField") != null))
        {
            ReleaseMouse();
            return;
        }

        if (looking && (mouse == null || !mouse.rightButton.isPressed))
            ReleaseMouse();

        bool beganLooking = false;
        if (mouse != null && mouse.rightButton.wasPressedThisFrame
            && (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject()))
        {
            previousCursorLock = Cursor.lockState;
            previousCursorVisible = Cursor.visible;
            looking = true;
            beganLooking = true;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            SyncAngles();
        }

        if (keyboard != null && keyboard.rKey.wasPressedThisFrame)
        {
            transform.SetPositionAndRotation(initialPosition, initialRotation);
            SyncAngles();
            return;
        }

        float dt = Time.unscaledDeltaTime;
        Vector2 look = Vector2.zero;
        if (keyboard != null)
        {
            look.x = (Pressed(keyboard.rightArrowKey.isPressed)
                - Pressed(keyboard.leftArrowKey.isPressed)) * keyboardLookSpeed * dt;
            look.y = (Pressed(keyboard.upArrowKey.isPressed)
                - Pressed(keyboard.downArrowKey.isPressed)) * keyboardLookSpeed * dt;
        }
        if (looking && mouse != null && !beganLooking)
            look += mouse.delta.ReadValue() * mouseSensitivity;

        if (look != Vector2.zero)
        {
            yaw += look.x;
            pitch = Mathf.Clamp(pitch - look.y, -85f, 85f);
            transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        if (keyboard == null) return;
        Vector3 movement = new Vector3(
            Pressed(keyboard.dKey.isPressed) - Pressed(keyboard.aKey.isPressed),
            Pressed(keyboard.eKey.isPressed) - Pressed(keyboard.qKey.isPressed),
            Pressed(keyboard.wKey.isPressed) - Pressed(keyboard.sKey.isPressed));
        movement = Vector3.ClampMagnitude(movement, 1f);
        float speed = moveSpeed * ((keyboard.leftShiftKey.isPressed
            || keyboard.rightShiftKey.isPressed) ? fastMultiplier : 1f);
        // WASD follows the viewing direction; Q/E always changes world height.
        MoveWithClearance((transform.right * movement.x + Vector3.up * movement.y
            + transform.forward * movement.z) * speed * dt);
    }

    void MoveWithClearance(Vector3 displacement)
    {
        if (!TryGetSafetyBounds(out Bounds safety))
        {
            transform.position += displacement;
            return;
        }

        Vector3 position = PushOutside(transform.position, safety);
        // Sweep the whole movement, including accelerated or low-frame-rate steps.
        // Remaining movement slides along the boundary instead of sticking to it.
        for (int i = 0; i < 3 && displacement.sqrMagnitude > 0.00000001f; i++)
        {
            float length = displacement.magnitude;
            Vector3 direction = displacement / length;
            if (!safety.IntersectRay(new Ray(position, direction), out float hitDistance)
                || hitDistance > length)
            {
                position += displacement;
                break;
            }
            float travel = Mathf.Max(0f, hitDistance - ClearanceSkin);
            Vector3 normal = NearestFaceNormal(position + direction * hitDistance, safety);
            position += direction * travel;
            displacement -= direction * travel;
            displacement -= normal * Mathf.Min(0f, Vector3.Dot(displacement, normal));
        }
        transform.position = PushOutside(position, safety);
    }

    void LateUpdate()
    {
        // An animated arm can approach a stationary camera, too.
        if (TryGetSafetyBounds(out Bounds safety))
            transform.position = PushOutside(transform.position, safety);
    }

    bool TryGetSafetyBounds(out Bounds safety)
    {
        safety = default;
        if (observationTarget == null) return false;
        if (cachedTarget != observationTarget || targetRenderers == null)
        {
            cachedTarget = observationTarget;
            targetRenderers = observationTarget.GetComponentsInChildren<Renderer>(true);
        }

        bool found = false;
        foreach (Renderer targetRenderer in targetRenderers)
        {
            if (targetRenderer == null || !targetRenderer.enabled
                || !targetRenderer.gameObject.activeInHierarchy) continue;
            if (!found) safety = targetRenderer.bounds;
            else safety.Encapsulate(targetRenderer.bounds);
            found = true;
        }
        if (!found) return false;

        if (viewCamera == null) viewCamera = GetComponent<Camera>();
        // Protect the near-plane corners even if clip distance/FOV is changed later.
        viewCamera.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f),
            viewCamera.nearClipPlane, Camera.MonoOrStereoscopicEye.Mono, nearCorners);
        float clearance = Mathf.Max(0.01f, minimumDistance);
        foreach (Vector3 corner in nearCorners)
            clearance = Mathf.Max(clearance, corner.magnitude + ClearanceSkin);
        safety.Expand(clearance * 2f);
        return true;
    }

    static Vector3 PushOutside(Vector3 position, Bounds safety)
    {
        if (!safety.Contains(position)) return position;
        Vector3 normal = NearestFaceNormal(position, safety);
        Vector3 face = safety.center + Vector3.Scale(safety.extents, normal);
        return position + normal * (Vector3.Dot(face - position, normal) + ClearanceSkin);
    }

    static Vector3 NearestFaceNormal(Vector3 position, Bounds safety)
    {
        Vector3 offset = position - safety.center;
        Vector3 extents = safety.extents;
        float x = Mathf.Abs(extents.x - Mathf.Abs(offset.x));
        float y = Mathf.Abs(extents.y - Mathf.Abs(offset.y));
        float z = Mathf.Abs(extents.z - Mathf.Abs(offset.z));
        if (x <= y && x <= z) return offset.x < 0f ? Vector3.left : Vector3.right;
        if (y <= z) return offset.y < 0f ? Vector3.down : Vector3.up;
        return offset.z < 0f ? Vector3.back : Vector3.forward;
    }

    static float Pressed(bool pressed) => pressed ? 1f : 0f;

    void ReleaseMouse()
    {
        if (!looking) return;
        looking = false;
        Cursor.lockState = previousCursorLock;
        Cursor.visible = previousCursorVisible;
    }

    void OnApplicationFocus(bool focused)
    {
        if (!focused) ReleaseMouse();
    }

    void OnDisable() => ReleaseMouse();
}
