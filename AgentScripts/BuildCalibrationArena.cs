using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Editor authoring entry point for the selected engineering-calibration concept.</summary>
public static class BuildCalibrationArena
{
    const string Folder = "Assets/Environment/CalibrationArena";
    static Transform root;
    static Material xAxis, yAxis, zAxis;
    static readonly Color TextColor = new Color(0.10f, 0.22f, 0.36f);

    public static object Build()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Exit Play mode before authoring the arena.");
        if (GameObject.Find("CalibrationTestArena") != null)
            return "CalibrationTestArena already exists; edit that hierarchy in place.";
        var arm = GameObject.Find("armwithout");
        var camera = Camera.main;
        if (arm == null || camera == null) throw new InvalidOperationException("Arm or main camera missing.");
        var baseRenderer = arm.GetComponentsInChildren<Renderer>().OrderBy(r => r.bounds.min.y).First();
        Vector3 origin = new Vector3(baseRenderer.bounds.center.x, baseRenderer.bounds.min.y - 0.0002f,
            baseRenderer.bounds.center.z);

        EnsureFolder("Assets/Environment");
        EnsureFolder(Folder);
        EnsureFolder(Folder + "/Materials");
        EnsureFolder(Folder + "/Meshes");
        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Add engineering calibration arena");
        var arena = new GameObject("CalibrationTestArena");
        Undo.RegisterCreatedObjectUndo(arena, "Add engineering calibration arena");
        root = arena.transform;
        root.position = origin;

        var floor = Material("Floor", new Color(0.69f, 0.73f, 0.77f), false, 0f, 0.23f);
        var wall = Material("WallPanels", new Color(0.77f, 0.80f, 0.83f), false, 0f, 0.20f);
        var frame = Material("SteelFrame", new Color(0.37f, 0.43f, 0.49f), false, 0.6f, 0.38f);
        var hardware = Material("Fasteners", new Color(0.58f, 0.62f, 0.67f), false, 0.75f, 0.45f);
        var ground = Material("StudioGround", new Color(0.31f, 0.35f, 0.40f), false, 0f, 0.12f);
        xAxis = Material("AxisX", new Color(0.77f, 0.16f, 0.12f), true);
        yAxis = Material("AxisY", new Color(0.13f, 0.46f, 0.20f), true);
        zAxis = Material("AxisZ", new Color(0.12f, 0.32f, 0.76f), true);

        Transform solids = Group("Enclosure");
        Box("FloorSlab", solids, new Vector3(0, -0.02f, 0), new Vector3(1.27f, 0.04f, 1.27f), floor, true);
        Box("RearWall", solids, new Vector3(0, 0.325f, 0.6175f), new Vector3(1.27f, 0.65f, 0.035f), wall, true);
        Box("LeftWall", solids, new Vector3(-0.6175f, 0.325f, 0), new Vector3(0.035f, 0.65f, 1.20f), wall, true);
        Box("RightWall", solids, new Vector3(0.6175f, 0.325f, 0), new Vector3(0.035f, 0.65f, 1.20f), wall, true);
        Box("FrontRetainingLip", solids, new Vector3(0, 0.03f, -0.6175f), new Vector3(1.27f, 0.06f, 0.035f), wall, true);

        Transform steel = Group("StructuralFrame");
        foreach (float x in new[] { -0.625f, 0.625f })
        {
            foreach (float z in new[] { -0.625f, 0.625f })
                Box("CornerPost", steel, new Vector3(x, 0.3275f, z), new Vector3(0.026f, 0.675f, 0.026f), frame, false);
            Box("SideTopRail", steel, new Vector3(x, 0.656f, 0), new Vector3(0.026f, 0.018f, 1.27f), frame, false);
        }
        Box("RearTopRail", steel, new Vector3(0, 0.656f, 0.625f), new Vector3(1.27f, 0.018f, 0.026f), frame, false);
        Box("FrontBaseRail", steel, new Vector3(0, 0.026f, -0.637f), new Vector3(1.27f, 0.052f, 0.012f), frame, false);
        foreach (float x in new[] { -0.625f, 0.625f })
            foreach (float y in new[] { 0.08f, 0.34f, 0.60f })
                Screw(steel, new Vector3(x, y, -0.640f), hardware);
        foreach (float x in new[] { -0.40f, 0f, 0.40f })
            Screw(steel, new Vector3(x, 0.027f, -0.645f), hardware);

        Transform grid = Group("CoordinateGrids");
        Grid("FloorGrid", grid, new Vector3(0, 0.0010f, 0), Vector3.right, Vector3.forward, Vector3.up, -0.60f, 0.60f, 0, false);
        Grid("RearGrid", grid, new Vector3(0, 0, 0.5990f), Vector3.right, Vector3.up, Vector3.back, -0.60f, 0.60f, 0.65f, true);
        Grid("LeftGrid", grid, new Vector3(-0.5990f, 0, 0), Vector3.forward, Vector3.up, Vector3.right, -0.60f, 0.60f, 0.65f, true);
        Grid("RightGrid", grid, new Vector3(0.5990f, 0, 0), Vector3.forward, Vector3.up, Vector3.left, -0.60f, 0.60f, 0.65f, true);

        Transform axes = Group("CoordinateAxes");
        var axesMesh = new MeshWriter(3);
        axesMesh.Line(new Vector3(-0.59f, 0.0017f, 0), new Vector3(0.55f, 0.0017f, 0), 0.0028f, Vector3.up, 0);
        axesMesh.Arrow(new Vector3(0.585f, 0.0017f, 0), Vector3.right, Vector3.up, 0.032f, 0.021f, 0);
        axesMesh.Line(new Vector3(0, 0.0017f, -0.59f), new Vector3(0, 0.0017f, 0.55f), 0.0028f, Vector3.up, 2);
        axesMesh.Arrow(new Vector3(0, 0.0017f, 0.585f), Vector3.forward, Vector3.up, 0.032f, 0.021f, 2);
        axesMesh.Line(new Vector3(-0.535f, 0.012f, 0.5983f), new Vector3(-0.535f, 0.59f, 0.5983f), 0.0028f, Vector3.back, 1);
        axesMesh.Arrow(new Vector3(-0.535f, 0.623f, 0.5983f), Vector3.up, Vector3.back, 0.03f, 0.02f, 1);
        MeshObject("XYZAxes", axes, axesMesh.Finish("XYZAxes"), new[] { xAxis, yAxis, zAxis });

        Transform numbers = Group("MetricLabels");
        for (int i = -5; i <= 5; i++)
        {
            if (i == 0) continue;
            string value = (i * 0.1f).ToString("0.0", CultureInfo.InvariantCulture);
            Label(numbers, "FloorX_" + i, value, new Vector3(i * 0.1f, 0.0024f, -0.028f), Quaternion.Euler(90, 0, 0), 0.012f);
            Label(numbers, "FloorZ_" + i, value, new Vector3(0.034f, 0.0024f, i * 0.1f), Quaternion.Euler(90, 0, 0), 0.012f);
            Label(numbers, "RearX_" + i, value, new Vector3(i * 0.1f, 0.020f, 0.5978f), Quaternion.identity, 0.011f);
        }
        Label(numbers, "Origin", "0", new Vector3(-0.052f, 0.0024f, -0.035f), Quaternion.Euler(90, 0, 0), 0.014f);
        Label(numbers, "FloorXAxisLabel", "X (m)", new Vector3(0.54f, 0.0024f, -0.042f), Quaternion.Euler(90, 0, 0), 0.017f);
        Label(numbers, "FloorZAxisLabel", "Z (m)", new Vector3(0.06f, 0.0024f, 0.55f), Quaternion.Euler(90, 0, 0), 0.017f);
        Label(numbers, "RearYAxisLabel", "Y (m)", new Vector3(-0.47f, 0.622f, 0.5978f), Quaternion.identity, 0.017f);
        for (int i = 0; i <= 6; i++)
        {
            float height = i * 0.1f;
            string value = height.ToString("0.0", CultureInfo.InvariantCulture);
            Label(numbers, "RearY_" + i, value, new Vector3(-0.565f, height + 0.008f, 0.5978f), Quaternion.identity, 0.012f);
            Label(numbers, "LeftY_" + i, value, new Vector3(-0.5978f, height + 0.008f, -0.53f), Quaternion.Euler(0, -90, 0), 0.012f);
            Label(numbers, "RightY_" + i, value, new Vector3(0.5978f, height + 0.008f, -0.53f), Quaternion.Euler(0, 90, 0), 0.012f);
        }
        Label(numbers, "LeftYTitle", "Y (m)", new Vector3(-0.5978f, 0.625f, -0.44f), Quaternion.Euler(0, -90, 0), 0.015f);
        Label(numbers, "RightYTitle", "Y (m)", new Vector3(0.5978f, 0.625f, -0.44f), Quaternion.Euler(0, 90, 0), 0.015f);

        Transform lighting = Group("Lighting");
        Box("StudioGround", root, new Vector3(0, -0.065f, 0), new Vector3(12, 0.04f, 12), ground, false);
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.74f, 0.77f, 0.81f);
        RenderSettings.ambientEquatorColor = new Color(0.51f, 0.55f, 0.61f);
        RenderSettings.ambientGroundColor = new Color(0.33f, 0.37f, 0.42f);
        RenderSettings.fog = false;
        var key = UnityEngine.Object.FindObjectsByType<Light>().FirstOrDefault(l => l.type == LightType.Directional);
        if (key != null)
        {
            Undo.RecordObjects(new UnityEngine.Object[] { key, key.transform }, "Light calibration arena");
            key.transform.rotation = Quaternion.Euler(48, -35, 0);
            key.color = Color.white;
            key.intensity = 1.15f;
            key.shadows = LightShadows.Soft;
            key.shadowStrength = 0.72f;
            key.shadowBias = 0.015f;
            key.shadowNormalBias = 0.01f;
        }
        var fillObject = new GameObject("ArenaFillLight");
        fillObject.transform.SetParent(lighting, false);
        fillObject.transform.localPosition = new Vector3(-0.15f, 1.0f, -0.45f);
        var fill = fillObject.AddComponent<Light>();
        fill.type = LightType.Point;
        fill.color = new Color(0.91f, 0.95f, 1f);
        fill.intensity = 0.55f;
        fill.range = 2.2f;
        fill.shadows = LightShadows.None;

        var probeObject = new GameObject("ArenaReflectionProbe");
        probeObject.transform.SetParent(lighting, false);
        probeObject.transform.localPosition = new Vector3(0, 0.37f, 0);
        var probe = probeObject.AddComponent<ReflectionProbe>();
        probe.mode = ReflectionProbeMode.Realtime;
        probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
        probe.resolution = 128;
        probe.size = new Vector3(1.5f, 1.0f, 1.5f);
        probe.boxProjection = true;
        probe.clearFlags = ReflectionProbeClearFlags.SolidColor;
        probe.backgroundColor = new Color(0.42f, 0.46f, 0.51f);
        probe.cullingMask = ~0;
        probe.RenderProbe();

        Undo.RecordObjects(new UnityEngine.Object[] { camera, camera.transform }, "Frame calibration arena");
        camera.transform.position = origin + new Vector3(0.32f, 0.90f, -1.72f);
        camera.transform.rotation = Quaternion.LookRotation(origin + new Vector3(0, 0.27f, 0) - camera.transform.position, Vector3.up);
        camera.fieldOfView = 48f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.37f, 0.41f, 0.47f);
        var cameraData = camera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
        Undo.RecordObject(cameraData, "Antialias calibration arena");
        cameraData.renderPostProcessing = true;
        cameraData.antialiasing = UnityEngine.Rendering.Universal.AntialiasingMode.FastApproximateAntialiasing;
        var sceneView = SceneView.lastActiveSceneView;
        if (sceneView != null) sceneView.LookAt(origin + new Vector3(0, 0.26f, 0), camera.transform.rotation, 1.05f);

        AssetDatabase.SaveAssets();
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(arena.scene);
        Undo.CollapseUndoOperations(undoGroup);
        return new { arena = arena.name, origin = origin.ToString("F4"), interior = "1.2 x 1.2 m", wallHeight = 0.65f,
            grid = "0.05 m minor / 0.1 m major", labels = numbers.childCount, undo = Undo.GetCurrentGroupName() };
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int split = path.LastIndexOf('/');
        AssetDatabase.CreateFolder(path.Substring(0, split), path.Substring(split + 1));
    }

    static Material Material(string name, Color color, bool unlit, float metal = 0, float smooth = 0)
    {
        string path = Folder + "/Materials/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit"));
            material.name = name;
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetColor("_BaseColor", color);
        if (!unlit)
        {
            material.SetFloat("_Metallic", metal);
            material.SetFloat("_Smoothness", smooth);
        }
        EditorUtility.SetDirty(material);
        return material;
    }

    static Transform Group(string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        return go.transform;
    }

    static GameObject Box(string name, Transform parent, Vector3 position, Vector3 size, Material material, bool collision)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = material;
        if (!collision) UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        return go;
    }

    static void Screw(Transform parent, Vector3 position, Material material)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = "FrameFastener";
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localRotation = Quaternion.Euler(90, 0, 0);
        go.transform.localScale = new Vector3(0.009f, 0.0015f, 0.009f);
        go.GetComponent<Renderer>().sharedMaterial = material;
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
    }

    static void Grid(string name, Transform parent, Vector3 origin, Vector3 u, Vector3 v, Vector3 normal,
        float min, float max, float height, bool wall)
    {
        string path = Folder + "/Materials/MetricGrid.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            var shader = Shader.Find("CalibrationArena/MetricGrid");
            if (shader == null) throw new InvalidOperationException("MetricGrid.shader is required.");
            material = new Material(shader);
            material.SetColor("_MinorColor", new Color(0.37f, 0.53f, 0.69f, 0.7f));
            material.SetColor("_MajorColor", new Color(0.13f, 0.30f, 0.50f, 1f));
            material.SetFloat("_MinorSpacing", 0.05f);
            material.SetFloat("_MajorSpacing", 0.1f);
            AssetDatabase.CreateAsset(material, path);
        }
        float low = wall ? 0f : min;
        float high = wall ? height : max;
        Vector2[] uv = { new Vector2(min, low), new Vector2(max, low), new Vector2(max, high), new Vector2(min, high) };
        var mesh = new Mesh { name = name };
        mesh.vertices = uv.Select(p => origin + u * p.x + v * p.y).ToArray();
        mesh.uv = uv;
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath(Folder + "/Meshes/" + name + ".asset"));
        MeshObject(name, parent, mesh, new[] { material });
    }

    static void MeshObject(string name, Transform parent, Mesh mesh, Material[] materials)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(parent, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterials = materials;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    static void Label(Transform parent, string name, string value, Vector3 position, Quaternion rotation, float height)
    {
        var go = new GameObject(name, typeof(TextMeshPro));
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localRotation = rotation;
        var text = go.GetComponent<TextMeshPro>();
        text.font = TMP_Settings.defaultFontAsset;
        text.fontSize = 36;
        text.text = value;
        text.color = TextColor;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.rectTransform.sizeDelta = new Vector2(100, 10);
        text.ForceMeshUpdate();
        float glyphHeight = text.textBounds.size.y;
        go.transform.localScale = Vector3.one * (height * 1.4f / Mathf.Max(0.001f, glyphHeight));
        var renderer = go.GetComponent<MeshRenderer>();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    sealed class MeshWriter
    {
        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<int>[] triangles;
        public MeshWriter(int submeshes) { triangles = Enumerable.Range(0, submeshes).Select(_ => new List<int>()).ToArray(); }
        public void Line(Vector3 a, Vector3 b, float width, Vector3 normal, int submesh)
        {
            Vector3 side = Vector3.Cross(normal, (b - a).normalized) * width * 0.5f;
            int i = vertices.Count;
            vertices.AddRange(new[] { a - side, b - side, b + side, a + side });
            triangles[submesh].AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }
        public void Arrow(Vector3 tip, Vector3 direction, Vector3 normal, float length, float width, int submesh)
        {
            Vector3 side = Vector3.Cross(normal, direction) * width * 0.5f;
            int i = vertices.Count;
            vertices.AddRange(new[] { tip, tip - direction * length + side, tip - direction * length - side });
            triangles[submesh].AddRange(new[] { i, i + 1, i + 2 });
        }
        public Mesh Finish(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.subMeshCount = triangles.Length;
            for (int i = 0; i < triangles.Length; i++) mesh.SetTriangles(triangles[i], i);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath(Folder + "/Meshes/" + name + ".asset"));
            return mesh;
        }
    }
}
