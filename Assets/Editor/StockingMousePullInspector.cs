using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(StockingMousePull)), CanEditMultipleObjects]
public sealed class StockingMousePullInspector : Editor
{
    static readonly string[] TextureFields =
    {
        "smallHoleTexture", "smallHoleVariants",
        "largeHoleTexture", "largeHoleVariants",
        "largestHoleTexture", "largestHoleVariants",
        "smallRunTexture", "smallRunVariants",
        "largeRunTexture", "largeRunVariants"
    };

    static readonly string[] TextureGroups = { "小洞", "大洞", "最大洞", "小抽丝", "大抽丝" };

    static readonly string[] ExcludedFields = System.Linq.Enumerable.ToArray(
        System.Linq.Enumerable.Append(TextureFields, "m_Script"));

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        EditorGUILayout.HelpBox(Application.isPlaying
            ? "调好骨骼后，可勾选对应的 Save Pose On Exit 选项，再停止播放以保存手势。"
            : "修改组件参数后保存场景或 Prefab。进入 Play 后在 Game 窗口操作。",
            MessageType.Info);

        using (new EditorGUI.DisabledScope(true))
            EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));
        DrawPropertiesExcluding(serializedObject, ExcludedFields);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("破洞与抽丝贴图", EditorStyles.boldLabel);
        for (int i = 0; i < TextureGroups.Length; i++)
        {
            EditorGUILayout.Space(3);
            EditorGUILayout.LabelField(TextureGroups[i], EditorStyles.boldLabel);
            using (new EditorGUI.IndentLevelScope())
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty(TextureFields[i * 2]),
                    new GUIContent("默认贴图", "候选为空时使用这张图。留空时读取项目内置贴图。"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(TextureFields[i * 2 + 1]),
                    new GUIContent("随机候选", "有效候选与默认贴图一起参与随机。用于命中检测的贴图需开启 Read/Write。"), true);
            }
        }

        serializedObject.ApplyModifiedProperties();
    }
}

[CustomEditor(typeof(StockingMagicaCollisionBridge)), CanEditMultipleObjects]
public sealed class StockingMagicaCollisionInspector : Editor
{
    public override void OnInspectorGUI()
    {
        EditorGUILayout.HelpBox("Skirts 指向裙子的 MagicaCloth 组件。可在非运行状态配置并保存；留空时运行中尝试查找同角色裙子。",MessageType.Info);
        DrawDefaultInspector();
        if(Application.isPlaying && targets.Length==1)
            EditorGUILayout.LabelField("当前活动碰撞代理",((StockingMagicaCollisionBridge)target).ActiveColliderCount.ToString());
    }
}
