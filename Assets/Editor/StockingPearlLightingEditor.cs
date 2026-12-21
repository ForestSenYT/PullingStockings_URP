using UnityEditor;

[InitializeOnLoad]
static class StockingPearlLightingEditor
{
    static StockingPearlLightingEditor()
    {
        EditorApplication.update += Update;
    }

    static void Update()
    {
        if (!EditorApplication.isPlayingOrWillChangePlaymode) StockingPearlLighting.UpdateGlobals();
    }
}
