using UnityEngine;
using UnityEngine.SceneManagement;
public static class GirlStockingPullBootstrap
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        var scene=SceneManager.GetActiveScene();
        if(scene.path!="Assets/Scene/Girl.unity")return;
        foreach(var root in scene.GetRootGameObjects())
        foreach(var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if(skin.name!="Pantyhose" || !skin.gameObject.activeInHierarchy)continue;
            var pull=skin.GetComponent<StockingMousePull>();
            if(!pull)pull=skin.gameObject.AddComponent<StockingMousePull>();
            if(pull.enabled && !skin.GetComponent<StockingMagicaCollisionBridge>())
                skin.gameObject.AddComponent<StockingMagicaCollisionBridge>();
            if(!pull.enabled || !pull.enableStretchTransparency)continue;
            var existing=skin.GetComponent("TensionTools.TensionData") as Behaviour;
            if(existing){existing.enabled=true;continue;}
            foreach(var assembly in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                var type=assembly.GetType("TensionTools.TensionData",false);
                if(type!=null){skin.gameObject.AddComponent(type);break;}
            }
        }
    }
}
