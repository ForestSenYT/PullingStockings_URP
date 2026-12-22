using Unity.Collections;
using UnityEngine;

namespace Forest.Ropes
{
    // Explicit list, so unrelated physics colliders on a character never become rope contacts.
    public sealed class CharacterRopeRig : MonoBehaviour
    {
        [Tooltip("Bone-mounted capsule and sphere colliders. Set them to triggers for a passive rig.")]
        public Collider[] proxies = System.Array.Empty<Collider>();
        public int Count => proxies.Length;

        public void Sample(NativeArray<RopeCapsule> pose)
        {
            for (int i = 0; i < pose.Length; i++)
            {
                Collider proxy = i < Count ? proxies[i] : null;
                pose[i] = Sample(proxy);
            }
        }

        public static RopeCapsule Sample(Collider proxy)
        {
            if (!proxy || !proxy.enabled || !proxy.gameObject.activeInHierarchy) return default;
            Transform bone = proxy.transform;
            Vector3 scale = bone.lossyScale;
            scale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            if (proxy is SphereCollider sphere)
            {
                Vector3 center = bone.TransformPoint(sphere.center);
                return new RopeCapsule(center, center, sphere.radius * Mathf.Max(scale.x, Mathf.Max(scale.y, scale.z)));
            }
            if (proxy is CapsuleCollider capsule)
            {
                int axis = capsule.direction;
                float r = capsule.radius * Mathf.Max(scale[(axis+1)%3], scale[(axis+2)%3]);
                Vector3 center = bone.TransformPoint(capsule.center);
                Vector3 dir = axis == 0 ? bone.right : axis == 1 ? bone.up : bone.forward;
                Vector3 half = dir * Mathf.Max(0, .5f * capsule.height * scale[axis] - r);
                return new RopeCapsule(center - half, center + half, r);
            }
            return default;
        }
    }
}
