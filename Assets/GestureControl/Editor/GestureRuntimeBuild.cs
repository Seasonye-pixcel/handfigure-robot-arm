using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>Copy the private Python runtime into a Windows build's StreamingAssets.</summary>
public sealed class GestureRuntimeBuild : IPreprocessBuildWithReport, IPostprocessBuildWithReport
{
    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report)
    {
        if (report.summary.platform != BuildTarget.StandaloneWindows64) return;
        string runtime = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "GestureRuntime"));
        if (!File.Exists(Path.Combine(runtime, "python.exe")))
            throw new BuildFailedException("GestureRuntime/python.exe is missing. Restore the gesture runtime before building.");
    }

    public void OnPostprocessBuild(BuildReport report)
    {
        if (report.summary.platform != BuildTarget.StandaloneWindows64) return;
        string source = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "GestureRuntime"));
        string output = report.summary.outputPath;
        string destination = Path.Combine(Path.GetDirectoryName(output),
            Path.GetFileNameWithoutExtension(output) + "_Data", "StreamingAssets", "GestureRecognition", "runtime");
        CopyDirectory(source, destination);
    }

    static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
        foreach (string directory in Directory.GetDirectories(source))
        {
            if (Path.GetFileName(directory) == "__pycache__") continue;
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }
    }
}
