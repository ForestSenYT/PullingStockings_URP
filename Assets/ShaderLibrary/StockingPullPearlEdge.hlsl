#ifndef STOCKING_PULL_PEARL_EDGE_INCLUDED
#define STOCKING_PULL_PEARL_EDGE_INCLUDED
float4 _StockingPullEdges[64];
void StockingPullPearlEdge_float(float2 ScreenUV, float Width, out float EdgeMask)
{
    EdgeMask=0.0;
#ifndef SHADERGRAPH_PREVIEW
    int count=min((int)_StockingPullEdgeCount,64);
    if(count<=0 || _StockingPullEdgeFade<=0.0)return;
    float aspect=_ScreenParams.x/max(_ScreenParams.y,1.0);
    float2 p=ScreenUV*float2(aspect,1.0);
    float width=max(Width,0.0001);
    if(any(p<_StockingPullEdgeRect.xy-width)||any(p>_StockingPullEdgeRect.zw+width))return;
    float nearest=width*width;
    [loop] for(int i=0;i<count;i++)
    {
        float2 a=_StockingPullEdges[i].xy,b=_StockingPullEdges[i].zw;
        float2 ab=b-a;
        float t=saturate(dot(p-a,ab)/max(dot(ab,ab),1e-10));
        float2 d=p-(a+t*ab);nearest=min(nearest,dot(d,d));
    }
    EdgeMask=(1.0-smoothstep(0.0,width,sqrt(nearest)))*saturate(_StockingPullEdgeFade);
#endif
}
#endif
