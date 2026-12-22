using System;
using System.Collections.Generic;
using MagicaCloth2;
using UnityEngine;

// One-way contact: the animated stocking surface pushes the existing Magica skirt.
[DisallowMultipleComponent]
[RequireComponent(typeof(StockingMousePull))]
public sealed class StockingMagicaCollisionBridge : MonoBehaviour
{
    public MagicaCloth[] skirts=Array.Empty<MagicaCloth>();
    [Range(16,192)] public int maximumSamples=128;
    [Range(.008f,.04f)] public float sampleSpacing=.018f;
    [Range(0,.01f)] public float surfaceMargin=.002f;
    [Range(0,.02f)] public float inwardOffset=.008f;
    public bool useEdgeCollision=true;
    public bool relaxMaxDistanceDuringPull;
    public bool drawCollisionGizmos;
    public int ActiveColliderCount {get;private set;}

    sealed class Registration
    {
        public MagicaCloth cloth;
        public ColliderCollisionConstraint.Mode originalMode;
        public bool synchronized;
        public bool changedMode;
        public bool relaxedMaxDistance;
    }
    readonly List<Registration> registrations=new List<Registration>();
    readonly List<MagicaSphereCollider> pool=new List<MagicaSphereCollider>();
    readonly List<Vector3> points=new List<Vector3>(),normals=new List<Vector3>();
    readonly List<int> seeds=new List<int>();
    int[] membership;
    float[] distances,radii;
    Vector3[] centres;
    int version=-1;
    GameObject poolRoot;
    bool attached;
    int surfaceVersion=-1;
    Vector3 lastSettings;
    bool lastLifted;
    const double MotionLimitReleaseDelay = 0.25;
    double motionLimitResumeTime = double.NegativeInfinity;
    StockingMousePull pull;

    void OnEnable()
    {
        pull=GetComponent<StockingMousePull>();
        MagicaManager.OnPreSimulation+=BeforeSimulation;
        if(Application.isPlaying && skirts!=null && skirts.Length>0)EnsurePool();
    }
    void Start()
    {
        DiscoverSkirts();
        EnsurePool();
    }
    void DiscoverSkirts()
    {
        if(skirts!=null && skirts.Length>0)return;
        var found=new List<MagicaCloth>();
        var owner=GetComponent<SkinnedMeshRenderer>();
        var ownerBones=new HashSet<Transform>(owner.bones);
        foreach(var cloth in FindObjectsByType<MagicaCloth>(FindObjectsInactive.Exclude))
        {
            if(cloth.gameObject.scene!=gameObject.scene)continue;
            foreach(var renderer in cloth.SerializeData.sourceRenderers)
                if(renderer is SkinnedMeshRenderer skinned && renderer.name.IndexOf("skirt",StringComparison.OrdinalIgnoreCase)>=0
                    && Array.Exists(skinned.bones,bone=>bone && ownerBones.Contains(bone)))
                {found.Add(cloth);break;}
        }
        skirts=found.ToArray();
        if(skirts.Length==0)Debug.LogWarning("丝袜碰撞：未找到同场景的裙子 MagicaCloth，可在 skirts 中手动指定。",this);
    }
    void EnsurePool()
    {
        if(poolRoot || skirts==null || skirts.Length==0)return;
        // World-space root avoids inherited negative/nonuniform character scale.
        poolRoot=new GameObject("Stocking_Magica_Surface_Proxies");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(poolRoot,gameObject.scene);
        int count=Mathf.Clamp(maximumSamples,16,192);
        for(int i=0;i<count;i++)
        {
            var node=new GameObject("Surface_"+i);node.transform.SetParent(poolRoot.transform,false);
            var collider=node.AddComponent<MagicaSphereCollider>();
            collider.enabled=false;collider.SetSize(.001f);pool.Add(collider);
        }
        foreach(var skirt in skirts)
        {
            if(!skirt || registrations.Exists(r=>r.cloth==skirt))continue;
            var data=skirt.SerializeData.colliderCollisionConstraint;
            registrations.Add(new Registration{cloth=skirt,originalMode=data.mode,changedMode=useEdgeCollision && data.mode!=ColliderCollisionConstraint.Mode.Edge});
            data.colliderList.AddRange(pool);
            if(useEdgeCollision)data.mode=ColliderCollisionConstraint.Mode.Edge;
            skirt.SetParameterChange();
        }
        attached=true;
    }
    void BeforeSimulation()
    {
        if(!pull)return;
        EnsurePool();
        if(!poolRoot)return;
        pull.SimulateForCurrentFrame();
        UpdateSurface();
        foreach(var registration in registrations)
            if(registration.cloth && registration.cloth.IsValid() && !registration.synchronized)
            {registration.cloth.SetParameterChange();registration.synchronized=true;}
    }
    static readonly Unity.Profiling.ProfilerMarker StockingProxiesMarker = new Unity.Profiling.ProfilerMarker("Stocking.Proxies");
    public void UpdateSurface()
    {
        using var perfScope = StockingProxiesMarker.Auto();
        if(!pull || !poolRoot)return;
        var settings=new Vector3(sampleSpacing,surfaceMargin,inwardOffset);
        bool spacingChanged=lastSettings.x!=sampleSpacing;
        bool lifted=pull.CurrentPullDistance>.0005f;
        if(surfaceVersion==pull.SurfaceVersion&&version==pull.PullVersion&&lastSettings.Equals(settings)&&lastLifted==lifted)
        {
            UpdateMotionLimitForContact(ActiveColliderCount > 0);
            return;
        }
        surfaceVersion=pull.SurfaceVersion;lastSettings=settings;lastLifted=lifted;
        if(!pull.CopyCollisionSurface(points,normals))
        {UpdateMotionLimitForContact(false);DisableProxies();SetAttached(false);version=-1;return;}
        SetAttached(true);
        UpdateMotionLimitForContact(lifted);
        if(version!=pull.PullVersion || membership==null || membership.Length!=points.Count || spacingChanged)
        {BuildSampling();version=pull.PullVersion;}
        // Compute a conservative sphere around each group, slightly behind the cloth surface.
        // Membership stays stable throughout a pinch, so proxies don't jump when reversing drag.
        for(int i=0;i<seeds.Count;i++)
        {centres[i]=points[seeds[i]]-normals[seeds[i]]*inwardOffset;radii[i]=surfaceMargin+.001f;}
        for(int i=0;i<points.Count;i++)
        {
            int group=membership[i];
            radii[group]=Mathf.Max(radii[group],Vector3.Distance(points[i],centres[group])+surfaceMargin);
        }
        for(int i=0;i<seeds.Count;i++)
        {
            var sphere=pool[i];sphere.transform.position=centres[i];
            if(Mathf.Abs(sphere.GetSize().x-radii[i])>1e-6f){sphere.SetSize(radii[i]);sphere.UpdateParameters();}
            sphere.enabled=lifted;
        }
        for(int i=seeds.Count;i<pool.Count;i++)pool[i].enabled=false;
        ActiveColliderCount=lifted ? seeds.Count : 0;
    }
    void UpdateMotionLimitForContact(bool hasContact)
    {
        double now = Time.timeAsDouble;
        if (hasContact && relaxMaxDistanceDuringPull)
            motionLimitResumeTime = now + MotionLimitReleaseDelay;
        UpdateMotionLimits(relaxMaxDistanceDuringPull && now < motionLimitResumeTime);
    }

    void UpdateMotionLimits(bool relax)
    {
        foreach (var registration in registrations)
        {
            if (!registration.cloth) continue;
            var motion = registration.cloth.SerializeData.motionConstraint;
            if (relax && motion.useMaxDistance)
            {
                motion.useMaxDistance = false;
                registration.relaxedMaxDistance = true;
                registration.cloth.SetParameterChange();
            }
            else if (!relax && registration.relaxedMaxDistance)
            {
                motion.useMaxDistance = true;
                registration.relaxedMaxDistance = false;
                registration.cloth.SetParameterChange();
            }
        }
    }

    void SetAttached(bool value)
    {
        if(attached==value)return;
        foreach(var registration in registrations)
        {
            if(!registration.cloth)continue;
            var list=registration.cloth.SerializeData.colliderCollisionConstraint.colliderList;
            if(value)list.AddRange(pool);else foreach(var sphere in pool)list.Remove(sphere);
            registration.synchronized=false;
            registration.cloth.SetParameterChange();
        }
        attached=value;
    }
    static readonly Unity.Profiling.ProfilerMarker StockingSamplingMarker = new Unity.Profiling.ProfilerMarker("Stocking.Sampling");
    void BuildSampling()
    {
        using var perfScope = StockingSamplingMarker.Auto();
        seeds.Clear();membership=new int[points.Count];distances=new float[points.Count];
        for(int i=0;i<distances.Length;i++)distances[i]=float.PositiveInfinity;
        int next=0;
        while(seeds.Count<pool.Count)
        {
            int group=seeds.Count;seeds.Add(next);
            float farthest=-1;int farthestIndex=0;
            for(int i=0;i<points.Count;i++)
            {
                float d=(points[i]-points[next]).sqrMagnitude;
                if(d<distances[i]){distances[i]=d;membership[i]=group;}
                if(distances[i]>farthest){farthest=distances[i];farthestIndex=i;}
            }
            if(farthest<=sampleSpacing*sampleSpacing)break;
            next=farthestIndex;
        }
        centres=new Vector3[seeds.Count];radii=new float[seeds.Count];
    }
    void DisableProxies()
    {
        if(ActiveColliderCount==0)return;
        foreach(var sphere in pool)if(sphere)sphere.enabled=false;
        ActiveColliderCount=0;
    }
    void OnDisable()
    {
        MagicaManager.OnPreSimulation-=BeforeSimulation;
        motionLimitResumeTime = double.NegativeInfinity;
        UpdateMotionLimits(false);
        DisableProxies();
        foreach(var registration in registrations)
        {
            if(!registration.cloth)continue;
            var data=registration.cloth.SerializeData.colliderCollisionConstraint;
            foreach(var sphere in pool)data.colliderList.Remove(sphere);
            if(registration.changedMode && data.mode==ColliderCollisionConstraint.Mode.Edge)data.mode=registration.originalMode;
            registration.cloth.SetParameterChange();
        }
        registrations.Clear();pool.Clear();version=-1;attached=false;
        if(poolRoot){if(Application.isPlaying)Destroy(poolRoot);else DestroyImmediate(poolRoot);}
        poolRoot=null;
    }
    void OnDrawGizmosSelected()
    {
        if(!drawCollisionGizmos)return;
        Gizmos.color=new Color(.2f,1,.7f,.5f);
        foreach(var sphere in pool)if(sphere && sphere.enabled)
            Gizmos.DrawWireSphere(sphere.transform.position,sphere.GetSize().x);
    }
}
