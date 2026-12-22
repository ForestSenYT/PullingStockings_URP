using System.Globalization;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

public sealed partial class StockingCameraViewSwitcher
{
    const string Tint = "Color_512C93D4";
    const string PrefsPrefix = "StockingAppearance.v1.";
    static readonly int WhiteTearEdgeSoftening = Shader.PropertyToID("_StockingWhiteTearEdgeSoftening");

    static readonly string[] Parameters =
    {
        "Vector1_9682EBFB",
        "_AlphaClip",
        "_ShadowClipThreshold",
        "_Float_1",
        "_StockingCastShadowStrength",
        "_EdgeOpacity",
        "_OpacityTextureContrast",
        "_SilkSmoothness",
        "_AnisotropicHighlightStrength",
        "_WeaveContrast",
        "_FrostBodyCoverage",
        "_FrostFootCoverage",
        "_FrostMatteSmoothness",
        "_FrostClearAtStretch",
        "_FrostBoundaryStrength",
        "_FrostBoundaryWidth",
        "_EdgeDensityPower",
        "_StretchOpacityStrength",
        "_TensionNormalBoost",
        "_Wrinkle_Stength",
        "_PearlStrength",
        "_PearlScale",
        "_PearlRandomness",
        "_PearlGlintDensity",
        "_PearlGlintIntensity",
        "_PearlSpecularStrength",
        "_PearlEdgeStart",
        "_PearlEdgePower",
        "_PearlEdgeStrength",
        "_PearlPullEdgeWidth"
    };

    readonly List<Material> appearanceMaterials = new();
    readonly List<Material> rendererMaterials = new();
    Color defaultTint;
    float[] defaultValues;
#if UNITY_EDITOR
    static readonly string[] TextureProperties = { "_Alpha_Map", "Texture2D_10000041" };
    readonly Texture[] defaultTextures = new Texture[TextureProperties.Length];
#endif
    [SerializeField] Button blackPresetButton;
    [SerializeField] Button whitePresetButton;
    [SerializeField, Range(0f, 1f), InspectorName("白丝洞缘柔化")]
    float whiteTearEdgeSoftening = 0.85f;
    float defaultWhiteTearEdgeSoftening;
    bool whiteAppearanceLoaded;
    float tearEdgeSoftening;
    readonly Dictionary<StockingMousePull, (StockingMousePull.TearAppearance Black, StockingMousePull.TearAppearance White)> tearDefaults = new();
    internal bool IsWhiteAppearanceLoaded => whiteAppearanceLoaded;
    Outline blackAppearanceButton, whiteAppearanceButton;

    internal Material ActiveAppearanceMaterial
    {
        get
        {
            RefreshAppearanceMaterials();
            return appearanceMaterials.Count > 0 ? appearanceMaterials[0] : null;
        }
    }
    Color AppearanceTint
    {
        get => appearanceMaterials[0].GetColor(Tint);
        set
        {
            foreach (var material in appearanceMaterials)
                if (material) material.SetColor(Tint, value);
        }
    }

    void RefreshAppearanceMaterials()
    {
        // TensionData can replace the preview material with a renderer-owned instance.
        appearanceMaterials.Clear();
        if (pulls == null) return;
        foreach (var pull in pulls)
        {
            if (!pull) continue;
            pull.GetAppearanceMaterials(rendererMaterials);
            foreach (var material in rendererMaterials)
                if (material && material.HasProperty(Tint) && !appearanceMaterials.Contains(material))
                    appearanceMaterials.Add(material);
        }
    }

    void InitializeAppearance()
    {
        var material = ActiveAppearanceMaterial;
        if (!material) return;
        defaultTint = AppearanceTint;
        defaultWhiteTearEdgeSoftening = whiteTearEdgeSoftening;
        foreach (var pull in pulls)
            if (pull && !tearDefaults.ContainsKey(pull))
                tearDefaults.Add(pull, (pull.ReadTearAppearance(false), pull.ReadTearAppearance(true)));
#if UNITY_EDITOR
        for (int i = 0; i < TextureProperties.Length; i++)
            if (material.HasProperty(TextureProperties[i]))
                defaultTextures[i] = material.GetTexture(TextureProperties[i]);
#endif
        defaultValues = new float[Parameters.Length];
        for (int i = 0; i < Parameters.Length; i++)
            defaultValues[i] = GetAppearanceParameter(i);
        blackAppearanceButton = BindAppearanceButton(blackPresetButton, false);
        whiteAppearanceButton = BindAppearanceButton(whitePresetButton, true);
        LoadAppearance(false);
    }

    Outline BindAppearanceButton(Button button, bool white)
    {
        if (!button) return null;
        button.onClick.AddListener(() => LoadAppearance(white));
        var outline = button.gameObject.AddComponent<Outline>();
        outline.effectColor = selectedColor;
        outline.effectDistance = new Vector2(2f, -2f);
        return outline;
    }

    float GetAppearanceParameter(int index)
    {
        var material = appearanceMaterials[0];
        return material.HasProperty(Parameters[index]) ? material.GetFloat(Parameters[index]) : 0f;
    }

    void SetAppearanceParameter(int index, float value)
    {
        string property = Parameters[index];
        foreach (var material in appearanceMaterials)
            if (material && material.HasProperty(property)) material.SetFloat(property, value);
    }

    internal void LoadAppearance(bool white)
    {
        if (!ActiveAppearanceMaterial || defaultValues == null) return;
        PresetStore.Reload();
        string key = PresetKey(white);
        Color fallback = white ? new Color(0.95f, 0.95f, 0.95f, defaultTint.a) : defaultTint;
        AppearanceTint = new Color(PresetStore.GetFloat(key + "r", fallback.r),
            PresetStore.GetFloat(key + "g", fallback.g), PresetStore.GetFloat(key + "b", fallback.b),
            PresetStore.GetFloat(key + "a", defaultTint.a));
        for (int i = 0; i < Parameters.Length; i++)
            SetAppearanceParameter(i, PresetStore.GetFloat(key + Parameters[i], defaultValues[i]));
#if UNITY_EDITOR
        for (int i = 0; i < TextureProperties.Length; i++)
        {
            string property = TextureProperties[i];
            Texture texture = defaultTextures[i];
            string saved = PresetStore.GetString(key + property);
            if (saved == "none") texture = null;
            else if (GlobalObjectId.TryParse(saved, out var id) &&
                GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) is Texture savedTexture)
                texture = savedTexture;
            foreach (var material in appearanceMaterials)
                if (material.HasProperty(property)) material.SetTexture(property, texture);
        }
#endif
        string savedTearAppearance = PresetStore.GetString(key + "tearAppearance");
        foreach (var (pull, defaults) in tearDefaults)
        {
            if (!pull) continue;
            var settings = string.IsNullOrEmpty(savedTearAppearance)
                ? (white ? defaults.White : defaults.Black)
                : JsonUtility.FromJson<StockingMousePull.TearAppearance>(savedTearAppearance);
            pull.ApplyTearAppearance(white, settings);
        }
        whiteAppearanceLoaded = white;
        TearEdgeSoftening = PresetStore.GetFloat(key + "tearEdgeSoftening", white ? defaultWhiteTearEdgeSoftening : 0f);
        TearPreviewTransparency = PresetStore.GetFloat(key + "tearPreviewTransparency", 1f);
        SelectAppearance(white);
    }

    internal float TearEdgeSoftening
    {
        get => tearEdgeSoftening;
        set
        {
            tearEdgeSoftening = Mathf.Clamp01(value);
            if (ActiveAppearanceMaterial) ApplyTearEdgeSoftening(tearEdgeSoftening);
        }
    }

    float tearPreviewTransparency = 1f;
    internal float TearPreviewTransparency
    {
        get => tearPreviewTransparency;
        set
        {
            tearPreviewTransparency = Mathf.Clamp(value, 0f, 3f);
            foreach (var pull in tearDefaults.Keys)
                if (pull) pull.TearPreviewTransparency = tearPreviewTransparency;
        }
    }

    internal bool TryGetTearAppearance(out StockingMousePull.TearAppearance settings)
    {
        foreach (var pull in tearDefaults.Keys)
        {
            if (!pull) continue;
            settings = pull.ReadTearAppearance(whiteAppearanceLoaded);
            return true;
        }
        settings = default;
        return false;
    }

    internal void SetTearAppearance(StockingMousePull.TearAppearance settings)
    {
        foreach (var pull in tearDefaults.Keys)
            if (pull) pull.ApplyTearAppearance(whiteAppearanceLoaded, settings);
    }

    void ApplyTearEdgeSoftening(float value)
    {
        foreach (var material in appearanceMaterials)
            material.SetFloat(WhiteTearEdgeSoftening, value);
    }

    internal void SaveAppearance(bool white)
    {
        var material = ActiveAppearanceMaterial;
        if (!material) return;
        PresetStore.Reload();
        string key = PresetKey(white);
        Color tint = AppearanceTint;
        PresetStore.SetFloat(key + "r", tint.r);
        PresetStore.SetFloat(key + "g", tint.g);
        PresetStore.SetFloat(key + "b", tint.b);
        PresetStore.SetFloat(key + "a", tint.a);
        for (int i = 0; i < Parameters.Length; i++)
            if (material.HasProperty(Parameters[i]))
                PresetStore.SetFloat(key + Parameters[i], GetAppearanceParameter(i));
#if UNITY_EDITOR
        foreach (string property in TextureProperties)
        {
            if (!material.HasProperty(property)) continue;
            Texture texture = material.GetTexture(property);
            if (!texture)
                PresetStore.SetString(key + property, "none");
            else if (EditorUtility.IsPersistent(texture))
                PresetStore.SetString(key + property, GlobalObjectId.GetGlobalObjectIdSlow(texture).ToString());
        }
#endif
        PresetStore.SetFloat(key + "tearEdgeSoftening", TearEdgeSoftening);
        PresetStore.SetFloat(key + "tearPreviewTransparency", TearPreviewTransparency);
        if (TryGetTearAppearance(out var settings))
            PresetStore.SetString(key + "tearAppearance", JsonUtility.ToJson(settings));
        PresetStore.Save();
    }

    void SelectAppearance(bool white)
    {
        if (blackAppearanceButton) blackAppearanceButton.enabled = !white;
        if (whiteAppearanceButton) whiteAppearanceButton.enabled = white;
    }


    static class PresetStore
    {
        const string AssetPath = "Assets/Resources/StockingAppearancePresets.json";
        const string ResourceName = "StockingAppearancePresets";

        [System.Serializable]
        struct Entry
        {
            public string key;
            public string value;
        }

        [System.Serializable]
        sealed class Document
        {
            public List<Entry> entries = new();
        }

        static readonly Dictionary<string, string> values = new();
        static bool hasProjectPresets;

        internal static void Reload()
        {
            values.Clear();
#if UNITY_EDITOR
            string path = Path.Combine(Application.dataPath, "Resources", ResourceName + ".json");
            string json = File.Exists(path) ? File.ReadAllText(path) : null;
#else
            var asset = Resources.Load<TextAsset>(ResourceName);
            string json = asset ? asset.text : null;
#endif
            hasProjectPresets = !string.IsNullOrEmpty(json);
            if (!hasProjectPresets) return;

            var document = JsonUtility.FromJson<Document>(json);
            if (document?.entries == null) return;
            foreach (var entry in document.entries)
                values[entry.key] = entry.value;
        }

        internal static float GetFloat(string key, float fallback)
        {
            if (values.TryGetValue(key, out string value) &&
                float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float result))
                return result;
            return hasProjectPresets ? fallback : PlayerPrefs.GetFloat(key, fallback);
        }

        internal static string GetString(string key)
        {
            if (values.TryGetValue(key, out string value)) return value;
            return hasProjectPresets ? string.Empty : PlayerPrefs.GetString(key);
        }

        internal static void SetFloat(string key, float value)
            => SetString(key, value.ToString("R", CultureInfo.InvariantCulture));

        internal static void SetString(string key, string value) => values[key] = value;

        internal static void Save()
        {
#if UNITY_EDITOR
            var document = new Document();
            foreach (var entry in values)
                document.entries.Add(new Entry { key = entry.Key, value = entry.Value });
            document.entries.Sort((a, b) => string.CompareOrdinal(a.key, b.key));
            string path = Path.Combine(Application.dataPath, "Resources", ResourceName + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(document, true) + "\n");
            hasProjectPresets = true;
            AssetDatabase.ImportAsset(AssetPath);
#endif
        }
    }

    static string PresetKey(bool white) => PrefsPrefix + (white ? "white." : "black.");
}

#if UNITY_EDITOR
[CustomEditor(typeof(StockingCameraViewSwitcher))]
internal sealed class StockingCameraViewSwitcherEditor : Editor
{
    // Game-view buttons change the live preset outside the Inspector's GUI events.
    public override bool RequiresConstantRepaint() => Application.isPlaying;

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        if (Application.isPlaying) DrawPropertiesExcluding(serializedObject, "whiteTearEdgeSoftening");
        else DrawPropertiesExcluding(serializedObject);
        serializedObject.ApplyModifiedProperties();
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("丝袜材质", EditorStyles.boldLabel);

        if (!Application.isPlaying || target is not StockingCameraViewSwitcher switcher)
        {
            EditorGUILayout.HelpBox("进入 Play Mode 后可打开运行时材质并保存预设。", MessageType.Info);
            return;
        }

        var material = switcher.ActiveAppearanceMaterial;
        if (!material)
        {
            EditorGUILayout.HelpBox("丝袜渲染器当前没有可调的运行时材质。", MessageType.Warning);
            return;
        }

        if (GUILayout.Button("选中当前运行时材质"))
        {
            Selection.activeObject = material;
            EditorApplication.ExecuteMenuItem("Window/General/Inspector");
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("保存为黑丝")) Save(switcher, false);
            if (GUILayout.Button("保存为白丝")) Save(switcher, true);
        }

        if (switcher.TryGetTearAppearance(out var settings))
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(switcher.IsWhiteAppearanceLoaded ? "破洞外观 · 白丝" : "破洞外观 · 黑丝", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            settings.skinNormalStrength = EditorGUILayout.Slider("透肉法线强度", settings.skinNormalStrength, 0f, 4f);
            settings.skinNormalEdgeWidth = EditorGUILayout.Slider("透肉法线边缘宽度", settings.skinNormalEdgeWidth, .5f, 3f);
            settings.skinBulgeHeight = EditorGUILayout.Slider("皮肤隆起高度 (mm)", settings.skinBulgeHeight, 0f, .65f);
            settings.innerEdgeDarkness = EditorGUILayout.Slider("洞口内缘加深", settings.innerEdgeDarkness, 0f, 4f);
            settings.outerEdgeDarkness = EditorGUILayout.Slider("洞口外缘加深", settings.outerEdgeDarkness, 0f, 1f);
            settings.outerEdgeWidth = EditorGUILayout.Slider("洞口外缘宽度", settings.outerEdgeWidth, 2f, 6f);
            settings.runEdgeDarkness = EditorGUILayout.Slider("抽丝边缘加深", settings.runEdgeDarkness, 0f, 4f);
            if (EditorGUI.EndChangeCheck()) switcher.SetTearAppearance(settings);

            EditorGUI.BeginChangeCheck();
            float softening = EditorGUILayout.Slider("洞缘柔化", switcher.TearEdgeSoftening, 0f, 1f);
            if (EditorGUI.EndChangeCheck()) switcher.TearEdgeSoftening = softening;

            EditorGUI.BeginChangeCheck();
            float transparency = EditorGUILayout.Slider(
                new GUIContent("起裂抽丝透明度", "起裂预览的透肤倍率。0 隐藏，1 为原效果。"),
                switcher.TearPreviewTransparency, 0f, 3f);
            if (EditorGUI.EndChangeCheck()) switcher.TearPreviewTransparency = transparency;
        }
    }

    void Save(StockingCameraViewSwitcher switcher, bool white)
    {
        switcher.SaveAppearance(white);
        EditorWindow.focusedWindow?.ShowNotification(new GUIContent(white ? "已保存白丝预设" : "已保存黑丝预设"));
    }
}
#endif
