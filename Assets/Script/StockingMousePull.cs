using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

[DefaultExecutionOrder(-200)]
[DisallowMultipleComponent]
[RequireComponent(typeof(SkinnedMeshRenderer))]
public sealed class StockingMousePull : MonoBehaviour
{
    public Camera interactionCamera;
    public bool enableMouseInput=true;
    [Min(.01f)] public float influenceRadius=.16f;
    [Min(.001f)] public float maximumPull=.16f;
    [Tooltip("Toe pull limit relative to maximumPull; blends back to the leg limit above the foot.")]
    [Range(.1f,1)] public float toePullRatio=.3f;
    [Tooltip("Rounded contact radius at the pinch tip, in metres.")]
    [Range(.001f,.02f)] public float pinchTipRadius=.004f;
    [Tooltip("Higher values concentrate the pull near the pinch and draw the sides inward.")]
    [Range(1,3)] public float pinchSharpness=2;
    [Tooltip("Lateral gathering around a foot pinch; zero disables gathering.")]
    [Range(0,1)] public float footPinchGather=.85f;
    [Range(1,15)] public float returnFrequency=5;
    [Range(.2f,1.5f)] public float dampingRatio=.65f;
    [Range(1,20)] public float releaseFrequency=11;
    [Range(.2f,1.5f)] public float releaseDampingRatio=.85f;
    public bool enableStretchTransparency=true;
    [Range(0,.15f)] public float legFollow=.05f;
    [Tooltip("Foot/toe tissue follow and rebound, as a fraction of the leg response.")]
    [Range(0,1)] public float footFollowRatio=.2f;
    [Min(.05f)] public float legResponseRadius=.24f;
    [Min(.001f)] public float maximumLegOffset=.008f;
    [Range(1,15)] public float legReturnFrequency=7;
    [Range(.2f,1.5f)] public float legDampingRatio=.55f;
    [Range(0,1)] public float legReleaseImpulse=.35f;
    public SkinnedMeshRenderer legRenderer;
    StockingLegResponse legResponse;
    StockingLegResponse.Topology legTopology;
    Vector3 legOffset,legVelocity,grabLocal;
    float[] legInfluence;
    float tissueResponse=1;
    float legRegionBlend=1;
    float pullLimitScale=1;
    float pinchRadius;
    bool deformationCached;
    Vector3 lastDeformOffset,lastDeformLegWorld;
    float lastGatherScale;
    public int SurfaceVersion {get;private set;}
    public bool IsDragging {get;private set;}
    public float CurrentPullDistance=>offset.magnitude;
    SkinnedMeshRenderer skin;
    Bounds originalBounds,expandedBounds;
    Mesh source,working,baked;
    Material[] originalMaterials,previewMaterials;
    StockingPullPearlEdges pearlEdges;
    Func<int,Vector3> pearlWorldPosition;
    Vector3[] rest,vertices,restNormals;
    Matrix4x4[] bind,boneMatrices,activeMatrices,activeInverses;
    int[] matrixVersions,inverseVersions;
    Vector3[] worldRestNormals;
    int boneVersion=1;
    Matrix4x4 cachedRootMatrix;
    bool cacheBones;
    Transform[] bones;
    byte[] boneCounts;
    BoneWeight1[] boneWeights;
    int[] weightOffsets;
    List<int>[] neighbors;
    int[] surfaceTriangles;
    readonly List<Vector3> pickPositions=new List<Vector3>();
    float[] influence;
    float[] distanceField;
    readonly StockingDistanceQueue distanceQueue=new StockingDistanceQueue();
    readonly List<int> selectedVertices=new List<int>();
    int[] active;
    int anchor;
    Vector3 normalLocal,offset,velocity,target;
    int lastSimulationFrame=-1;
    readonly List<Vector3> collisionNormals=new List<Vector3>();
    readonly List<Vector3> pullNormals=new List<Vector3>();
    int[] normalWeld;
    Vector3[] normalSums;
    readonly List<int> weldedNormalVertices=new List<int>();
    readonly List<RaycastResult> uiHits=new List<RaycastResult>();
    public int PullVersion {get;private set;}

    // Used by the Magica bridge before its jobs read collider transforms.
    public void SimulateForCurrentFrame()
    {
        if(lastSimulationFrame==Time.frameCount)return;
        lastSimulationFrame=Time.frameCount;
        Simulate(Time.deltaTime);
    }
    static readonly Unity.Profiling.ProfilerMarker StockingCollisionSurfaceMarker = new Unity.Profiling.ProfilerMarker("Stocking.CollisionSurface");
    public bool CopyCollisionSurface(List<Vector3> positions,List<Vector3> normals)
    {
        using var perfScope = StockingCollisionSurfaceMarker.Auto();
        positions.Clear();normals.Clear();
        if(!enabled || !working || active==null)return false;
        working.GetNormals(collisionNormals);
        foreach(int v in active)
        {
            if(influence[v]<.015f)continue;
            var m=activeMatrices[v];
            positions.Add(m.MultiplyPoint3x4(vertices[v]));
            normals.Add(activeInverses[v].transpose.MultiplyVector(collisionNormals[v]).normalized);
        }
        return positions.Count>0;
    }


    void OnEnable()
    {
        deformationCached=false;SurfaceVersion++;
        lastSimulationFrame=-1;offset=velocity=target=legOffset=legVelocity=Vector3.zero;
        skin=GetComponent<SkinnedMeshRenderer>();source=skin.sharedMesh;
        if(!source || !source.isReadable){Debug.LogError("丝袜拉拽需要可读的独立 SkinnedMeshRenderer。",this);enabled=false;return;}
        working=Instantiate(source);working.name=source.name+"_MousePull";working.MarkDynamic();
        rest=working.vertices;restNormals=working.normals;vertices=(Vector3[])rest.Clone();bind=working.bindposes;bones=skin.bones;
        boneMatrices=new Matrix4x4[bones.Length];activeMatrices=new Matrix4x4[rest.Length];activeInverses=new Matrix4x4[rest.Length];
        matrixVersions=new int[rest.Length];inverseVersions=new int[rest.Length];worldRestNormals=new Vector3[rest.Length];boneVersion=1;
        using(var counts=working.GetBonesPerVertex()) boneCounts=counts.ToArray();
        using(var weights=working.GetAllBoneWeights()) boneWeights=weights.ToArray();
        weightOffsets=new int[rest.Length];int start=0;
        for(int i=0;i<rest.Length;i++){weightOffsets[i]=start;start+=boneCounts[i];}
        surfaceTriangles=working.triangles;pickPositions.Capacity=Mathf.Max(pickPositions.Capacity,rest.Length);
        BuildNeighbors();baked=new Mesh();skin.sharedMesh=working;
        distanceField=new float[rest.Length];influence=new float[rest.Length];legInfluence=new float[rest.Length];
        originalBounds=skin.localBounds;expandedBounds=originalBounds;
        var inverseTransform=transform.worldToLocalMatrix;
        float padding=Mathf.Max(0,maximumPull)+Mathf.Max(0,maximumLegOffset);
        expandedBounds.Expand(new Vector3(((Vector3)inverseTransform.GetRow(0)).magnitude,
            ((Vector3)inverseTransform.GetRow(1)).magnitude,((Vector3)inverseTransform.GetRow(2)).magnitude)*padding*2);
        skin.localBounds=expandedBounds;
        if(!legRenderer && transform.parent)
            foreach(var candidate in transform.parent.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if(candidate.name=="Leg"){legRenderer=candidate;break;}
        originalMaterials=skin.sharedMaterials;
        pearlEdges=new StockingPullPearlEdges(working,skin,originalMaterials);
        pearlWorldPosition=v=>SkinMatrix(v).MultiplyPoint3x4(vertices[v]);
        if(enableStretchTransparency)
        {
            previewMaterials=new Material[originalMaterials.Length];
            for(int i=0;i<previewMaterials.Length;i++)
            {
                if(!originalMaterials[i])continue;
                var material=previewMaterials[i]=Instantiate(originalMaterials[i]);
                if(!material.HasProperty("_MODE"))continue;
                foreach(var mode in new[]{"BOTH","SQUASH","STRETCH","OFF"})material.DisableKeyword("_MODE_"+mode);
                material.SetFloat("_MODE",2);material.EnableKeyword("_MODE_STRETCH");
            }
            skin.sharedMaterials=previewMaterials;
        }
    }
    void BuildNeighbors()
    {
        neighbors=new List<int>[rest.Length];for(int i=0;i<rest.Length;i++)neighbors[i]=new List<int>();
        var triangles=surfaceTriangles;
        for(int t=0;t<triangles.Length;t+=3)for(int j=0;j<3;j++)
        {int a=triangles[t+j],b=triangles[t+(j+1)%3];if(!neighbors[a].Contains(b))neighbors[a].Add(b);if(!neighbors[b].Contains(a))neighbors[b].Add(a);}
        var seam=new Dictionary<Vector3,int>();
        normalWeld=new int[rest.Length];normalSums=new Vector3[rest.Length];
        for(int i=0;i<rest.Length;i++)
        {
            normalWeld[i]=i;
            if(seam.TryGetValue(rest[i],out int other))
            {
                neighbors[i].Add(other);neighbors[other].Add(i);
                if(restNormals.Length==rest.Length && Vector3.Dot(restNormals[i],restNormals[other])>.99f)normalWeld[i]=other;
            }
            else seam[rest[i]]=i;
        }
        weldedNormalVertices.Clear();var weldCounts=new int[rest.Length];
        for(int i=0;i<rest.Length;i++)weldCounts[normalWeld[i]]++;
        for(int i=0;i<rest.Length;i++)if(weldCounts[normalWeld[i]]>1)weldedNormalVertices.Add(i);
    }
    static readonly Unity.Profiling.ProfilerMarker StockingNormalsMarker = new Unity.Profiling.ProfilerMarker("Stocking.Normals");
    void RecalculatePullNormals()
    {
        using var perfScope = StockingNormalsMarker.Auto();
        working.RecalculateNormals();
        if(weldedNormalVertices.Count==0)return;
        working.GetNormals(pullNormals);
        foreach(int i in weldedNormalVertices)normalSums[normalWeld[i]]=Vector3.zero;
        foreach(int i in weldedNormalVertices)normalSums[normalWeld[i]]+=pullNormals[i];
        foreach(int i in weldedNormalVertices)pullNormals[i]=normalSums[normalWeld[i]].normalized;
        working.SetNormals(pullNormals);
    }
    Matrix4x4 SkinMatrix(int v)
    {
        if(cacheBones && matrixVersions[v]==boneVersion)return activeMatrices[v];
        var result=new Matrix4x4();
        for(int j=0;j<boneCounts[v];j++)
        {
            var w=boneWeights[weightOffsets[v]+j];
            if(w.boneIndex>=bones.Length || w.boneIndex>=bind.Length || !bones[w.boneIndex])continue;
            var m=cacheBones ? boneMatrices[w.boneIndex] : bones[w.boneIndex].localToWorldMatrix*bind[w.boneIndex];
            for(int k=0;k<16;k++)result[k]+=m[k]*w.weight;
        }
        if(boneCounts[v]==0)result=transform.localToWorldMatrix;
        if(cacheBones){activeMatrices[v]=result;matrixVersions[v]=boneVersion;}
        return result;
    }
    Camera CameraForInput()=>interactionCamera ? interactionCamera : Camera.main;
    static readonly Unity.Profiling.ProfilerMarker StockingBeginPullMarker = new Unity.Profiling.ProfilerMarker("Stocking.BeginPull");
    public bool BeginPull(Ray ray,Camera camera)
    {
        using var perfScope = StockingBeginPullMarker.Auto();
        if(!working || active!=null)return false;
        skin.BakeMesh(baked,true);baked.GetVertices(pickPositions);var world=pickPositions;
        for(int i=0;i<world.Count;i++)world[i]=transform.TransformPoint(world[i]);
        var tri=surfaceTriangles;float closest=float.PositiveInfinity;int hitTriangle=-1;Vector3 hit=default;
        for(int t=0;t<tri.Length;t+=3)
        {
            var a=world[tri[t]];var ab=world[tri[t+1]]-a;var ac=world[tri[t+2]]-a;
            var p=Vector3.Cross(ray.direction,ac);float det=Vector3.Dot(ab,p);if(Mathf.Abs(det)<1e-10f)continue;
            var d=ray.origin-a;float u=Vector3.Dot(d,p)/det;if(u<0||u>1)continue;
            var q=Vector3.Cross(d,ab);float v=Vector3.Dot(ray.direction,q)/det;if(v<0||u+v>1)continue;
            float distance=Vector3.Dot(ac,q)/det;if(distance<=0||distance>=closest)continue;
            closest=distance;hitTriangle=t;hit=ray.GetPoint(distance);
        }
        if(hitTriangle<0)return false;
        var n=Vector3.Cross(world[tri[hitTriangle+1]]-world[tri[hitTriangle]],world[tri[hitTriangle+2]]-world[tri[hitTriangle]]).normalized;
        if(Vector3.Dot(n,ray.direction)>0)n=-n;
        anchor=tri[hitTriangle];for(int j=1;j<3;j++)if((world[tri[hitTriangle+j]]-hit).sqrMagnitude<(world[anchor]-hit).sqrMagnitude)anchor=tri[hitTriangle+j];
        var matrix=SkinMatrix(anchor);if(Mathf.Abs(matrix.determinant)<1e-10f)return false;
        normalLocal=matrix.inverse.MultiplyVector(n).normalized;grabLocal=matrix.inverse.MultiplyPoint3x4(hit);
        legRegionBlend=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.14f,.22f,rest[anchor].y));
        tissueResponse=Mathf.Lerp(footFollowRatio,1,legRegionBlend);
        pullLimitScale=Mathf.Lerp(toePullRatio,1,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.04f,.14f,rest[anchor].y)));
        // A short toe pull needs a correspondingly narrow tent, not the leg's broad dome.
        pinchRadius=Mathf.Lerp(Mathf.Min(influenceRadius,maximumPull*pullLimitScale*1.25f),influenceRadius,legRegionBlend);
        for(int i=0;i<world.Count;i++)distanceField[i]=float.PositiveInfinity;
        distanceQueue.Clear();
        for(int j=0;j<3;j++){int i=tri[hitTriangle+j];distanceField[i]=Vector3.Distance(hit,world[i]);distanceQueue.Push(distanceField[i],i);}
        while(distanceQueue.TryPop(out float distance,out int vertex))
        {
            if(distance!=distanceField[vertex])continue;
            if(distance>Mathf.Max(influenceRadius,legResponseRadius))break;
            foreach(int next in neighbors[vertex])
            {float d=distance+Vector3.Distance(world[vertex],world[next]);if(d>=distanceField[next]||d>Mathf.Max(influenceRadius,legResponseRadius))continue;distanceField[next]=d;distanceQueue.Push(d,next);}
        }
        Array.Clear(influence,0,influence.Length);Array.Clear(legInfluence,0,legInfluence.Length);selectedVertices.Clear();
        for(int i=0;i<rest.Length;i++)if(distanceField[i]<Mathf.Max(influenceRadius,legResponseRadius))
        {
            // A shortest edge path develops ridges where routes meet around the
            // curved instep. Use a smooth chord distance within the connected patch.
            float pullDistance=Mathf.Lerp(Vector3.Distance(hit,world[i]),distanceField[i],legRegionBlend);
            influence[i]=PinchWeight(pullDistance);
            float t=Mathf.Clamp01(1-distanceField[i]/legResponseRadius);legInfluence[i]=t*t*(3-2*t);selectedVertices.Add(i);
        }
        if(selectedVertices.Count==0)return false;
        active=selectedVertices.ToArray();
        deformationCached=false;
        pearlEdges.Configure(influence);
        foreach(int v in active){activeMatrices[v]=SkinMatrix(v);activeInverses[v]=activeMatrices[v].inverse;}
        offset=velocity=target=Vector3.zero;IsDragging=true;PullVersion++;
        legOffset=legVelocity=Vector3.zero;
        // Feet retain a subtle tissue response; the shape constraint is independent.
        legResponse?.Dispose();legResponse=null;
        if(legRenderer && legFollow*tissueResponse>0)
        {
            if(legRenderer.sharedMesh && legRenderer.sharedMesh.isReadable)
                legResponse=new StockingLegResponse(legRenderer,hit,legResponseRadius,ref legTopology);
            else Debug.LogWarning("腿部网格不可读，已跳过局部腿部回弹。",this);
        }
        return true;
    }
    float PinchWeight(float distance)
    {
        // A small rounded contact blends into a tapered membrane profile.
        // Unlike smoothstep, the whole centre is not a broad, flat dome.
        float radius=Mathf.Max(.001f,pinchRadius);
        float tip=Mathf.Clamp(pinchTipRadius,.001f,Mathf.Max(.001f,radius*Mathf.Lerp(.05f,.25f,legRegionBlend)));
        float roundedDistance=Mathf.Sqrt(distance*distance+tip*tip)-tip;
        float extent=Mathf.Sqrt(radius*radius+tip*tip)-tip;
        return Mathf.Pow(Mathf.Clamp01(1-roundedDistance/extent),Mathf.Clamp(pinchSharpness,1,3));
    }
    public void SetPullDistance(float distance)
    {
        if(!IsDragging)return;
        var matrix=SkinMatrix(anchor);var normal=matrix.MultiplyVector(normalLocal).normalized;
        target=matrix.inverse.MultiplyVector(normal*Mathf.Clamp(distance,0,Mathf.Min(maximumPull*pullLimitScale,influenceRadius*.8f)));
    }
    public void SetPullVector(Vector3 worldDelta)
    {
        if(!IsDragging)return;
        var matrix=SkinMatrix(anchor);var normal=matrix.MultiplyVector(normalLocal).normalized;
        float inward=Vector3.Dot(worldDelta,normal);if(inward<0)worldDelta-=normal*inward;
        var tangent=Vector3.ProjectOnPlane(worldDelta,normal);
        float localLimit=maximumPull*pullLimitScale;
        worldDelta+=normal*Mathf.Min(tangent.magnitude*.35f,localLimit*.4f);
        target=matrix.inverse.MultiplyVector(Vector3.ClampMagnitude(worldDelta,Mathf.Min(localLimit,influenceRadius*1.25f)));
    }
    public void SetPointerPosition(Vector2 pointer,Camera camera)
    {
        if(!IsDragging || !camera)return;
        var point=SkinMatrix(anchor).MultiplyPoint3x4(grabLocal);
        var plane=new Plane(camera.transform.forward,point);
        var ray=camera.ScreenPointToRay(pointer);
        if(plane.Raycast(ray,out float distance))SetPullVector(ray.GetPoint(distance)-point);
    }
    public void ReleasePull()
    {
        if(!IsDragging)return;
        IsDragging=false;target=Vector3.zero;
        // Stored stretch releases toward the skin; repeat release events must not add energy.
        float omega=2*Mathf.PI*legReturnFrequency;
        var matrix=SkinMatrix(anchor);
        var impulse=Vector3.ClampMagnitude(matrix.MultiplyVector(offset*(legFollow*tissueResponse))*omega*legReleaseImpulse,
            maximumLegOffset*omega*.6f);
        legVelocity-=matrix.inverse.MultiplyVector(impulse);
    }
    void Update()
    {
        if(!enableMouseInput)return;
        var camera=CameraForInput();if(!camera){ReleasePull();return;}
        Vector2 pointer;bool down,held;
#if ENABLE_INPUT_SYSTEM
        if(Mouse.current==null){ReleasePull();return;}
        pointer=Mouse.current.position.ReadValue();down=Mouse.current.leftButton.wasPressedThisFrame;held=Mouse.current.leftButton.isPressed;
#else
        pointer=Input.mousePosition;down=Input.GetMouseButtonDown(0);held=Input.GetMouseButton(0);
#endif
        if(down && EventSystem.current)
        {
            uiHits.Clear();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current){position=pointer},uiHits);
            if(uiHits.Count>0)return;
        }
        if(down && active==null)BeginPull(camera.ScreenPointToRay(pointer),camera);
        if(IsDragging && held)SetPointerPosition(pointer,camera);
        if(IsDragging && !held)ReleasePull();
    }
    static readonly Unity.Profiling.ProfilerMarker StockingSimulateMarker = new Unity.Profiling.ProfilerMarker("Stocking.Simulate");
    public void Simulate(float deltaTime)
    {
        using var perfScope = StockingSimulateMarker.Auto();
        if(active==null || !working || deltaTime<=0 || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime))return;
        int steps=Mathf.Clamp(Mathf.CeilToInt(Mathf.Min(deltaTime,.1f)*240),1,24);float dt=Mathf.Min(deltaTime,.1f)/steps;
        float omega=2*Mathf.PI*(IsDragging ? returnFrequency : releaseFrequency);
        float damping=IsDragging ? dampingRatio : releaseDampingRatio;
        for(int step=0;step<steps;step++)
        {
            velocity+=(omega*omega*(target-offset)-2*damping*omega*velocity)*dt;
            offset+=velocity*dt;
            float inward=Vector3.Dot(offset,normalLocal);
            if(inward<0){offset-=normalLocal*inward;float vn=Vector3.Dot(velocity,normalLocal);if(vn<0)velocity-=normalLocal*vn;}
            // On release tissue returns to rest immediately, instead of chasing the retracting cloth.
            var legTarget=IsDragging ? offset*(legFollow*tissueResponse) : Vector3.zero;
            float legOmega=2*Mathf.PI*legReturnFrequency;
            legVelocity+=(legOmega*legOmega*(legTarget-legOffset)-2*legDampingRatio*legOmega*legVelocity)*dt;
            legOffset+=legVelocity*dt;
        }
        var rootMatrix=transform.localToWorldMatrix;bool bonesChanged=!cachedRootMatrix.Equals(rootMatrix);cachedRootMatrix=rootMatrix;
        for(int i=0;i<boneMatrices.Length;i++)
        {
            var next=i<bind.Length && bones[i] ? bones[i].localToWorldMatrix*bind[i] : Matrix4x4.identity;
            if(!boneMatrices[i].Equals(next))bonesChanged=true;
            boneMatrices[i]=next;
        }
        if(bonesChanged && ++boneVersion==int.MaxValue)
        {Array.Clear(matrixVersions,0,matrixVersions.Length);Array.Clear(inverseVersions,0,inverseVersions.Length);boneVersion=1;}
        cacheBones=true;
        var anchorMatrix=SkinMatrix(anchor);var worldOffset=anchorMatrix.MultiplyVector(offset);
        var pullDirection=worldOffset.sqrMagnitude>1e-12f ? worldOffset.normalized : Vector3.zero;
        var grabPoint=anchorMatrix.MultiplyPoint3x4(grabLocal);
        float gatherScale=footPinchGather*(1-legRegionBlend)*Mathf.Clamp01(worldOffset.magnitude/Mathf.Max(pinchRadius*.5f,.001f));
        var legWorld=legResponse!=null ? Vector3.ClampMagnitude(anchorMatrix.MultiplyVector(legOffset),maximumLegOffset) : Vector3.zero;
        legResponse?.Apply(legWorld);
        bool deformChanged=!deformationCached||bonesChanged||!lastDeformOffset.Equals(offset)
            ||!lastDeformLegWorld.Equals(legWorld)||lastGatherScale!=gatherScale;
        if(deformChanged)
        {
        foreach(int v in active)
        {
            var m=SkinMatrix(v);
            if(inverseVersions[v]!=boneVersion)
            {
                activeInverses[v]=m.inverse;inverseVersions[v]=boneVersion;
                if(restNormals.Length==rest.Length)worldRestNormals[v]=activeInverses[v].transpose.MultiplyVector(restNormals[v]).normalized;
            }
            var inverse=activeInverses[v];var delta=worldOffset*influence[v];
            if(restNormals.Length==rest.Length)
            {
                var normal=worldRestNormals[v];
                float inward=Vector3.Dot(delta,normal);
                var slidingDelta=inward<0 ? delta-normal*inward : delta;
                // Around the foot, per-vertex projection piles cloth up over the
                // instep. Keep one pull direction and leave inward-facing cloth attached.
                float outward=Vector3.Dot(pullDirection,normal);
                float contact=Mathf.InverseLerp(0,.25f,outward);
                // C2 contact easing avoids a curvature jump at the attached/free boundary.
                contact=contact*contact*contact*(contact*(contact*6-15)+10);
                var footDelta=delta*contact;
                delta=Vector3.Lerp(footDelta,slidingDelta,legRegionBlend);
                // Gather only the detached core sideways toward the pinch axis.
                // Fade with displacement so pressing/releasing never snaps the mesh.
                float w=influence[v];
                if(gatherScale>0 && w>.001f && contact>0)
                {
                    var lateral=Vector3.ProjectOnPlane(m.MultiplyPoint3x4(rest[v])-grabPoint,pullDirection);
                    var gather=-lateral*(gatherScale*w*w*w*contact);
                    float inwardGather=Vector3.Dot(gather,normal);
                    if(inwardGather<0)gather*=Mathf.Min(1,Mathf.Max(0,Vector3.Dot(delta,normal))/-inwardGather);
                    delta+=gather;
                }
            }
            vertices[v]=rest[v]+inverse.MultiplyVector(delta+legWorld*legInfluence[v]);
        }
        working.vertices=vertices;RecalculatePullNormals();working.RecalculateBounds();
        lastDeformOffset=offset;lastDeformLegWorld=legWorld;lastGatherScale=gatherScale;deformationCached=true;SurfaceVersion++;
        }
        pearlEdges?.Update(CameraForInput(),pearlWorldPosition,worldOffset.magnitude,SurfaceVersion);
        cacheBones=false;
        if(!IsDragging && offset.sqrMagnitude<1e-10f && velocity.sqrMagnitude<1e-8f && legOffset.sqrMagnitude<1e-10f && legVelocity.sqrMagnitude<1e-8f)
        {
            pearlEdges?.Clear();
            foreach(int v in active)vertices[v]=rest[v];working.vertices=vertices;
            if(restNormals.Length==rest.Length)working.normals=restNormals;else RecalculatePullNormals();
            working.RecalculateBounds();active=null;legResponse?.Dispose();legResponse=null;
            deformationCached=false;SurfaceVersion++;
        }
    }
    void LateUpdate()=>SimulateForCurrentFrame();
    void OnApplicationFocus(bool focus){if(!focus)ReleasePull();}
    static void DisposeCopy(UnityEngine.Object copy) { if(Application.isPlaying)Destroy(copy);else DestroyImmediate(copy); }
    void OnDisable()
    {
        deformationCached=false;SurfaceVersion++;
        pearlEdges?.Clear();pearlEdges=null;pearlWorldPosition=null;
        IsDragging=false;active=null;cacheBones=false;legTopology=null;offset=velocity=target=legOffset=legVelocity=Vector3.zero;legResponse?.Dispose();legResponse=null;
        if(skin && skin.sharedMesh==working)skin.sharedMesh=source;
        if(skin && skin.localBounds==expandedBounds)skin.localBounds=originalBounds;
        if(skin && previewMaterials!=null)skin.sharedMaterials=originalMaterials;
        if(previewMaterials!=null)foreach(var material in previewMaterials)if(material)DisposeCopy(material);
        if(working)DisposeCopy(working);if(baked)DisposeCopy(baked);working=null;previewMaterials=null;
    }
}
