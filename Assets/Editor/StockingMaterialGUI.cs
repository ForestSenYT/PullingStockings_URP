using System.Linq;
using UnityEditor;
using UnityEditor.Rendering.HighDefinition;

public sealed class StockingMaterialGUI : LightingShaderGraphGUI
{
    public StockingMaterialGUI()
    {
        uiBlocks.Insert(1, new TransparencyUIBlock(MaterialUIBlock.ExpandableBit.Transparency,
            TransparencyUIBlock.Features.Refraction));
    }

    protected override void OnMaterialGUI(MaterialEditor editor, MaterialProperty[] properties)
    {
        base.OnMaterialGUI(editor, properties.Where(property => !IsInternalTearProperty(property.name)).ToArray());
    }

    static bool IsInternalTearProperty(string name)
    {
        return name == "_StockingTearMask" || name == "_StockingTearEdgeMask"
            || name == "_StockingTearPreview" || name.StartsWith("_StockingTearData", System.StringComparison.Ordinal);
    }
}
