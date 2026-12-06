using System.Diagnostics;
using System.Text.Json;

namespace RF4Lens.SceneCapture;

// A frame interval is known only when the NEXT Unity Update starts. Do not substitute
// Time.deltaTime (scaled/clamped) or the configured work budget for the observed interval.
internal sealed class FrameProbe
{
    readonly Queue<double> idle=new();
    int window,idleN,activeN; double idle95,totalActive,maxActive,maxWork;
    long last; bool worked; string? done; long scheduled;
    internal void Reset(){last=0;worked=false;done=null;idle.Clear();}
    internal void SceneBoundary(){idle.Clear();last=0;}
    internal void Enter(long tick,int size,Action<string> emit){
        window=size;if(last!=0){var ms=Ms(tick-last);
            if(worked){activeN++;totalActive+=ms;maxActive=Math.Max(ms,maxActive);}
            else{idle.Enqueue(ms);while(idle.Count>window)idle.Dequeue();}
        }
        last=tick;worked=false;
        if(done!=null){emit("LENS_FRAME "+JsonSerializer.Serialize(new {batch=done,idleN,idleP95Ms=idle95,activeN,
                activeMeanMs=activeN==0?0:totalActive/activeN,activeMaxMs=maxActive,sliceMaxMs=maxWork,nextDelayMs=scheduled}));
            done=null;}
    }
    internal void Begin(bool sameScene){var a=sameScene?idle.OrderBy(x=>x).ToArray():Array.Empty<double>();
        idleN=a.Length;idle95=a.Length==0?0:a[(int)Math.Ceiling(a.Length*.95)-1];
        activeN=0;totalActive=maxActive=maxWork=0;idle.Clear();}
    internal void Work()=>worked=true;
    internal void Leave(long start){if(worked)maxWork=Math.Max(maxWork,Ms(Stopwatch.GetTimestamp()-start));}
    internal void Finish(string batch,long delay){done=batch;scheduled=delay;}
    static double Ms(long ticks)=>ticks*1000d/Stopwatch.Frequency;
}
