using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(StockingMousePull)), CanEditMultipleObjects]
public sealed class StockingMousePullInspector : Editor
{
    public override void OnInspectorGUI()
    {
        EditorGUILayout.HelpBox(Application.isPlaying
            ? "运行中调整只用于预览。要永久保留，请停止运行后修改并保存场景或 Prefab。"
            : "在此设置鼠标拉拽、捏点形状及回弹。修改后保存场景或 Prefab，进入 Play 后在 Game 窗口操作。",MessageType.Info);
        DrawDefaultInspector();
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
