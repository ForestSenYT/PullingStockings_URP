using UnityEngine;

[System.Serializable]
public class AngleToBlendshape
{
    public float minAngle;
    public float maxAngle;
    public string blendshapeName;
    public float blendshapeMultiplier = 100f;
    public float transitionSpeed = 5f;
    public float returnSpeed = 5f;
    public Vector3 rotationAxis = Vector3.right;
}

public class MuscleSimulation : MonoBehaviour
{
    public Transform targetBone;
    public SkinnedMeshRenderer skinnedMeshRenderer;
    public AngleToBlendshape[] angleToBlendshapes;
    Mesh cachedMesh;
    int[] indices;
    string[] names;

    void Update()
    {
        if(!targetBone || !skinnedMeshRenderer || !skinnedMeshRenderer.sharedMesh || angleToBlendshapes==null)return;
        var mesh=skinnedMeshRenderer.sharedMesh;
        if(cachedMesh!=mesh || indices==null || indices.Length!=angleToBlendshapes.Length)
        {
            cachedMesh=mesh;indices=new int[angleToBlendshapes.Length];names=new string[indices.Length];
            for(int i=0;i<indices.Length;i++)indices[i]=-1;
        }
        float angle=Quaternion.Angle(Quaternion.identity,targetBone.localRotation);
        for(int i=0;i<angleToBlendshapes.Length;i++)
        {
            var item=angleToBlendshapes[i];if(item==null)continue;
            if(names[i]!=item.blendshapeName)
            {
                names[i]=item.blendshapeName;
                indices[i]=string.IsNullOrEmpty(names[i]) ? -1 : mesh.GetBlendShapeIndex(names[i]);
            }
            // A new renderer mesh needs a fresh lookup even when names are unchanged.
            int index=indices[i];if(index<0)continue;
            bool inside=angle>=item.minAngle && angle<=item.maxAngle;
            float desired=0;
            if(inside)
            {
                float span=item.maxAngle-item.minAngle;
                desired=(span>1e-6f ? Mathf.Clamp01((angle-item.minAngle)/span) : 1f)*Mathf.Max(0,item.blendshapeMultiplier);
            }
            float speed=Mathf.Max(0,inside ? item.transitionSpeed : item.returnSpeed);
            skinnedMeshRenderer.SetBlendShapeWeight(index,Mathf.Lerp(skinnedMeshRenderer.GetBlendShapeWeight(index),desired,Time.deltaTime*speed));
        }
    }
}
