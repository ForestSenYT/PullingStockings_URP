using System;
using UnityEditor;
using UnityEditor.Rendering.HighDefinition;
using UnityEngine;

public sealed class CartoonHandMaterialGUI : ShaderGUI
{
    readonly ShaderGUI lit = (ShaderGUI)Activator.CreateInstance(
        typeof(HDShaderGUI).Assembly.GetType("UnityEditor.Rendering.HighDefinition.LitGUI", true), true);

    public override void OnGUI(MaterialEditor editor, MaterialProperty[] properties)
    {
        lit.OnGUI(editor, properties);
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Hand Dither", EditorStyles.boldLabel);
        foreach (string name in new[] { "_CartoonHandFrontCoverage", "_CartoonHandWristFadeRatio", "_CartoonHandContactWidth" })
        {
            var property = FindProperty(name, properties, false);
            if (property != null) editor.ShaderProperty(property, property.displayName);
        }
    }

    public override void ValidateMaterial(Material material) => lit.ValidateMaterial(material);
}
