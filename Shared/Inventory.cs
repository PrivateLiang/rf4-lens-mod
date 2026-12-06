using System.Text;
using System.Text.Json;

namespace RF4Lens.Inventory;

internal sealed record Settings(int Schema,bool Enabled,int MinSeconds,int MaxSeconds,int KeepHours,int PerObject,
    int ObjectsPerCapture,int ObjectsPerFrame,int FrameBudgetMs,int RefreshSeconds,int SpoolMiB,int BatchMiB,int PageRows,int TimingWindowFrames=0)
{
    internal static readonly JsonSerializerOptions Json = new(){PropertyNamingPolicy=JsonNamingPolicy.CamelCase};
    internal static string Home => Path.Combine(Environment.GetEnvironmentVariable("RF4_LENS_DATA_ROOT") is {Length:>0} root && Path.IsPathFullyQualified(root)?root:Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RF4Lens");
    internal static Settings Defaults(){
        using var s=typeof(Settings).Assembly.GetManifestResourceStream("RF4Lens.settings.json")!;
        return Parse(new StreamReader(s).ReadToEnd());
    }
    internal static Settings Parse(string text){
        using var doc=JsonDocument.Parse(text);
        var cfg=JsonSerializer.Deserialize<Settings>(text,Json)??throw new InvalidDataException("配置为空。");
        foreach(var p in typeof(Settings).GetProperties())
            if(p.Name!=nameof(TimingWindowFrames) && !doc.RootElement.TryGetProperty(JsonNamingPolicy.CamelCase.ConvertName(p.Name),out _))throw new InvalidDataException("缺少配置："+p.Name);
        if(cfg.Schema!=1 || cfg.MinSeconds<1 || cfg.MaxSeconds<cfg.MinSeconds || cfg.KeepHours<1 || cfg.PerObject<1 ||
          cfg.ObjectsPerCapture<1 || cfg.ObjectsPerFrame<1 || cfg.FrameBudgetMs<1 || cfg.RefreshSeconds<1 ||
          cfg.BatchMiB<1 || cfg.SpoolMiB<cfg.BatchMiB || cfg.PageRows<1 || cfg.TimingWindowFrames<0)
            throw new InvalidDataException("数值须为正整数；上限不得小于下限；日志总额度须容得下一批。");
        return cfg;
    }
    internal static Settings Load(string dir){
        Directory.CreateDirectory(dir);var p=Path.Combine(dir,"settings.json");
        if(!File.Exists(p)){try{Defaults().Save(dir,false);}catch(IOException) when(File.Exists(p)){}}
        return Parse(File.ReadAllText(p));
    }
    internal void Save(string dir,bool replace=true){
        var text=JsonSerializer.Serialize(this,new JsonSerializerOptions(Json){WriteIndented=true});Parse(text);
        Directory.CreateDirectory(dir);var p=Path.Combine(dir,"settings.json");var tmp=p+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(tmp,text);File.Move(tmp,p,replace);}finally{File.Delete(tmp);}
    }
    internal long IntervalMs(Random r)=>r.NextInt64(MinSeconds*1000L,MaxSeconds*1000L+1);
}
internal sealed record Head(int Schema,string Batch,string Session,long UtcMs,string Reason,string State,int Count);
internal sealed record Item(string Scene,string Key,string Path,string Name,bool Self,bool Active,string[] Components,string SceneKey="");
internal sealed record Shot(Head Head,List<Item> Items);
internal static class Journal
{
    internal static string Inbox(string dir)=>Path.Combine(dir,"inventory-inbox");
    internal static string NewId()=>Guid.NewGuid().ToString("N");
    internal static void Trim(string dir,Settings s,long now,long reserve=0){
        var inbox=Directory.CreateDirectory(Inbox(dir));long total=reserve;
        foreach(var f in inbox.EnumerateFiles().Where(f=>f.Extension is ".ndjson" or ".invalid" or ".part").OrderByDescending(f=>f.LastWriteTimeUtc)){
            try{
                if(!f.Exists)continue;
                var age=now-new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                if(age>s.KeepHours*3600000L || (f.Extension!=".part" && total+f.Length>s.SpoolMiB*1048576L)){f.Delete();continue;}
                total+=f.Length;
            }catch(FileNotFoundException){}
        }
    }
    internal static void Write(string dir,Shot shot,Settings s,Func<Action,bool>? publish=null){
        var inbox=Directory.CreateDirectory(Inbox(dir)).FullName;
        var stem=Path.Combine(inbox,shot.Head.Batch);
        var tmp=stem+".part";
        try{
            using(var fs=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                // Put the header last in memory, first on disk. A size cap may crop only whole rows.
                var bytes=new List<byte[]>();long size=0;var h=shot.Head;
                int budget=JsonSerializer.SerializeToUtf8Bytes(h with{State="partial",Count=shot.Items.Count},Settings.Json).Length+2;
                foreach(var obj in shot.Items){
                    var row=JsonSerializer.SerializeToUtf8Bytes(obj,Settings.Json);
                    if(size+row.Length+1+budget>s.BatchMiB*1048576L){h=h with{State="partial"};break;}
                    bytes.Add(row);size+=row.Length+1;
                }
                void Line(byte[] b){fs.Write(b);fs.WriteByte(10);}
                Line(JsonSerializer.SerializeToUtf8Bytes(h with{Count=bytes.Count},Settings.Json));
                foreach(var b in bytes)Line(b);
            }
            // .part already counts towards the spool budget.
            Trim(dir,s,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            void Commit()=>File.Move(tmp,stem+".ndjson");
            if(publish==null)Commit();else publish(Commit);
        }finally{File.Delete(tmp);}
    }
    internal static Shot Read(string file,long maxBytes){
        using var fs=File.OpenRead(file);if(fs.Length>maxBytes)throw new InvalidDataException("日志超过当前额度。");
        using var sr=new StreamReader(fs,new UTF8Encoding(false,true));
        T Decode<T>(string? line){
            if(line==null)throw new InvalidDataException("缺少批头。");
            using var doc=JsonDocument.Parse(line);
            foreach(var p in typeof(T).GetProperties())
                if(p.Name!=nameof(Item.SceneKey) && !doc.RootElement.TryGetProperty(JsonNamingPolicy.CamelCase.ConvertName(p.Name),out _))throw new InvalidDataException("日志缺少字段。");
            return JsonSerializer.Deserialize<T>(line,Settings.Json)??throw new InvalidDataException("空记录。");
        }
        var h=Decode<Head>(sr.ReadLine());
        if(h.Schema!=1||!Guid.TryParseExact(h.Batch,"N",out _)||!Guid.TryParseExact(h.Session,"N",out _)||
            h.Reason is not ("session" or "scene" or "interval")||h.State is not ("complete" or "partial" or "failed")||h.Count<0 || h.UtcMs<0 ||
            h.UtcMs>253402300799999L || (h.State=="failed"&&h.Count!=0))throw new InvalidDataException("无法识别批头。");
        var items=new List<Item>();var keys=new HashSet<string>(StringComparer.Ordinal);
        while(sr.ReadLine() is {} line){
            var x=Decode<Item>(line);
            if(items.Count>=h.Count || string.IsNullOrEmpty(x.Key)||x.Scene==null||x.Name==null||string.IsNullOrEmpty(x.Path)||
              x.Components==null||x.Components.Any(c=>string.IsNullOrEmpty(c))||!keys.Add(x.Key))
                throw new InvalidDataException("对象记录或键无效。");
            items.Add(x);
        }
        if(items.Count!=h.Count)throw new InvalidDataException("日志行数与批头不符。");
        return new(h,items);
    }
}
