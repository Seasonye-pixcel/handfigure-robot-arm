using UnityEngine;

/// <summary>
/// Attach to the arm root (armwithout). Applies the same XDrive settings
/// to every joint's ArticulationBody.
///
/// Why this exists: something in this project resets the Inspector drive
/// values (Stiffness / Damping / Force Limit) when Play starts, even
/// though the scene is saved. Setting the drives from code every physics
/// frame guarantees they stick, whatever resets them.
/// </summary>
public class ArmDriveSetup : MonoBehaviour
{
    public float stiffness = 1000f;
    public float damping = 100f;
    public float forceLimit = 1000f;

    void Start()
    {
        ApplyDrives();
    }

    void FixedUpdate()
    {
        ApplyDrives();
    }

    void ApplyDrives()
    {
        foreach (var body in GetComponentsInChildren<ArticulationBody>())
        {
            var drive = body.xDrive;
            drive.stiffness = stiffness;
            drive.damping = damping;
            drive.forceLimit = forceLimit;
            body.xDrive = drive;
        }
    }
}
