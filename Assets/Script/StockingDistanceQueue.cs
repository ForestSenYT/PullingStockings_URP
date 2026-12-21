using System.Collections.Generic;

// Reusable Dijkstra heap. Stale entries are rejected against the distance field
// by the caller, avoiding a tree node allocation for every relaxation.
internal sealed class StockingDistanceQueue
{
    struct Entry
    {
        public float distance;
        public int vertex;
        public Entry(float distance,int vertex){this.distance=distance;this.vertex=vertex;}
    }
    readonly List<Entry> entries=new List<Entry>(256);
    static bool Less(Entry a,Entry b)=>a.distance<b.distance || (a.distance==b.distance && a.vertex<b.vertex);
    public void Clear()=>entries.Clear();
    public void Push(float distance,int vertex)
    {
        var value=new Entry(distance,vertex);int index=entries.Count;entries.Add(value);
        while(index>0)
        {
            int parent=(index-1)/2;if(!Less(value,entries[parent]))break;
            entries[index]=entries[parent];index=parent;
        }
        entries[index]=value;
    }
    public bool TryPop(out float distance,out int vertex)
    {
        int last=entries.Count-1;
        if(last<0){distance=0;vertex=0;return false;}
        var result=entries[0];var value=entries[last];entries.RemoveAt(last);
        if(last>0)
        {
            int index=0;
            while(index*2+1<last)
            {
                int child=index*2+1;if(child+1<last && Less(entries[child+1],entries[child]))child++;
                if(!Less(entries[child],value))break;
                entries[index]=entries[child];index=child;
            }
            entries[index]=value;
        }
        distance=result.distance;vertex=result.vertex;return true;
    }
}
