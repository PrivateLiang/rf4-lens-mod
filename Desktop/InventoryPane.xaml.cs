using RF4Lens.Inventory;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace RF4Lens;
internal sealed class InventoryLoop:IDisposable
{
    readonly DispatcherTimer timer=new();readonly string home;bool busy,closed;
    internal Settings Config{get;private set;}=Settings.Defaults();
    internal string Message{get;private set;}="正在检查本机日志…";
    internal event Action? Changed;
    bool prune=true;
    internal InventoryLoop(string home){this.home=home;timer.Interval=TimeSpan.FromSeconds(Config.RefreshSeconds);timer.Tick+=(_,_)=>Refresh();timer.Start();Refresh();}
    internal async void Refresh(){
        if(busy||closed)return;busy=true;
        try{var last=Config;var force=prune;
            var result=await Task.Run(()=>{var cfg=Settings.Load(home);return (cfg,InventoryDb.Sync(home,cfg,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),force||cfg.PerObject!=last.PerObject));});
            Config=result.cfg;Message=result.Item2;prune=false;timer.Interval=TimeSpan.FromSeconds(Config.RefreshSeconds);
        }catch(Exception e){Message="同步暂停："+e.Message;}
        finally{busy=false;if(!closed)Changed?.Invoke();}
    }
    public void Dispose(){closed=true;timer.Stop();}
}
public partial class InventoryPane:UserControl,IDisposable
{
    readonly InventoryLoop loop;readonly string home;readonly Dictionary<string,TextBox> boxes=new();
    long offset;int gen,trailGen;bool setting,bind,closed;Settings? baseConfig;
    internal event Action<string>? Inspect;
    bool exact;
    internal InventoryPane(InventoryLoop loop,string home){
        this.loop=loop;this.home=home;InitializeComponent();
        var fields=new (string,string)[]{("minSeconds","最短采集间隔（秒）"),("maxSeconds","最长采集间隔（秒）"),("keepHours","保留时长（小时）"),("perObject","每个对象最多保留（条）"),("objectsPerCapture","每批最多对象数"),("objectsPerFrame","每帧最多对象数"),("frameBudgetMs","每帧遍历预算（毫秒）"),("refreshSeconds","配置和日志检查间隔（秒）"),("batchMiB","单批日志额度（MiB）"),("spoolMiB","日志目录额度（MiB）"),("pageRows","每页对象数 / 批次菜单上限")};
        foreach(var (key,label) in fields){
            var row=new DockPanel{Margin=new Thickness(0,3,0,3)};var box=new TextBox{Width=100,Padding=new Thickness(4),HorizontalAlignment=HorizontalAlignment.Right};System.Windows.Automation.AutomationProperties.SetName(box,label);
            DockPanel.SetDock(box,Dock.Right);row.Children.Add(box);row.Children.Add(new TextBlock{Text=label,Width=272,VerticalAlignment=VerticalAlignment.Center});Inputs.Children.Add(row);boxes[key]=box;
        }
        IsVisibleChanged+=(_,_)=>{if(IsVisible)SyncView();};loop.Changed+=SyncView;
    }
    public void Dispose(){closed=true;gen++;trailGen++;loop.Changed-=SyncView;}
    internal void FocusSearch(){if(!setting){Search.Focus();Search.SelectAll();}}
    internal void FilterComponent(string name){if(setting)ShowEditor(false);Search.Text=name;exact=true;offset=0;SyncView();}
    internal void ShowNote(string message)=>JumpNote.Text=message;
    void RefreshComponents(){
        var names=(Objects.SelectedItem as ObjectView)?.ComponentNames??[];
        var keep=ComponentPick.SelectedItem as string;ComponentPick.ItemsSource=names;
        int ix=Array.IndexOf(names,keep);
        ComponentPick.SelectedIndex=ix>=0?ix:(names.Length==0?-1:0);
    }
    void ComponentChanged(object s,SelectionChangedEventArgs e)=>JumpType.IsEnabled=ComponentPick.SelectedItem is string n && n.Length>0 && !n.StartsWith("<");
    void JumpClick(object s,RoutedEventArgs e){if(ComponentPick.SelectedItem is string n){FollowLatest.IsChecked=false;Inspect?.Invoke(n);}}
    async void SyncView(){
        if(closed||setting||!IsVisible)return;int ticket=++gen;
        var old=Batches.SelectedValue as string;bool latest=FollowLatest.IsChecked==true;
        string q=Search.Text;var strict=exact;var selected=(Objects.SelectedItem as ObjectView)?.Key;var limit=loop.Config.PageRows;long position=offset;
        try{
            var result=await Task.Run(()=>{using var db=new InventoryDb(home);var batches=db.Batches(limit);
                var id=latest?batches.FirstOrDefault()?.Id:batches.FirstOrDefault(b=>b.Id==old)?.Id??batches.FirstOrDefault()?.Id;
                long start=id!=old?0:position;
                var rows=id==null?new List<ObjectView>():db.Objects(id,q,limit==int.MaxValue?limit:limit+1,start,strict);
                return (batches,id,start,rows);});
            if(closed||setting||ticket!=gen)return;
            bind=true;try{
                Batches.ItemsSource=result.batches;Batches.SelectedValue=result.id;offset=result.start;
                var rows=result.rows.Take(limit).ToList();Objects.ItemsSource=rows;Objects.SelectedItem=rows.FirstOrDefault(x=>x.Key==selected)??rows.FirstOrDefault();
                EmptyBox.Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
                Empty.Text=result.id==null?"还没有采集批次。进入已隔离的本地 OFCM 会话后，场景会自动出现；不用输入命令。":q.Length>0?"本页没有匹配对象。换个搜索词，或返回上一页。":"这批没有保留的对象行。可查看批次状态或选择其他批次。";
                Prev.IsEnabled=offset>0;Next.IsEnabled=result.rows.Count>limit;Page.Text=rows.Count==0?"0 条":$"第 {offset+1}–{offset+rows.Count} 条";
            }finally{bind=false;}
            Status.Text=loop.Message+"  ·  "+(strict?"只列出挂有这个组件的对象；改搜索词即可恢复普通搜索。":loop.Config.Enabled?"自动采集已开启":"采集已暂停");RefreshComponents();LoadHistory();
        }catch(Exception e){if(ticket==gen&&!closed)Status.Text="读取清单失败："+e.Message;}
    }
    async void LoadHistory(){int ticket=++trailGen;var key=(Objects.SelectedItem as ObjectView)?.Key;Trail.ItemsSource=null;if(key==null)return;
        try{var rows=await Task.Run(()=>{using var db=new InventoryDb(home);return db.History(key,loop.Config.PerObject);});if(ticket==trailGen&&!closed)Trail.ItemsSource=rows;}
        catch(Exception e){if(ticket==trailGen&&!closed)Status.Text="读取历史失败："+e.Message;}}
    void Selected(object s,SelectionChangedEventArgs e){if(!bind){ShowNote("");RefreshComponents();LoadHistory();}}
    void Find(object s,TextChangedEventArgs e){exact=false;offset=0;if(IsLoaded)SyncView();}
    void BatchChanged(object s,SelectionChangedEventArgs e){if(!bind){FollowLatest.IsChecked=Batches.SelectedIndex==0;offset=0;SyncView();}}
    void FollowClick(object s,RoutedEventArgs e){offset=0;SyncView();}
    void Previous(object s,RoutedEventArgs e){offset=Math.Max(0,offset-loop.Config.PageRows);SyncView();}
    void Forward(object s,RoutedEventArgs e){offset+=loop.Config.PageRows;SyncView();}
    void ShowEditor(bool yes){setting=yes;++gen;Editor.Visibility=yes?Visibility.Visible:Visibility.Collapsed;ToolsBar.Visibility=Browse.Visibility=yes?Visibility.Collapsed:Visibility.Visible;SettingsButton.Visibility=yes?Visibility.Collapsed:Visibility.Visible;if(!yes)SyncView();}
    void Edit(object s,RoutedEventArgs e){
        string note="";try{baseConfig=Settings.Load(home);}catch(Exception ex){baseConfig=Settings.Defaults();note="当前配置无效。下面是默认值，保存可修复："+ex.Message;}
        var node=JsonSerializer.SerializeToNode(baseConfig,Settings.Json)!;foreach(var (k,b) in boxes)b.Text=node[k]!.ToString();Enable.IsChecked=baseConfig.Enabled;ShowEditor(true);Status.Text=note;
    }
    void Save(object s,RoutedEventArgs e){try{
        var node=JsonSerializer.SerializeToNode(baseConfig,Settings.Json)!;node["enabled"]=Enable.IsChecked==true;
        foreach(var (k,b) in boxes){if(!int.TryParse(b.Text,out int n)||n<1){b.Focus();throw new InvalidDataException("请填写正整数。");}node[k]=n;}
        Settings.Parse(node.ToJsonString()).Save(home);loop.Refresh();ShowEditor(false);
    }catch(Exception ex){Status.Text="未保存："+ex.Message;}}
    void Cancel(object s,RoutedEventArgs e)=>ShowEditor(false);
}
