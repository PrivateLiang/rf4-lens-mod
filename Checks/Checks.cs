using System.Reflection;
using System.Text.Json;
using RF4Lens;
using Inventory=RF4Lens.Inventory;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace LensChecks;
public class Proxy : DispatchProxy
{
    public Func<string,object?[],object?> Run=null!;
    protected override object? Invoke(MethodInfo? m,object?[]? a)=>Run(m!.Name,a??[]);
    public static T Make<T>(Func<string,object?[],object?> fn) where T:class{
        var p=Create<T,Proxy>();((Proxy)(object)p).Run=fn;return p;}
}
public class Fixture<T>
{
    public sealed class Nested{}
    public T? Tag;
    public int this[int i]=>throw new Exception("getter must never run");
    public static void Read(int n){}
    public static void Read(string n){}
    public TResult Mix<TResult>(T value, ref TResult other)=>other;
}
internal static class Checks
{
    static void Need(bool b,string m){if(!b)throw new Exception(m);}
    static GameTypeDescriptor Desc(string name)=>new("Example."+name,name,"Assembly-CSharp",null,false,false,false);
    [STAThread] static void Main(string[] args)
    {
        if(args.Length==2 && args[0]=="--verify-open-on-demand"){ViewerLaunchChecks.Run(Path.GetFullPath(args[1]));return;}
        if(args.Length==2 && args[0]=="--verify-bundled-viewer"){ViewerLaunchChecks.Run(Path.GetFullPath(args[1]), bundled:true);return;}
        if(args.Length==2 && args[0]=="--verify-viewer-lifetime"){ViewerLifetimeChecks.Run(Path.GetFullPath(args[1]));return;}
        if(args.Length==2 && args[0]=="--fixture-game-owner"){
            using var launcher=new ViewerLauncher(args[1]);
            Console.WriteLine(launcher.Open());Console.ReadLine();return;
        }
        if(args.Length==2 && args[0]=="--accept-inventory-once"){
            var dir=Path.GetFullPath(args[1]);var cfg=RF4Lens.Inventory.Settings.Load(dir);
            Console.WriteLine(InventoryDb.Sync(dir,cfg,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),true));
            return;
        }
        // Child process test only. Never launch the client or alter persistent settings.
        if(args.Length==2 && args[0]=="--without-lens"){
            using var host=new OfcmHost(new OfcmHostOptions(args[1]));
            var load=host.Load();Need(load.Issues.Count==0 && load.LoadOrder.Count==0,"empty host not empty");
            host.NotifyGameReady();
            Need(!host.TryExecuteChatCommand("!lens Bell",out _,out _) && Inventory.SessionGate.Token==null,"empty host exposed Lens");
            Console.WriteLine("Standard Core control: zero mods, no Lens command and no Lens session token.");return;
        }
        if(args.Length==2 && args[0]=="--host-only"){
            using var host=new OfcmHost(new OfcmHostOptions(args[1]));
            var load=host.Load();Need(load.Issues.Count==0 && load.LoadOrder.SequenceEqual(new[]{"community.privateliang.rf4lens"}),"host lifecycle: "+string.Join("; ",load.Issues));
            host.NotifyGameReady();
            Need(host.TryExecuteChatCommand("!lens Bell",out _,out var response) && response?.SuppressMessage==true && response.Broadcast==false,"local chat dispatch");
            Environment.SetEnvironmentVariable("RF4_OFCM_PRIVATE_SERVER_ONLY",null);
            Environment.SetEnvironmentVariable("RF4_LENS_OFFLINE",null);
            ISessionContext Session(string id,bool local)=>Proxy.Make<ISessionContext>((m,_)=>m switch {
                "get_SessionId"=>id,"get_IsPrivateServer"=>local,_=>null });
            host.StartSession(Session("unacknowledged",true));
            Need(Inventory.SessionGate.Token==null,"package enabled a host without private acknowledgement");
            Environment.SetEnvironmentVariable("RF4_OFCM_PRIVATE_SERVER_ONLY","1");
            host.StartSession(Session("public",false));
            Need(Inventory.SessionGate.Token==null,"public session armed F8");
            host.StartSession(Session("offline",true));
            var token=Inventory.SessionGate.Token??throw new Exception("extracted manifest did not arm F8");
            int opened=0;Need(Inventory.SessionGate.Publish(token,()=>opened++),"private session refused F8");
            Environment.SetEnvironmentVariable("RF4_LENS_OFFLINE","0");
            Need(!Inventory.SessionGate.Publish(token,()=>opened++),"explicit opt-out ignored");
            host.EndSession();Environment.SetEnvironmentVariable("RF4_LENS_OFFLINE",null);
            Need(!Inventory.SessionGate.Publish(token,()=>opened++) && opened==1,"expired token armed F8");
            Console.WriteLine("Installed manifest: F8 armed in a private session without a Lens environment variable; unacknowledged/public/revoked/opt-out denied.");
            return;
        }
        if(args.Length<1)throw new ArgumentException("path to staged mod.json required");
        var manifest=ManifestLoader.LoadFromFile(Path.GetFullPath(args[0]));
        Need(manifest.Id=="community.privateliang.rf4lens","host rejected identity");Console.WriteLine("Official OFCM manifest loader: OK");
        var scratch=Directory.CreateTempSubdirectory("lens-check-").FullName;
        try{
            InventoryChecks.Run(scratch);
            // Stage the real package for the upstream managed loader, with no network or game.
            var hostPkg=Directory.CreateDirectory(Path.Combine(scratch,"mods","community.privateliang.rf4lens"));
            var pkg=Path.GetDirectoryName(Path.GetFullPath(args[0]))!;
            foreach(var f in new[]{"mod.json","RF4Lens.Managed.dll"})File.Copy(Path.Combine(pkg,f),Path.Combine(hostPkg.FullName,f));
            var child=new System.Diagnostics.ProcessStartInfo("dotnet"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
            child.ArgumentList.Add(typeof(Checks).Assembly.Location);child.ArgumentList.Add("--host-only");child.ArgumentList.Add(hostPkg.Parent!.FullName);
            using(var proc=System.Diagnostics.Process.Start(child)!){Console.Write(proc.StandardOutput.ReadToEnd());proc.WaitForExit();Need(proc.ExitCode==0,"host process");}
            Console.WriteLine("Staged managed DLL: upstream host load, game-ready, local command, shutdown OK");
            using(var src=Sources.Open(typeof(Fixture<>).Assembly.Location)){
                var row=src.Types.Single(t=>t.Full=="LensChecks.Fixture`1");
                var fields=src.Read(row);
                Need(fields.Count(m=>m.Name=="Read")==2 && fields.Where(m=>m.Name=="Read").Select(m=>m.Path).Distinct().Count()==2,"overloads");
                Need(fields.Any(m=>m.Kind=="属性"&&m.Signature.Contains("Item[Int32]")),"indexer");
                Need(fields.Any(m=>m.Kind=="字段"&&m.Signature.Contains("T Tag")),"field");
                Need(fields.Any(m=>m.Signature.Contains("TResult& other")),"generic");
                Need(Sources.Search(src,"Fixture`1+Nested").Single().Ns=="LensChecks","nested");
                Console.WriteLine("Assembly declarations: exact overloads, indexer, generic/byref, nested type OK");}
            string dest=Path.Combine(scratch,"test.lens.json");bool allowed=false;
            Environment.SetEnvironmentVariable("RF4_OFCM_PRIVATE_SERVER_ONLY","1");
            Environment.SetEnvironmentVariable("RF4_LENS_OFFLINE",null);
            var mock=Proxy.Make<IGameInteropApi>((m,a)=>m switch{
                "get_IsAvailable"=>true,
                "FindTypes" when (string)a[0]! == "Example.Bell"=>new[]{Desc("Bell")},
                "FindTypes" when (string)a[0]! == "Bell"=>new[]{Desc("Bell"),Desc("BellGroup")},
                "FindTypes" when (string)a[0]! == "Many"=>Enumerable.Range(0,25).Select(i=>Desc("Many"+i)).ToArray(),
                "GetType"=>null,
                "GetMembers"=>new[]{new GameMemberDescriptor("Update",GameMemberKind.Method,"System.Void",false,true,false,false,1)},
                _=>throw new Exception("outside reader: "+m)});
            var game=Proxy.Make<IGameReadOnlyApi>((m,a)=>{Need(m=="TryGetScene","unexpected value access");a[0]=new SceneSnapshot("Mock lake","unused",1);return true;});
            var options=new Dictionary<string,string>();
            var ctx=Proxy.Make<IModContext>((m,a)=>m switch{"get_Interop"=>mock,"get_Game"=>game,"get_Settings"=>options,_=>throw new Exception("extra capability used")});
            var session=Proxy.Make<ISessionContext>((m,a)=>m=="get_IsPrivateServer"?allowed:throw new Exception("unexpected session data"));
            ChatCommandResult Capture(string q)=>LensMod.Capture(ctx,new ChatCommandContext("!lens "+q,"lens",[q],session),dest);
            void Local(string q){var res=Capture(q);Need(res.Handled&&res.SuppressMessage&&!res.Broadcast,"command forwarded");}
            allowed=true;Local("Example.Bell");Need(!File.Exists(dest),"no opt-in");
            options["offlineWorkbench"]="true";
            allowed=false;Local("Example.Bell");Need(!File.Exists(dest),"public session");
            allowed=true;Local("Bell");using(var partial=Sources.Open(dest)){Need(partial.Types.Count==2&&partial.Read(partial.Types[0]).Count==0,"ambiguous");}
            Local("Example.Bell");using(var capture=Sources.Open(dest)){var row=capture.Types.Single();var member=capture.Read(row).Single();Need(member.Path==""&&member.Signature.Contains("1 个参数"),"invented a signature");}
            Local("Many");using(var many=Sources.Open(dest)){Need(many.Types.Count==24&&many.Note.Contains("缩小"),"truncated");}
            Local("--scene");using(var scene=Sources.Open(dest)){Need(!scene.Types.Any()&&scene.Note.Contains("Mock lake"),"scene");}
            var prior=File.ReadAllBytes(dest);Local("x");Need(prior.SequenceEqual(File.ReadAllBytes(dest)),"overwrote previous capture");
            File.WriteAllText(dest,"{\"Schema\":77}");try{using var bad=Sources.Open(dest);throw new Exception("bad schema accepted");}catch(InvalidDataException){}
            Console.WriteLine("Managed capture -> desktop import: private/opt-in gates, ambiguous/exact/truncated search, scene, stale capture, schema OK");
            if(args.Length>=2){
                string file=Path.GetFullPath(args[1]); using var report=Sources.Open(file);
                var candidate=report.Types.FirstOrDefault(t=>t.Name=="BellSoundController")
                    ??report.Types.FirstOrDefault(t=>report.Read(t).Count>2)??report.Types.First();
                Console.WriteLine($"Local file {Path.GetFileName(file)} / {report.Types.Count} types; {candidate.Full} / {report.Read(candidate).Count} members");
                // Run the actual form and its handlers against the file rather than a mocked search list.
                var app=new System.Windows.Application{ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};
                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
                var window=new Workspace(new History{Transient=true});
                window.WindowStartupLocation=System.Windows.WindowStartupLocation.Manual;window.Left=-16000;window.Top=-16000;
                T Ctrl<T>(string n) where T:class=>(T)window.FindName(n);
                void Click(string n)=>Ctrl<System.Windows.Controls.Button>(n).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                void Pump()=>System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                void Finish(Task task){while(!task.IsCompleted){Pump();Thread.Sleep(8);}task.GetAwaiter().GetResult();Pump();}
                void Snap(string fileName){
                    window.UpdateLayout();Pump();var grid=(System.Windows.FrameworkElement)window.Content;
                    var image=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(grid.ActualWidth),(int)Math.Ceiling(grid.ActualHeight),96,96,System.Windows.Media.PixelFormats.Pbgra32);
                    image.Render(grid);var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                    using var stream=File.Create(fileName);png.Save(stream);
                }
                window.Show();Pump();
                var imageOpt=args.Skip(2).FirstOrDefault(x=>x.StartsWith("--image="))?[8..];
                if(imageOpt!=null)Snap(Path.ChangeExtension(imageOpt,"welcome.png"));
                window.Bind(Sources.Open(file));Pump();
                var q=Ctrl<System.Windows.Controls.TextBox>("Query");var rows=Ctrl<System.Windows.Controls.ListBox>("Results");
                var members=Ctrl<System.Windows.Controls.ListBox>("Members");
                q.Text=candidate.Full;rows.SelectedIndex=0;Need(members.Items.Count==report.Read(candidate).Count,"window detail");
                Click("Star");Click("navFav");Need(rows.Items.Count==1,"favorites");
                Click("navRecent");Need(rows.Items.Count==1,"recents");q.Text="unmatched___test___";Need(rows.Items.Count==0&&members.Items.Count==0,"stale results");
                Click("navAll");q.Text=candidate.Full;rows.SelectedIndex=0;
                foreach(var opt in args.Skip(2).Where(x=>x.StartsWith("--retail="))){
                    using var evidence=new RetailEvidence(opt[9..],candidate.Full);
                    var ms=evidence.Read(evidence.Types.Single());Console.WriteLine($"{evidence.Note}; {ms.Count} members.");
                    if(candidate.Name=="BellSoundController")Need(ms.Count(m=>m.Kind=="字段")==4 && ms.Count(m=>m.Kind=="方法")==5 && ms.Any(m=>m.Name=="BiteLevelChanged"),"retail sample");
                    Finish(window.CompareAsync(opt[9..],candidate.Full));Need(members.Items.Count==ms.Count,"retail WPF");
                    Click("tabField");Need(members.Items.Count==ms.Count(m=>m.Kind=="字段"),"kind filter");
                    Click("tabAll");var filter=Ctrl<System.Windows.Controls.TextBox>("Filter");filter.Text="BiteLevelChanged";
                    Need(members.Items.Count==ms.Count(m=>m.Signature.Contains("BiteLevelChanged",StringComparison.OrdinalIgnoreCase)),"member filter");filter.Clear();
                    members.SelectedIndex=ms.ToList().FindIndex(m=>m.Name=="BiteLevelChanged");
                    if(members.SelectedIndex>=0)members.ScrollIntoView(members.SelectedItem);Pump();
                    if(imageOpt!=null){Snap(imageOpt);window.Width=920;window.Height=640;Pump();Snap(Path.ChangeExtension(imageOpt,"compact.png"));window.Width=1220;window.Height=800;}
                    Click("Back");Need(q.Text==candidate.Full && members.Items.Count==report.Read(candidate).Count,"back lost selection");
                }
                window.Close();Console.WriteLine("Actual WPF search, selection, favorites, recent, kind/filter, no-match and source navigation: OK");
            }
        }finally{Directory.Delete(scratch,true);}
    }
}
