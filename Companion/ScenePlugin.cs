using BepInEx;
using BepInEx.Unity.IL2CPP;
using RF4Lens.Inventory;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Events;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Random = System.Random;

namespace RF4Lens.SceneCapture;

[BepInPlugin("community.privateliang.rf4lens.scene","RF4 Lens · Scene Inventory","0.6.3")]
[BepInDependency("community.ofcm.loader")]
public sealed class ScenePlugin : BasePlugin
{
    private Pump? pump;
    public override void Load(){
        if(!SessionGate.HostAllowed){Log.LogInfo("Lens inventory idle: private host required or Lens explicitly disabled.");return;}
        pump=AddComponent<Pump>();pump.Warn=s=>Log.LogWarning(s);pump.Diag=s=>Log.LogInfo(s);
        Log.LogInfo("Lens desktop shortcut installed; no viewer started.");
    }
    public override bool Unload(){pump?.Stop();return true;}
}

// Only the Unity engine's scene, hierarchy, activation and component-type APIs are used here.
public sealed class Pump : MonoBehaviour
{
    internal Action<string>? Warn,Diag;
    readonly ViewerLauncher launcher=new(Paths.GameRootPath);
    bool keyReady,keyFault;
    readonly FrameProbe? perf=Environment.GetEnvironmentVariable("RF4_LENS_FRAME_PROBE")=="1"?new():null;
    UnityAction<Scene,LoadSceneMode>? listener;
    string? owner;
    bool stopped,dirty;
    Settings? settings;
    long nextSettings,nextBatch;
    readonly Dictionary<int,string> scenes=new();
    IEnumerator<Item?>? iter;
    List<Item> rows=new();
    readonly HashSet<string> seen=new(StringComparer.Ordinal);
    bool changedDuringWalk;
    Task? writer;
    string reason="",lastError="";
    long started;
    static long Now=>Environment.TickCount64;
    UnityAction<Scene>? unloaded;
    void Removed(Scene s){scenes.Remove(s.handle);if(iter!=null)changedDuringWalk=true;}
    void Changed(Scene s,LoadSceneMode _){if(owner!=null){scenes.Remove(s.handle);dirty=true;perf?.SceneBoundary();}}
    void Reset(){
        if(listener!=null){SceneManager.sceneLoaded-=listener;listener=null;}
        if(unloaded!=null){SceneManager.sceneUnloaded-=unloaded;unloaded=null;}
        iter?.Dispose();iter=null;rows=new();scenes.Clear();owner=null;settings=null;dirty=false;keyReady=false;perf?.Reset();
    }
    internal void Stop(){if(stopped)return;stopped=true;Reset();launcher.Dispose();}
    void OnDestroy()=>Stop();
    void ReadShortcut(string token){
        if(!keyFault)try{
            if(Application.isFocused){
                // Match the Unity 2022.3 value: the retail enum projection has no F8 literal.
                if(Input.GetKeyDown((KeyCode)289))SessionGate.Publish(token,()=>{
                    var result=launcher.Open();Diag?.Invoke("Lens F8: "+result);
                });
                if(!keyReady){keyReady=true;Diag?.Invoke("Lens F8 ready; desktop opens on demand.");}
            }
        }catch(Exception e){Warn?.Invoke("Lens F8: "+e.Message);if(!keyReady)keyFault=true;}
    }
    void Update(){
        if(stopped)return;
        var begin=perf==null?0:Stopwatch.GetTimestamp();
        try{Tick(begin);}catch(Exception e){
            if(owner!=null && settings!=null && iter!=null)Finish(rows.Count>0?"partial":"failed");
            var stages=new StackTrace(e,false).GetFrames()?.Select(f=>f.GetMethod()).Where(m=>m?.DeclaringType?.Namespace is {} ns && (ns.StartsWith("UnityEngine")||ns.StartsWith("Il2CppSystem"))).Select(m=>m!.DeclaringType!.Name+"."+m.Name);
            Report("采集失败："+e.GetType().Name+" · "+string.Join(" / ",stages??Enumerable.Empty<string>()));
        }finally{perf?.Leave(begin);}
    }
    void Report(string msg){if(lastError!=msg){Warn?.Invoke(msg);lastError=msg;}}
    void Tick(long begin){
        var token=SessionGate.Token;
        if(token!=owner){Reset();if(token==null)return;owner=token;nextSettings=0;reason="session";nextBatch=0;}
        if(owner==null)return;
        ReadShortcut(owner);
        if(writer?.IsCompleted==true){if(writer.IsFaulted)Report("日志写入失败："+writer.Exception!.GetBaseException().GetType().Name);writer=null;}
        if(Now>=nextSettings){
            try{
                var s=Settings.Load(Settings.Home);
                if(settings!=null && (s.MinSeconds!=settings.MinSeconds||s.MaxSeconds!=settings.MaxSeconds))nextBatch=Now+s.IntervalMs(Random.Shared);
                settings=s;nextSettings=Now+s.RefreshSeconds*1000L;
            }catch(Exception e){
                // A broken config suspends capture until the user repairs it.
                nextSettings=Now+(settings??Settings.Defaults()).RefreshSeconds*1000L;settings=null;
                iter?.Dispose();iter=null;rows.Clear();Report("配置无效，已暂停："+e.GetType().Name);return;
            }
        }
        if(settings?.Enabled!=true){iter?.Dispose();iter=null;rows.Clear();nextBatch=0;reason="session";return;}
        var measure=settings.TimingWindowFrames>0?perf:null;
        if(measure!=null && Diag!=null)measure.Enter(begin,settings.TimingWindowFrames,Diag);
        if(listener==null){listener=(Action<Scene,LoadSceneMode>)Changed;SceneManager.sceneLoaded+=listener;}
        if(unloaded==null){unloaded=(Action<Scene>)Removed;SceneManager.sceneUnloaded+=unloaded;}
        if(dirty && iter!=null){Finish("partial");return;}
        if(writer!=null)return;
        if(iter==null){
            if(!dirty && Now<nextBatch)return;
            reason=dirty?"scene":nextBatch==0?"session":"interval";dirty=false;
            measure?.Begin(reason=="interval");started=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();rows=new();seen.Clear();changedDuringWalk=false;iter=Walk().GetEnumerator();
        }
        measure?.Work();var sw=Stopwatch.StartNew();
        for(int i=0;i<settings.ObjectsPerFrame && sw.ElapsedMilliseconds<settings.FrameBudgetMs;i++){
            if(!iter.MoveNext()){Finish(changedDuringWalk?"partial":"complete");return;}
            if(iter.Current==null)continue;
            if(!seen.Add(iter.Current.Key)){changedDuringWalk=true;continue;}
            if(rows.Count>=settings.ObjectsPerCapture){Finish("partial");return;}
            rows.Add(iter.Current);
        }
    }
    void Finish(string state){
        iter?.Dispose();iter=null;var s=settings!;var session=owner!;
        var shot=new Shot(new(1,Journal.NewId(),session,started,reason,state,rows.Count),rows);rows=new();
        writer=Task.Run(()=>Journal.Write(Settings.Home,shot,s,commit=>SessionGate.Publish(session,commit)));
        var delay=s.IntervalMs(Random.Shared);nextBatch=Now+delay;if(s.TimingWindowFrames>0)perf?.Finish(shot.Head.Batch,delay);
    }
    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    IEnumerable<Item?> Walk(){
        int count=SceneManager.sceneCount;
        var loaded=new List<Scene>();var handles=new HashSet<int>();
        for(int i=0;i<count;i++){var scene=SceneManager.GetSceneAt(i);if(scene.isLoaded){loaded.Add(scene);handles.Add(scene.handle);}}
        foreach(var old in scenes.Keys.Where(k=>!handles.Contains(k)).ToArray())scenes.Remove(old);
        IEnumerable<(Scene Scene,GameObject? Root)> Roots(){
            var missing=new Dictionary<int,Scene>();
            foreach(var scene in loaded){
                IEnumerable<GameObject>? roots=null;
                try{roots=scene.GetRootGameObjects();}
                catch(Exception e) when(e is MissingMethodException or NotSupportedException){missing[scene.handle]=scene;}
                if(roots!=null)foreach(var root in roots)yield return(scene,root);
            }
            if(missing.Count==0)yield break;
            // Stripped public wrapper: ask Unity's fixed resource entry once, then discard
            // assets and other scenes before accessing any names or component descriptions.
            var objects=ResourcesAPIInternal.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<GameObject>());
            foreach(var raw in objects){
                var go=raw.Cast<GameObject>();
                if(go && missing.TryGetValue(go.scene.handle,out var scene) && !go.transform.parent)yield return(scene,go);
                else yield return(default,null); // account for filtering in the frame budget
            }
        }
        foreach(var (scene,root) in Roots()){
            if(root is null){yield return null;continue;}
            if(!scene.isLoaded)throw new InvalidOperationException();
            if(!scenes.TryGetValue(scene.handle,out var scope))scenes[scene.handle]=scope=Journal.NewId();
            var title=scene.name;
            var stack=new Stack<(Transform Node,string Path,int Next)>();
            {
                if(!root)throw new InvalidOperationException();
                stack.Push((root.transform,"",-1));
                while(stack.Count>0){
                    var (node,path,next)=stack.Pop();
                    if(!node || node.gameObject.scene.handle!=scene.handle)throw new InvalidOperationException();
                    if(next<0){
                        var go=node.gameObject;var name=go.name;
                        path+="/"+Uri.EscapeDataString(name)+"["+node.GetSiblingIndex()+"]";
                        var components=go.GetComponents(Il2CppInterop.Runtime.Il2CppType.Of<Component>());
                        var names=components.Select(c=>c?c.GetIl2CppType().FullName??"<unknown>":"<missing>").ToArray();
                        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope+":"+go.GetInstanceID())));
                        stack.Push((node,path,0));yield return new(title,key,path,name,go.activeSelf,go.activeInHierarchy,names,scope);
                    }else if(next<node.childCount){stack.Push((node,path,next+1));stack.Push((node.GetChild(next),path,-1));}
                }
            }
        }
    }
}
