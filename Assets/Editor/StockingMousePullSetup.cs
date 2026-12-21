using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using MagicaCloth2;

[InitializeOnLoad]
public static class StockingMousePullSetup
{
    static StockingMousePullSetup()
    {
        EditorSceneManager.sceneOpened += OnSceneOpened;
        EditorApplication.delayCall += PrepareLoadedGirlScenes;
        EditorApplication.playModeStateChanged += state =>
        {
            if(state==PlayModeStateChange.EnteredEditMode)EditorApplication.delayCall += PrepareLoadedGirlScenes;
        };
        Editor.finishedDefaultHeaderGUI += DrawSetupHint;
    }

    static void OnSceneOpened(Scene scene, OpenSceneMode mode) => PrepareGirlScene(scene);
    static void PrepareLoadedGirlScenes()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)return;
        for(int i=0;i<SceneManager.sceneCount;i++)PrepareGirlScene(SceneManager.GetSceneAt(i));
    }
    static void PrepareGirlScene(Scene scene)
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode || !scene.isLoaded || scene.path!="Assets/Scene/Girl.unity")return;
        foreach(var root in scene.GetRootGameObjects())
        foreach(var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if(skin.name=="Pantyhose" && (!skin.GetComponent<StockingMousePull>() || !skin.GetComponent<StockingMagicaCollisionBridge>()))
            {
                Configure(skin.gameObject);
                Debug.Log("已在 Girl 场景中补齐丝袜交互组件，可直接在非运行状态调参。请保存场景以保留配置。",skin);
            }
    }

    [MenuItem("Tools/丝袜交互/配置选中对象")]
    static void AddToSelected()
    {
        if(Configure(Selection.activeGameObject))
            Debug.Log("丝袜拉拽组件已就绪。请在非运行状态调整参数，并保存场景或 Prefab。",Selection.activeGameObject);
    }

    // Editor configuration only: preserve live scene edits, support Undo, never save automatically.
    public static bool Configure(GameObject selected)
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)
        {Debug.LogWarning("请先停止运行，再添加并保存丝袜交互组件。");return false;}
        var skin=selected ? selected.GetComponent<SkinnedMeshRenderer>() : null;
        if(!skin || EditorUtility.IsPersistent(selected) || !selected.scene.IsValid())
        {Debug.LogWarning("请选择场景或 Prefab 编辑模式中的丝袜 SkinnedMeshRenderer。");return false;}
        Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("配置丝袜交互");
        var pull=selected.GetComponent<StockingMousePull>();
        if(!pull)pull=Undo.AddComponent<StockingMousePull>(selected);
        var bridge=selected.GetComponent<StockingMagicaCollisionBridge>();
        if(!bridge)bridge=Undo.AddComponent<StockingMagicaCollisionBridge>(selected);
        Undo.RecordObject(pull,"设置丝袜交互引用");Undo.RecordObject(bridge,"设置裙子交互引用");
        if(!pull.interactionCamera && Camera.main && Camera.main.gameObject.scene==selected.scene)pull.interactionCamera=Camera.main;
        if(!pull.legRenderer && selected.transform.parent)
            pull.legRenderer=selected.transform.parent.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r=>r.name=="Leg" || r.name=="Body");
        if(bridge.skirts==null || bridge.skirts.Length==0)
        {
            var bones=new System.Collections.Generic.HashSet<Transform>(skin.bones);
            bridge.skirts=UnityEngine.Object.FindObjectsByType<MagicaCloth>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                .Where(c=>c.gameObject.scene==selected.scene && c.SerializeData.sourceRenderers.Any(r=>
                    r is SkinnedMeshRenderer s && r.name.IndexOf("skirt",StringComparison.OrdinalIgnoreCase)>=0 && s.bones.Any(b=>b && bones.Contains(b))))
                .ToArray();
        }
        PrefabUtility.RecordPrefabInstancePropertyModifications(pull);
        PrefabUtility.RecordPrefabInstancePropertyModifications(bridge);
        EditorUtility.SetDirty(pull);EditorUtility.SetDirty(bridge);EditorSceneManager.MarkSceneDirty(selected.scene);
        Undo.CollapseUndoOperations(group);
        return true;
    }
    static void DrawSetupHint(Editor editor)
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode || !(editor.target is GameObject selected) || !selected.GetComponent<SkinnedMeshRenderer>() || selected.GetComponent<StockingMousePull>())return;
        string name=selected.name.ToLowerInvariant();
        if(!name.Contains("pantyhose") && !name.Contains("stocking") && !name.Contains("丝袜"))return;
        EditorGUILayout.HelpBox("当前对象尚未配置丝袜交互。配置后可在编辑模式下调整拉拽及裙子碰撞参数。",MessageType.Info);
        if(GUILayout.Button("配置丝袜交互"))Configure(selected);
    }
}
