using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace RF4Lens;
public partial class Workspace : Window
{
    const int Page=120;
    readonly History history;
    IShapeSource? source, prior;
    IReadOnlyList<Member> all=[];
    TRow? current;
    int mode,pageSize=Page,generation,priorMode;
    bool busy,ready,closed;
    string kind="全部",priorQuery="",priorType="";
    static Visibility V(bool yes)=>yes?Visibility.Visible:Visibility.Collapsed;
    static readonly Brush ActiveRail=new SolidColorBrush(Color.FromRgb(47,78,86));
    static readonly Brush TabOn=new SolidColorBrush(Color.FromRgb(222,240,230));
    static readonly Brush TabText=new SolidColorBrush(Color.FromRgb(32,91,75));

    InventoryLoop? inventoryLoop;
    InventoryPane? pane;
    readonly string dataHome;
    TypeFolder? folder;
    bool inScene,fromObject;
    internal void SetFolder(string dir)=>folder=new TypeFolder(dir);
    void InventoryClick(object sender,RoutedEventArgs e)=>ScenePage();
    internal InventoryPane ScenePage(){
        ++generation;
        if(pane==null){
            inventoryLoop??=new(dataHome);pane=new(inventoryLoop,dataHome);
            pane.Inspect+=async name=>await InspectComponent(name);SceneHost.Content=pane;
        }
        SwitchPage(true);return pane;
    }
    void SwitchPage(bool scene){
        inScene=scene;SceneHost.Visibility=SceneGuide.Visibility=V(scene);
        TypeBody.Visibility=TypeTools.Visibility=TypeResults.Visibility=V(!scene);
        navScene.Background=scene?ActiveRail:Brushes.Transparent;
        Button[] nav=[navAll,navFav,navRecent];for(int i=0;i<nav.Length;i++)nav[i].Background=!scene&&mode==i?ActiveRail:Brushes.Transparent;
        Crumb.Text=scene?"场景对象":mode==1?"收藏夹":mode==2?"最近访问":"类型与成员";
        ReturnScene.Visibility=V(!scene && fromObject);
        Options.Visibility=V(!scene);CopyQueryCommand.IsEnabled=!scene && current!=null;
        if(scene)Say("场景对象来自所选批次。类型定义来自本地文件。");
    }
    internal async Task InspectComponent(string name){
        int ticket=++generation;pane?.ShowNote("正在查找 "+name+" 的定义…");
        try{
            IShapeSource? next=null;
            if(folder!=null){
                var paths=await folder.Find(name);if(closed||generation!=ticket)return;
                if(paths.Count!=1){pane?.ShowNote(paths.Count==0?$"本机绑定里没有 {name} 的同名定义。":"多个文件都声明了这个完整名："+string.Join("、",paths.Select(Path.GetFileName))+"。请到「类型与成员」分别核对。");return;}
                next=await Task.Run(()=>Sources.Open(paths[0]));
                if(closed||generation!=ticket){next.Dispose();return;}
            }else if(source is not AssemblySource || !source.Types.Any(t=>t.Full==name)){
                pane?.ShowNote($"尚未找到 {name}。先点「打开类型文件」选择含这个组件的程序集，再回这里查。");return;
            }
            pane?.ShowNote("");fromObject=true;mode=0;SwitchPage(false);
            if(next!=null){prior?.Dispose();prior=null;Bind(next);}
            busy=true;Query.Text=name;busy=false;RefreshTypes(name);
            Say("正在看组件的类型定义。点「返回场景对象」可回到刚才的记录。");
        }catch(Exception ex){if(ticket==generation&&!closed)pane?.ShowNote("查定义失败："+ex.Message);}
    }
    void FindObjectsClick(object sender,RoutedEventArgs e){if(current!=null)ScenePage().FilterComponent(current.Full);}
    public Workspace():this(History.Load()){}

    internal Workspace(History h,string? home=null){
        dataHome=home??Inventory.Settings.Home;history=h;InitializeComponent();ready=true;
        if(!h.Transient)Loaded+=(_,_)=>inventoryLoop??=new(dataHome);
        Closed+=(_,_)=>{pane?.Dispose();inventoryLoop?.Dispose();};
        PreviewKeyDown+=Keys;
        DragOver+=(_,e)=>{e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
        Drop+=async (_,e)=>{if(e.Data.GetData(DataFormats.FileDrop) is string[]{Length:1} files)await OpenAsync(files[0]);};
        Closed+=(_,_)=>{closed=true;++generation;source?.Dispose();prior?.Dispose();};
        RefreshTypes();Say("就绪  ·  可把自己的程序集或摘录文件拖进窗口。");
    }
    void Say(string s){Status.Text=s;Status.ToolTip=s;}
    string KeyOf(TRow t)=>source!.Id+"|"+t.Full;
    void Keys(object sender,KeyEventArgs e){
        if(Keyboard.Modifiers==ModifierKeys.Control){
            if(e.Key is Key.K or Key.L){if(inScene)pane?.FocusSearch();else{Query.Focus();Query.SelectAll();}}
            else if(e.Key==Key.O)OpenClick(this,new());
            else if(e.Key==Key.D && !inScene)StarClick(this,new());
            else return;
        }else if(Query.IsKeyboardFocused && e.Key is Key.Down or Key.Enter && Results.Items.Count>0){
            Results.SelectedIndex=0;Results.Focus();((ListBoxItem?)Results.ItemContainerGenerator.ContainerFromIndex(0))?.Focus();
        }else if(e.Key==Key.Escape && Filter.IsKeyboardFocused)Filter.Clear();
        else if(e.Key==Key.Escape && Query.IsKeyboardFocused)Query.Clear();
        else return;e.Handled=true;
    }
    async void OpenClick(object sender,RoutedEventArgs e){
        var d=new OpenFileDialog{Title="打开自己的程序集或 Lens 摘录",Filter="可读取的文件|*.dll;*.lens.json|托管程序集|*.dll|运行时摘录|*.lens.json"};
        if(d.ShowDialog(this)==true)await OpenAsync(d.FileName);
    }
    public async Task OpenAsync(string path){
        int gen=++generation;Say("正在读取 "+Path.GetFileName(path)+"…");
        try{var s=await Task.Run(()=>Sources.Open(path));if(closed||gen!=generation){s.Dispose();return;}
            prior?.Dispose();prior=null;fromObject=false;SwitchPage(false);Bind(s);
        }catch(Exception ex){if(!closed&&gen==generation)Say("打开失败："+(ex is BadImageFormatException?"不是有效的托管程序集。":ex.Message)+"　已有视图保留。");}
    }
    async void LiveClick(object sender,RoutedEventArgs e){
        if(!File.Exists(Excerpt.LocalFile)){Say("未找到实机摘录：在已配置的离线会话输入 !lens 类型名，再点「读取摘录」。");return;}
        await OpenAsync(Excerpt.LocalFile);
    }
    async void CompareClick(object sender,RoutedEventArgs e){
        string exact=current?.Full??Query.Text.Trim();
        if(exact.Length==0){Query.Focus();Say("先选择类型，或在左侧输入完整类型名，再核对本地零售记录。");return;}
        var d=new OpenFileDialog{Title="选择同批导出的 types.jsonl",Filter="零售类型记录|types.jsonl"};
        if(d.ShowDialog(this)==true)await CompareAsync(d.FileName,exact);
    }
    internal async Task CompareAsync(string path,string exact){
        int gen=++generation;Say("正在本地核对 "+exact+"…");
        try{var s=await Task.Run(()=>new RetailEvidence(path,exact));if(closed||gen!=generation){s.Dispose();return;}
            if(prior==null && source is not RetailEvidence){prior=source;source=null;priorQuery=Query.Text;priorType=current?.Full??"";priorMode=mode;}
            Bind(s);
        }catch(Exception ex){if(!closed&&gen==generation)Say("核对失败："+ex.Message+"　已有视图保留。");}
    }
    void BackClick(object sender,RoutedEventArgs e){
        if(prior==null)return;++generation;var s=prior;prior=null;Bind(s);
        busy=true;mode=priorMode;Query.Text=priorQuery;busy=false;RefreshTypes(priorType);
    }
    internal void Bind(IShapeSource s){
        var old=source;source=s;old?.Dispose();current=null;mode=0;pageSize=Page;
        busy=true;Query.Clear();busy=false;RefreshTypes(s.Types.Count==1?s.Types[0].Full:null);
        Back.Visibility=V(prior!=null);
        Say(s.Label+"  ·  "+(s is ExcerptSource?"仅代表采集时刻":s is RetailEvidence?"仅显示选中的定义":"已读取 "+s.Types.Count.ToString("N0")+" 个类型，未执行程序集"));
        Query.Focus();
    }
    void QueryChanged(object sender,TextChangedEventArgs e){if(ready&&!busy){pageSize=Page;RefreshTypes();}}
    void NavClick(object sender,RoutedEventArgs e){if(sender is Button b&&int.TryParse((string)b.Tag,out int m)){
        ++generation;bool resume=inScene && mode==m;fromObject=false;mode=m;SwitchPage(false);
        if(!resume){pageSize=Page;busy=true;Query.Clear();busy=false;RefreshTypes();}
        else Say(source?.Note??"打开本机类型文件，查看它的声明。");}}
    void MoreClick(object sender,RoutedEventArgs e){pageSize+=Page;RefreshTypes(current?.Full);}
    void FirstClick(object sender,RoutedEventArgs e){if(Results.Items.Count>0)Results.SelectedIndex=0;}
    void RefreshTypes(string? keep=null){
        if(!ready)return;keep??=current?.Full;
        QueryHint.Visibility=V(Query.Text.Length==0);
        string[] labels=["类型与成员","收藏夹","最近访问"];Crumb.Text=labels[mode];Scope.Text=mode==0?"类型索引":labels[mode];
        Button[] nav=[navAll,navFav,navRecent];for(int i=0;i<nav.Length;i++){nav[i].Background=i==mode?ActiveRail:Brushes.Transparent;}
        IEnumerable<TRow> hits=source==null?[]:Sources.Search(source,Query.Text);
        if(mode==1)hits=hits.Where(t=>history.Stars.Contains(KeyOf(t)));
        if(mode==2)hits=hits.Where(t=>history.Recent.Contains(KeyOf(t))).OrderBy(t=>history.Recent.IndexOf(KeyOf(t)));
        var a=hits.ToList();var page=a.Take(pageSize).ToList();
        busy=true;Results.ItemsSource=page;Results.SelectedItem=page.FirstOrDefault(t=>t.Full==keep);busy=false;
        Count.Text=source==null?"":a.Count>pageSize?$"{pageSize} / {a.Count:N0}":a.Count.ToString("N0");
        More.Visibility=V(a.Count>pageSize);EmptyRail.Visibility=V(page.Count==0);
        EmptyRail.Text=source==null?"打开来源后，类型会出现在这里。":mode==1?"当前来源没有匹配的收藏。":mode==2?"当前来源没有匹配的访问记录。":"没有匹配类型。";
        ShowType(Results.SelectedItem as TRow,false);
    }
    void TypeSelected(object sender,SelectionChangedEventArgs e){if(ready&&!busy)ShowType(Results.SelectedItem as TRow,true);}
    void ShowType(TRow? t,bool visit){
        current=t;kind="全部";all=[];busy=true;Filter.Clear();busy=false;
        CopyQueryCommand.IsEnabled=t!=null;CopySig.Content=source is ExcerptSource?"复制描述":"复制签名";
        string? scene=(source as ExcerptSource)?.SceneName;
        bool inspect=t!=null||scene!=null;
        Welcome.Visibility=V(!inspect);Inspector.Visibility=V(inspect);StartActions.Visibility=V(source==null);
        FirstMatch.Visibility=V(!inspect&&source!=null&&Results.Items.Count>0);
        if(!inspect){WelcomeTitle.Text=source==null?"查看客户端结构":Results.Items.Count>0?"查类型，也能查它出现在哪里":"没有匹配的类型";
            WelcomeText.Text=source==null?"打开自己的客户端程序集，按名称找到类型，再查看字段、属性和方法。":
                source.Label+"  ·  "+(Results.Items.Count>0?"从左侧选类型，看字段和方法。想知道地图里有哪些对象，点左边的「场景对象」。":"换一个搜索词，或切换到「类型浏览」。");
            Members.ItemsSource=null;return;}
        SourceBadge.Text=source!.Label;SourceNote.Text=source.Note;SourceNote.ToolTip=source.Note;
        Heading.Text=t?.Name??scene;Heading.ToolTip=t?.Full??scene;PathLabel.Text=t==null?"活动场景":t.Full;
        PathLabel.ToolTip=PathLabel.Text;MemberCard.Visibility=V(t!=null);FindObjects.Visibility=Star.Visibility=CopyType.Visibility=V(t!=null);CompareButton.Visibility=V(t!=null && source is not RetailEvidence);
        if(t==null){Detail.Text="此次摘录只记录场景名称。对象和实时字段值没有采集。";Members.ItemsSource=null;return;}
        try{all=source.Read(t);
            Detail.Text=source switch{ExcerptSource es=>es.Detail(t),RetailEvidence re=>re.Detail,
                _ when all.All(m=>m.Name is ".ctor" or ".cctor")=>"本文件只给出名称或构造函数。可用零售记录或实机摘录核对。",
                _=>"本类型声明的成员。属性只显示签名，不读取值。"};
            Star.Content=history.Stars.Contains(KeyOf(t))?"★ 已收藏":"☆ 收藏";
            if(visit){var k=KeyOf(t);history.Recent.Remove(k);history.Recent.Insert(0,k);if(history.Recent.Count>40)history.Recent.RemoveAt(40);if(!history.Save())Say("最近访问只保留在本窗口。");}
        }catch(Exception ex){Detail.Text="这个类型的成员无法读取："+ex.Message;}
        RenderMembers();
    }
    void FilterChanged(object sender,TextChangedEventArgs e){if(ready&&!busy)RenderMembers();}
    void TabClick(object sender,RoutedEventArgs e){kind=(string)((Button)sender).Tag;RenderMembers();}
    void RenderMembers(){
        FilterHint.Visibility=V(Filter.Text.Length==0);
        foreach(var b in new[]{tabAll,tabField,tabProp,tabMeth}){
            string k=(string)b.Tag;b.Content=k+" "+(k=="全部"?all.Count:all.Count(x=>x.Kind==k));
            b.Background=k==kind?TabOn:Brushes.White;b.Foreground=k==kind?TabText:(Brush)FindResource("Muted");
            b.FontWeight=k==kind?FontWeights.SemiBold:FontWeights.Normal;
        }
        var list=all.Where(m=>(kind=="全部"||m.Kind==kind)&&(m.Signature.Contains(Filter.Text,StringComparison.OrdinalIgnoreCase)||m.Kind.Contains(Filter.Text))).ToList();
        Members.ItemsSource=list;Counter.Text=$"显示 {list.Count:N0} / {all.Count:N0} 项";
        EmptyMembers.Text=all.Count==0?"此来源没有提供该类型的成员。":"没有匹配成员，试试「全部」或清空筛选。";EmptyMembers.Visibility=V(list.Count==0);
        SetCopyState();
    }
    void SetCopyState(){if(CopySig!=null){CopySig.IsEnabled=Members.SelectedItem is Member;CopyPath.IsEnabled=Members.SelectedItem is Member m && m.Path.Length>0;}}
    void MemberSelected(object sender,SelectionChangedEventArgs e)=>SetCopyState();
    void MemberDouble(object sender,MouseButtonEventArgs e)=>Copy((Members.SelectedItem as Member)?.Signature);
    void CopySigClick(object s,RoutedEventArgs e)=>Copy((Members.SelectedItem as Member)?.Signature);
    void CopyMemberClick(object s,RoutedEventArgs e)=>Copy((Members.SelectedItem as Member)?.Path);
    void CopyTypeClick(object s,RoutedEventArgs e)=>Copy(current?.Full);
    void QueryCommandClick(object s,RoutedEventArgs e){if(current!=null)Copy("!lens "+current.Full);}
    void Copy(string? value){if(string.IsNullOrEmpty(value))return;try{Clipboard.SetText(value);Say("已复制到剪贴板。");}catch{Say("剪贴板正被占用，请再试一次。");}}
    void StarClick(object sender,RoutedEventArgs e){
        if(current==null)return;var k=KeyOf(current);if(!history.Stars.Remove(k)){if(history.Stars.Count>=128){Say("已收藏 128 项，请先取消一项。");return;}history.Stars.Add(k);}
        var ok=history.Save();RefreshTypes();Say(ok?"已更新收藏。":"收藏已更新，但本地目录不可写。");
    }
    void ClearClick(object sender,RoutedEventArgs e){
        if(MessageBox.Show(this,"清除所有来源的收藏和最近访问？","清除导航记录",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        history.Stars.Clear();history.Recent.Clear();var ok=history.Save();RefreshTypes();Say(ok?"已清除本地导航记录。":"未能覆盖磁盘上的记录。");
    }
    void MenuClick(object sender,RoutedEventArgs e){Options.ContextMenu.PlacementTarget=Options;Options.ContextMenu.IsOpen=true;}
    void HelpClick(object sender,RoutedEventArgs e)=>MessageBox.Show(this,
        "左侧「类型与成员」看文件声明，「场景对象」看实机快照。\n从对象选组件可查定义；从类型可反查所选批次的对象。\nCtrl+O 打开文件；Ctrl+K 查找当前页；Ctrl+D 收藏类型。\n成员列表支持按种类或签名筛选，双击可复制签名。\n实机：在已隔离且配置好的 OFCM 客户端输入 !lens 类型名 或 !lens --scene，然后在更多操作中读取摘录。","使用 RF4 Lens",MessageBoxButton.OK,MessageBoxImage.Information);
}

internal static class Program
{
    [STAThread] static void Main(string[] args){
        var game=Environment.GetEnvironmentVariable("RF4_LENS_CLIENT_EXE");
        var token=Environment.GetEnvironmentVariable(ViewerLink.OwnerVariable);
        using var owner=token==null?null:ViewerLink.OpenOwner(token);
        if(token!=null && owner==null)return; // The triggering game already exited.
        // Relaunching the local session should bring back its workbench, not
        // create another importer. The game alone owns F8.
        string? scope=null;
        if(args.Length==0 && game!=null && Path.IsPathFullyQualified(game)){
            scope=ViewerLink.Scope(game,Inventory.Settings.Home);
        }
        bool first=true;
        using var signal=scope==null?null:new EventWaitHandle(false,EventResetMode.AutoReset,scope,out first);
        if(!first){signal!.Set();return;}
        var app=new Application();var window=new Workspace();
        if(owner!=null){
            owner.Exited+=(_,_)=>app.Dispatcher.BeginInvoke(new Action(app.Shutdown));
            owner.EnableRaisingEvents=true;
            if(owner.HasExited)return;
        }
        var listener=signal==null?null:ThreadPool.RegisterWaitForSingleObject(signal,(_,_)=>window.Dispatcher.BeginInvoke(new Action(()=>{
            if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;window.Activate();
        })),null,Timeout.Infinite,false);
        window.Loaded+=async(_,_)=>{
            string? input=args.Length==1?args[0]:null;
            if(game!=null && Path.IsPathFullyQualified(game) && File.Exists(game)){
                new GameCompanionWindow(window,game,owner).Attach();
                var dir=Path.Combine(Path.GetDirectoryName(game)!,"BepInEx","interop");
                if(Directory.Exists(dir)){
                    window.SetFolder(dir);var defaultFile=Path.Combine(dir,"Assembly-CSharp.dll");
                    if(input==null&&File.Exists(defaultFile))input=defaultFile;
                }
            }
            if(input!=null)await window.OpenAsync(input);
        };
        window.Closing+=(_,_)=>listener?.Unregister(null);app.Run(window);
    }
}
