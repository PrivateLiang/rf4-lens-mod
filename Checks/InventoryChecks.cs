using RF4Lens;
using RF4Lens.Inventory;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Text.Json;
namespace LensChecks;

internal static class InventoryChecks
{
    static void Require(bool x,string msg){if(!x)throw new Exception(msg);}
    internal static void Run(string scratch){
        var dir=Path.Combine(scratch,"inventory");var d=Settings.Load(dir);var rng=new Random(4);
        Require(d.MinSeconds==120&&d.MaxSeconds==300&&d.PerObject==50&&d.KeepHours==24&&Enumerable.Range(0,250).All(_=>d.IntervalMs(rng) is >=120000 and <=300000),"default schedule / retention");
        try{(d with{MaxSeconds=1}).Save(dir);throw new Exception("accepted crossed intervals");}catch(InvalidDataException){}
        var session=Journal.NewId();var t=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-5000;
        var a=new Item("示例场景","root","/Dock[0]","Dock",false,false,new[]{"UnityEngine.Transform"});
        var b=new Item("示例场景","child","/Dock[0]/Bell[1]","Bell",true,false,new[]{"LensChecks.Proxy","Example.Missing"});
        Shot Snap(long stamp,params Item[] items)=>new(new(1,Journal.NewId(),session,stamp,"session","complete",items.Length),items.ToList());
        var cfg=d with{PerObject=2,PageRows=5};cfg.Save(dir);
        var first=Snap(t,a,b);Journal.Write(dir,first,cfg);
        var file=Path.Combine(Journal.Inbox(dir),first.Head.Batch+".ndjson");
        File.Copy(file,file+".copy.ndjson");File.WriteAllText(Path.Combine(Journal.Inbox(dir),"broken.ndjson"),"{}");
        var discarded=Snap(t,a);Journal.Write(dir,discarded,cfg,_=>false);
        var later=Snap(t+100,a with{Self=true,Active=true});Journal.Write(dir,later,cfg);
        var mid=Snap(t+50,a);Journal.Write(dir,mid with{Head=mid.Head with{State="partial",Reason="scene"}},cfg);
        var old=Snap(t-cfg.KeepHours*3600000L-1,b);Journal.Write(dir,old,cfg);
        var msg=InventoryDb.Sync(dir,cfg,t+100,true);
        Require(msg.Contains("隔离")&&!Directory.GetFiles(Journal.Inbox(dir),"*.ndjson").Any(),"journal ingestion / acknowledgment");
        using(var db=new InventoryDb(dir)){
            var batches=db.Batches(cfg.PageRows);Require(batches.Count==3&&batches[1].Label.Contains("部分"),"idempotence / stale / revoked");
            var retained=db.Objects(first.Head.Batch,"bell",10,0).Single();
            Require(retained.Self=="开"&&retained.Active=="否"&&db.Objects(first.Head.Batch,"Dock",10,0).Count==1,"cap/activation/search");
            Require(db.History(session+":root",50).Count==2&&db.History(session+":root",50)[0].Contains("自身开"),"out-of-order retain newest N");
            var other=Snap(t+3,a);db.Import(other with{Head=other.Head with{Session=Journal.NewId()}});
            Require(db.History(session+":root",50).Count==2,"session identity");
            db.Prune(cfg,t+cfg.KeepHours*3600000L+101);Require(db.Batches(10).Count==0,"age cleanup without new intake");
        }
        var evidence=Snap(t+105,a,b);Journal.Write(dir,evidence,cfg);
        var tooLong=Snap(t,new Item("S","huge","/x","x",true,true,new[]{new string('X',1048576)}));
        Journal.Write(dir,tooLong,cfg with{BatchMiB=1});var capped=Journal.Read(Path.Combine(Journal.Inbox(dir),tooLong.Head.Batch+".ndjson"),1048576);Require(capped.Head.State=="partial"&&capped.Head.Count==0,"oversize complete row");
        InventoryDb.Sync(dir,cfg,t+110,true);
        Console.WriteLine("Inventory NDJSON → Windows SQLite: offline gate at publish, corrupt/duplicate/expired/out-of-order batches, partial rows, two retention limits OK");
        Ui(dir);
        if(Environment.GetEnvironmentVariable("RF4_LENS_WORKSPACE_BATCH") is {Length:>0} input &&
           Environment.GetEnvironmentVariable("RF4_LENS_WORKSPACE_INTEROP") is {Length:>0} dlls)
            RetailUi(input,dlls,Path.Combine(scratch,"retail-workspace"));
        if(Environment.GetEnvironmentVariable("RF4_LENS_FIXTURE_INBOX") is {Length:>0} inbox)Fixture(inbox,Path.Combine(scratch,"actual-player"));
    }
    static void RetailUi(string input,string dlls,string dir){
        // Import a copy into a scratch database; the original receipt stays untouched.
        var cfg=Settings.Load(dir);var shot=Journal.Read(input,cfg.SpoolMiB*1048576L);
        var type=shot.Items.SelectMany(i=>i.Components).First(n=>n.StartsWith("RF4.Client.",StringComparison.Ordinal));
        using(var db=new InventoryDb(dir))db.Import(shot);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var w=new Workspace(new RF4Lens.History{Transient=true},dir){ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-2500};
        w.SetFolder(dlls);var pane=w.ScenePage();
        void Wait(Func<bool> ok){var sw=System.Diagnostics.Stopwatch.StartNew();while(!ok()){if(sw.Elapsed.TotalSeconds>20)throw new Exception("retail workspace: "+pane.JumpNote.Text);Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);Thread.Sleep(10);}}
        try{
            w.Show();pane.FilterComponent(type);Wait(()=>pane.ComponentPick.Items.Contains(type));
            pane.ComponentPick.SelectedItem=type;var row=((ObjectView)pane.Objects.SelectedItem).Key;
            pane.JumpType.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(()=>!pane.IsVisible && w.PathLabel.Text==type && w.Members.Items.Count>0);var count=w.Members.Items.Count;
            w.ReturnScene.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(()=>pane.IsVisible && (pane.Objects.SelectedItem as ObjectView)?.Key==row);
            Console.WriteLine($"Retail workspace: {shot.Items.Count} captured rows; {type} -> {count} members -> same selected object OK");
        }finally{w.Close();}
    }
    // Explicit input: the isolated Unity sample run only. Read copies, never consume the originals.
    static void Fixture(string inbox,string dir){
        var cfg=Settings.Load(dir);var shots=Directory.GetFiles(inbox,"*.ndjson").Select(p=>Journal.Read(p,cfg.BatchMiB*1048576L)).OrderBy(x=>x.Head.UtcMs).ToList();
        var first=shots.First();var additive=shots.Single(s=>s.Head.Reason=="scene");var off=long.Parse(File.ReadAllText(Path.Combine(inbox,"..","..","gate-ended.txt")));
        Require(first.Head.Reason=="session"&&first.Items.Count==3&&additive.Items.Count==6&&shots.All(s=>s.Head.State=="complete"&&s.Head.UtcMs<=off)&&shots.Any(s=>s.Head.Reason=="interval"),"Player: entry/additive/interval/revocation");
        Require(additive.Items.Select(x=>x.SceneKey).Distinct().Count()==2 && additive.Items.Select(x=>x.Key).Distinct().Count()==6,"Player: two scene instances");
        var light=first.Items.Single(x=>x.Name=="Directional Light");Require(!light.Self&&!light.Active&&light.Components.Contains("UnityEngine.Light"),"Player: disabled object with actual native component type");
        Directory.CreateDirectory(Journal.Inbox(dir));foreach(var f in Directory.GetFiles(inbox,"*.ndjson"))File.Copy(f,Path.Combine(Journal.Inbox(dir),Path.GetFileName(f)));
        InventoryDb.Sync(dir,cfg,shots.Last().Head.UtcMs,true);
        using var db=new InventoryDb(dir);Require(db.Objects(additive.Head.Batch,"Directional Light",20,0).Count==2&&db.History(first.Head.Session+":"+light.Key,50).Count==shots.Count,"Player → SQLite: additive rows / stable history");
        Console.WriteLine($"Isolated Unity Player → OFCM Core session → companion → NDJSON → desktop SQLite: {shots.Count} batches, 3 → 6, two same-name scenes, disabled light, end gate OK");
        Ui(dir,first.Head.Session+":"+light.Key,shots.Count);
    }
    static void Ui(string dir,string? fixtureKey=null,int historyCount=1){
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var w=new Workspace(new RF4Lens.History{Transient=true},dir){ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-2500,Top=0};
        var pane=w.ScenePage();T Find<T>(string name) where T:FrameworkElement=>(T)pane.FindName(name);
        static void Wait(Func<bool> pred){var sw=System.Diagnostics.Stopwatch.StartNew();while(!pred()){if(sw.Elapsed.TotalSeconds>10)throw new Exception("inventory UI timed out");Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);Thread.Sleep(10);}}
        try{w.Show();var grid=Find<DataGrid>("Objects");Wait(()=>grid.Items.Count==(fixtureKey==null?2:6));var search=Find<TextBox>("Search");
            if(fixtureKey==null){search.Text="Bell";Wait(()=>grid.Items.Count==1);grid.SelectedIndex=0;}
            else grid.SelectedItem=grid.Items.OfType<ObjectView>().Single(x=>x.Key==fixtureKey);
            Wait(()=>Find<ListBox>("Trail").Items.Count==historyCount);
            if(fixtureKey==null){
                w.SetFolder(Path.GetDirectoryName(typeof(InventoryChecks).Assembly.Location)!);
                Find<ComboBox>("ComponentPick").SelectedItem="Example.Missing";
                Find<Button>("JumpType").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait(()=>Find<TextBlock>("JumpNote").Text.Contains("没有"));
                Find<ComboBox>("ComponentPick").SelectedItem="LensChecks.Proxy";
                Find<Button>("JumpType").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait(()=>w.Heading.Text=="Proxy"&&w.Members.Items.Count>0);
                Require(w.OwnedWindows.Count==0 && !pane.IsVisible,"definition in same window");
                w.ReturnScene.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Wait(()=>pane.IsVisible && search.Text=="Bell");
                Require((grid.SelectedItem as ObjectView)?.Name=="Bell","back preserved selection");
                Find<Button>("JumpType").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Wait(()=>!pane.IsVisible);
                w.FindObjects.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Wait(()=>pane.IsVisible && search.Text=="LensChecks.Proxy" && grid.Items.Count==1);
                Console.WriteLine("One workspace: exact component -> declaration -> same object, reverse search and missing-definition state OK");
            }
            var image=Environment.GetEnvironmentVariable("RF4_LENS_CHECK_IMAGE");if(!string.IsNullOrEmpty(image)){
                w.UpdateLayout();var root=(FrameworkElement)w.Content;var bmp=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);bmp.Render(root);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using var f=File.Create(fixtureKey==null?image:Path.Combine(Path.GetDirectoryName(Path.GetFullPath(image))!,"inventory-player.png"));encoder.Save(f);}
            Find<Button>("SettingsButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(Find<ScrollViewer>("Editor").IsVisible,"settings screen");
            var box=Find<StackPanel>("Inputs").Children.OfType<DockPanel>().First().Children.OfType<TextBox>().Single();box.Text="101";
            Find<Button>("SaveSettings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Require(Settings.Load(dir).MinSeconds==101,"settings UI persisted");
            Console.WriteLine("Inventory WPF: batch, filter, object history, settings save OK");
        }finally{w.Close();}
    }
}
