using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Drives the artistic pearl highlights without changing scene lights or materials.
public static class StockingPearlLighting
{
    const int Capacity = 32;
    static readonly Vector4[] positions = new Vector4[Capacity];
    static readonly Vector4[] directions = new Vector4[Capacity];
    static readonly Vector4[] colors = new Vector4[Capacity];
    static readonly Vector4[] cones = new Vector4[Capacity];
    static readonly int countId = Shader.PropertyToID("_StockingPearlLightCount");
    static readonly int positionId = Shader.PropertyToID("_StockingPearlLightPositions");
    static readonly int directionId = Shader.PropertyToID("_StockingPearlLightDirections");
    static readonly int colorId = Shader.PropertyToID("_StockingPearlLightColors");
    static readonly int coneId = Shader.PropertyToID("_StockingPearlLightCones");
    static Light[] lights;
    static double nextRefresh;
    static int lastFrame = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Initialize()
    {
        lights = null;
        lastFrame = -1;
        RenderPipelineManager.beginContextRendering -= BeforeRendering;
        RenderPipelineManager.beginContextRendering += BeforeRendering;
        UpdateGlobals();
    }

    static void BeforeRendering(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (lastFrame == Time.frameCount) return;
        lastFrame = Time.frameCount;
        UpdateGlobals();
    }

    static bool IsBakedOnly(Light light)
    {
#if UNITY_EDITOR
        return light.lightmapBakeType == LightmapBakeType.Baked;
#else
        return light.bakingOutput.lightmapBakeType == LightmapBakeType.Baked;
#endif
    }

    public static void UpdateGlobals()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        if (lights == null || now >= nextRefresh)
        {
            // Include inactive lights so toggling a cached light updates immediately.
            lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Include);
            nextRefresh = now + .5;
        }
        int count = 0;
        foreach (Light light in lights)
        {
            if (!light || !light.isActiveAndEnabled || light.intensity <= 0 || light.cullingMask == 0
                || !light.gameObject.scene.IsValid() || !light.gameObject.scene.isLoaded
                || IsBakedOnly(light)) continue;
            int type;
            switch (light.type)
            {
                case LightType.Directional: type = 0; break;
                case LightType.Point: type = 1; break;
                case LightType.Spot: type = 2; break;
                default: continue;
            }
            Transform t = light.transform;
            Vector3 p = t.position, d = t.forward;
            Color c = light.color.linear;
            if (light.useColorTemperature) c *= Mathf.CorrelatedColorTemperatureToRGB(light.colorTemperature).linear;
            positions[count] = new Vector4(p.x, p.y, p.z, type);
            directions[count] = new Vector4(d.x, d.y, d.z, Mathf.Max(light.range, .001f));
            colors[count] = new Vector4(c.r * light.intensity, c.g * light.intensity, c.b * light.intensity, 0);
            cones[count] = new Vector4(Mathf.Cos(light.spotAngle * .5f * Mathf.Deg2Rad),
                Mathf.Cos(light.innerSpotAngle * .5f * Mathf.Deg2Rad), 0, 0);
            if (++count == Capacity) break;
        }
        Shader.SetGlobalVectorArray(positionId, positions);
        Shader.SetGlobalVectorArray(directionId, directions);
        Shader.SetGlobalVectorArray(colorId, colors);
        Shader.SetGlobalVectorArray(coneId, cones);
        Shader.SetGlobalInt(countId, count);
    }
}
