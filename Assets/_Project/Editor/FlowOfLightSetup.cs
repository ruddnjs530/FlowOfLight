using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Unity MCP 없이 프로젝트/씬을 구성하기 위한 에디터 메뉴.
/// Tools > Flow of Light > 1. Setup URP          : URP Asset/Renderer 생성 후 Graphics/Quality 설정에 연결 (1회)
/// Tools > Flow of Light > 2. Build Main Scene   : 머티리얼/볼륨/Main 씬 생성 및 오브젝트 연결
/// </summary>
public static class FlowOfLightSetup
{
    const string Root = "Assets/_Project";
    const string SettingsDir = Root + "/Settings";
    const string MaterialsDir = Root + "/Materials";
    const string ScenesDir = Root + "/Scenes";
    const string UrpAssetPath = SettingsDir + "/FlowOfLight_URP.asset";
    const string RendererPath = SettingsDir + "/FlowOfLight_URP_Renderer.asset";
    const string VolumePath = SettingsDir + "/FlowOfLight_Volume.asset";
    const string ParticleMatPath = MaterialsDir + "/ParticleGlow.mat";
    const string TrailMatPath = MaterialsDir + "/TrailGlow.mat";
    const string ScenePath = ScenesDir + "/Main.unity";
    const string ShaderName = "FlowOfLight/AdditiveGlow";
    const string UrpPackagePath = "Packages/com.unity.render-pipelines.universal";

    static readonly Color BackgroundColor = new Color(0.006f, 0.008f, 0.025f, 1f);

    [MenuItem("Tools/Flow of Light/1. Setup URP")]
    public static void SetupUrp()
    {
        EnsureFolders();

        var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpAssetPath);
        if (asset == null)
        {
            // URP 내부 CreateRendererAsset과 동일한 절차 (URP 14.0.12 소스 기준)
            var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            rendererData.postProcessData = AssetDatabase.LoadAssetAtPath<PostProcessData>(
                UrpPackagePath + "/Runtime/Data/PostProcessData.asset");
            AssetDatabase.CreateAsset(rendererData, RendererPath);
            ResourceReloader.ReloadAllNullIn(rendererData, UrpPackagePath);

            asset = UniversalRenderPipelineAsset.Create(rendererData);
            asset.supportsHDR = true;
            asset.msaaSampleCount = 4;
            AssetDatabase.CreateAsset(asset, UrpAssetPath);
        }

        GraphicsSettings.defaultRenderPipeline = asset;
        int current = QualitySettings.GetQualityLevel();
        for (int i = 0; i < QualitySettings.names.Length; i++)
        {
            QualitySettings.SetQualityLevel(i, false);
            QualitySettings.renderPipeline = asset;
        }
        QualitySettings.SetQualityLevel(current, false);

        AssetDatabase.SaveAssets();
        Debug.Log($"[FlowOfLight] URP 설정 완료: {UrpAssetPath} (Graphics + Quality {QualitySettings.names.Length}개 레벨)");
    }

    [MenuItem("Tools/Flow of Light/2. Build Main Scene")]
    public static void BuildMainScene()
    {
        if (!(GraphicsSettings.defaultRenderPipeline is UniversalRenderPipelineAsset))
        {
            EditorUtility.DisplayDialog("Flow of Light", "먼저 'Tools > Flow of Light > 1. Setup URP'를 실행하세요.", "확인");
            return;
        }
        if (File.Exists(ScenePath) &&
            !EditorUtility.DisplayDialog("Flow of Light", "Main.unity가 이미 있습니다. 새로 생성하여 덮어쓸까요?\n(Inspector에서 조정한 씬 값이 초기화됩니다)", "덮어쓰기", "취소"))
            return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        EnsureFolders();
        var particleMat = GetOrCreateMaterial(ParticleMatPath, radial: true, intensity: 2.2f, softness: 1.8f);
        var trailMat = GetOrCreateMaterial(TrailMatPath, radial: false, intensity: 1f, softness: 1.3f);
        var profile = GetOrCreateVolumeProfile();

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // --- Camera ---
        var camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        camGo.transform.position = new Vector3(0f, 0f, -10f);
        var cam = camGo.AddComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = 5f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = BackgroundColor;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 50f;
        cam.allowHDR = true;
        var camData = camGo.AddComponent<UniversalAdditionalCameraData>();
        camData.renderPostProcessing = true;
        camData.antialiasing = AntialiasingMode.None;

        // --- Global Volume (Bloom/Vignette/Tonemapping) ---
        var volGo = new GameObject("Global Volume");
        var volume = volGo.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.sharedProfile = profile;

        // --- Flow of Light root ---
        var root = new GameObject("FlowOfLight");
        var input = root.AddComponent<InteractionInput>();
        var effects = root.AddComponent<EffectController>();

        var fieldGo = new GameObject("ParticleField");
        fieldGo.transform.SetParent(root.transform, false);
        var ps = fieldGo.AddComponent<ParticleSystem>();
        var psRenderer = fieldGo.GetComponent<ParticleSystemRenderer>();
        psRenderer.renderMode = ParticleSystemRenderMode.Billboard;
        psRenderer.sharedMaterial = particleMat;
        psRenderer.sortMode = ParticleSystemSortMode.None;
        var emission = ps.emission; emission.enabled = false;
        var shape = ps.shape; shape.enabled = false;
        var field = fieldGo.AddComponent<ParticleField>();

        var trailGo = new GameObject("CursorTrail");
        trailGo.transform.SetParent(root.transform, false);
        var trail = trailGo.AddComponent<TrailRenderer>();
        trail.sharedMaterial = trailMat;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.emitting = false;

        // --- 참조 연결 (private SerializeField) ---
        SetRef(input, "cam", cam);
        SetRef(field, "input", input);
        SetRef(field, "cam", cam);
        SetRef(effects, "input", input);
        SetRef(effects, "trail", trail);
        SetRef(effects, "field", field);
        SetRef(effects, "volume", volume);
        SetRef(effects, "ringMaterial", trailMat);

        EditorSceneManager.SaveScene(scene, ScenePath);
        AddSceneToBuildSettings(ScenePath);
        Selection.activeGameObject = root;
        Debug.Log($"[FlowOfLight] Main 씬 생성 완료: {ScenePath}");
    }

    static void SetRef(Object target, string field, Object value)
    {
        var so = new SerializedObject(target);
        var prop = so.FindProperty(field);
        if (prop == null) { Debug.LogError($"[FlowOfLight] {target.GetType().Name}.{field} 필드를 찾지 못했습니다."); return; }
        prop.objectReferenceValue = value;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static Material GetOrCreateMaterial(string path, bool radial, float intensity, float softness)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat != null) return mat;
        var shader = Shader.Find(ShaderName);
        if (shader == null) { Debug.LogError($"[FlowOfLight] 셰이더 '{ShaderName}'를 찾지 못했습니다."); return null; }
        mat = new Material(shader);
        mat.SetFloat("_Radial", radial ? 1f : 0f);
        mat.SetFloat("_Intensity", intensity);
        mat.SetFloat("_Softness", softness);
        mat.SetColor("_Color", Color.white);
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }

    static VolumeProfile GetOrCreateVolumeProfile()
    {
        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumePath);
        if (profile != null) return profile;

        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        AssetDatabase.CreateAsset(profile, VolumePath);

        var bloom = profile.Add<Bloom>(true);
        bloom.threshold.Override(0.9f);
        bloom.intensity.Override(0.8f);
        bloom.scatter.Override(0.65f);
        bloom.highQualityFiltering.Override(true);

        var tonemap = profile.Add<Tonemapping>(true);
        tonemap.mode.Override(TonemappingMode.Neutral);

        var vignette = profile.Add<Vignette>(true);
        vignette.intensity.Override(0.3f);
        vignette.smoothness.Override(0.5f);
        vignette.color.Override(Color.black);

        foreach (var component in profile.components)
        {
            component.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(component, profile);
        }
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        return profile;
    }

    static void AddSceneToBuildSettings(string path)
    {
        var scenes = EditorBuildSettings.scenes;
        foreach (var s in scenes)
            if (s.path == path) return;
        var list = new System.Collections.Generic.List<EditorBuildSettingsScene>(scenes.Length + 1)
        {
            new EditorBuildSettingsScene(path, true)
        };
        list.AddRange(scenes);
        EditorBuildSettings.scenes = list.ToArray();
    }

    static void EnsureFolders()
    {
        foreach (var dir in new[] { SettingsDir, MaterialsDir, ScenesDir })
        {
            if (AssetDatabase.IsValidFolder(dir)) continue;
            string parent = Path.GetDirectoryName(dir).Replace('\\', '/');
            AssetDatabase.CreateFolder(parent, Path.GetFileName(dir));
        }
    }
}
