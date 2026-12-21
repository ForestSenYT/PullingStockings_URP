using UnityEngine;
using UnityEngine.UI;

public class BoneRotationController : MonoBehaviour
{
    public Transform boneToRotate;
    public float maxRotationDegrees=150f;
    public Slider slider;
    public AxisToRotate rotationAxis=AxisToRotate.X;
    public enum AxisToRotate { X,Y,Z }
    Quaternion initialRotation;
    Transform initializedBone;
    Slider registeredSlider;

    void OnEnable()
    {
        if(!boneToRotate || !slider)return;
        if(initializedBone!=boneToRotate){initializedBone=boneToRotate;initialRotation=boneToRotate.localRotation;}
        registeredSlider=slider;
        registeredSlider.onValueChanged.AddListener(OnSliderValueChanged);
    }
    void OnDisable()
    {
        if(registeredSlider)registeredSlider.onValueChanged.RemoveListener(OnSliderValueChanged);
        registeredSlider=null;
    }
    void OnSliderValueChanged(float value)
    {
        if(!boneToRotate)return;
        if(initializedBone!=boneToRotate){initializedBone=boneToRotate;initialRotation=boneToRotate.localRotation;}
        Vector3 axis=rotationAxis==AxisToRotate.Y ? Vector3.up : rotationAxis==AxisToRotate.Z ? Vector3.forward : Vector3.right;
        boneToRotate.localRotation=initialRotation*Quaternion.AngleAxis(value*maxRotationDegrees,axis);
    }
}
