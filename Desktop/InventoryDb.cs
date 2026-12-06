using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using RF4Lens.Inventory;
namespace RF4Lens;

internal sealed class Db : IDisposable
{
    const string Lib="winsqlite3";
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_open([MarshalAs(UnmanagedType.LPUTF8Str)]string file,out IntPtr db);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_close(IntPtr db);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern IntPtr sqlite3_errmsg(IntPtr db);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_prepare_v2(IntPtr db,[MarshalAs(UnmanagedType.LPUTF8Str)]string sql,int size,out IntPtr stmt,IntPtr tail);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_step(IntPtr s);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_finalize(IntPtr s);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_reset(IntPtr s);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_bind_int64(IntPtr s,int i,long n);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_bind_text(IntPtr s,int i,byte[] text,int n,IntPtr lifetime);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_column_count(IntPtr s);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern IntPtr sqlite3_column_text(IntPtr s,int i);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_busy_timeout(IntPtr db,int ms);
    IntPtr handle;
    internal Db(string path,int waitMs){var rc=sqlite3_open(path,out handle);if(rc!=0){var e=Error();Dispose();throw e;}sqlite3_busy_timeout(handle,waitMs);}
    Exception Error()=>new IOException(Marshal.PtrToStringUTF8(sqlite3_errmsg(handle)));
    internal sealed class Cmd:IDisposable{
        readonly Db db;IntPtr s;
        internal Cmd(Db db,string sql){this.db=db;if(sqlite3_prepare_v2(db.handle,sql,-1,out s,IntPtr.Zero)!=0)throw db.Error();}
        internal List<string[]> Run(params object[] args){
            sqlite3_reset(s);
            for(int i=0;i<args.Length;i++){int rc;
                if(args[i] is string str){var b=System.Text.Encoding.UTF8.GetBytes(str+"\0");rc=sqlite3_bind_text(s,i+1,b,b.Length-1,new IntPtr(-1));}
                else rc=sqlite3_bind_int64(s,i+1,Convert.ToInt64(args[i],CultureInfo.InvariantCulture));
                if(rc!=0)throw db.Error();}
            var list=new List<string[]>();int code;
            while((code=sqlite3_step(s))==100){
                var row=new string[sqlite3_column_count(s)];for(int i=0;i<row.Length;i++)row[i]=Marshal.PtrToStringUTF8(sqlite3_column_text(s,i))??"";list.Add(row);}
            if(code!=101)throw db.Error();return list;
        }
        public void Dispose(){if(s!=IntPtr.Zero){sqlite3_finalize(s);s=IntPtr.Zero;}}
    }
    internal Cmd Prepare(string sql)=>new(this,sql);
    internal List<string[]> Run(string sql,params object[] a){using var cmd=Prepare(sql);return cmd.Run(a);}
    public void Dispose(){if(handle!=IntPtr.Zero){sqlite3_close(handle);handle=IntPtr.Zero;}}
}
internal sealed record BatchView(string Id,string Label);
internal sealed record ObjectView(string Key,string SceneName,string Path,string Name,string Self,string Active,string[] ComponentNames){
    public string Components=>string.Join(" · ",ComponentNames);
}
internal sealed class InventoryDb:IDisposable
{
    static readonly JsonSerializerOptions ComponentJson=new(){Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    readonly Db db;
    internal InventoryDb(string home){
        Directory.CreateDirectory(home);var interval=Settings.Defaults().RefreshSeconds;
        try{interval=Settings.Load(home).RefreshSeconds;}catch(Exception e) when(e is JsonException or InvalidDataException or InvalidOperationException){/* history remains readable */}
        db=new(Path.Combine(home,"inventory.sqlite3"),(int)Math.Min(int.MaxValue,interval*1000L));
        try{
            db.Run("PRAGMA foreign_keys=ON");db.Run("PRAGMA journal_mode=WAL");
            db.Run("CREATE TABLE IF NOT EXISTS batch(id TEXT PRIMARY KEY,session TEXT NOT NULL,utc INTEGER NOT NULL,reason TEXT NOT NULL,state TEXT NOT NULL,observed INTEGER NOT NULL)");
            db.Run("CREATE INDEX IF NOT EXISTS batch_time ON batch(utc DESC,id)");
            db.Run("CREATE TABLE IF NOT EXISTS observation(batch_id TEXT REFERENCES batch(id) ON DELETE CASCADE,obj TEXT,utc INTEGER NOT NULL,scene TEXT,path TEXT,name TEXT,self INTEGER,active INTEGER,types TEXT,PRIMARY KEY(batch_id,obj))");
            db.Run("BEGIN IMMEDIATE");try{if(!db.Run("PRAGMA table_info(observation)").Any(r=>r[1]=="scene_key"))db.Run("ALTER TABLE observation ADD COLUMN scene_key TEXT DEFAULT ''");db.Run("COMMIT");}catch{db.Run("ROLLBACK");throw;}
            db.Run("CREATE INDEX IF NOT EXISTS obj_history ON observation(obj,utc DESC,batch_id DESC)");
        }catch{Dispose();throw;}
    }
    internal void Import(Shot shot){
        db.Run("BEGIN IMMEDIATE");try{var h=shot.Head;
            db.Run("INSERT OR IGNORE INTO batch VALUES(?,?,?,?,?,?)",h.Batch,h.Session,h.UtcMs,h.Reason,h.State,h.Count);
            if(db.Run("SELECT changes()")[0][0]=="1"){
                using var cmd=db.Prepare("INSERT INTO observation(batch_id,obj,utc,scene,path,name,self,active,types,scene_key) VALUES(?,?,?,?,?,?,?,?,?,?)");
                foreach(var o in shot.Items)cmd.Run(h.Batch,h.Session+":"+o.Key,h.UtcMs,o.Scene,o.Path,o.Name,o.Self,o.Active,JsonSerializer.Serialize(o.Components,ComponentJson),o.SceneKey??"");
            }
            db.Run("COMMIT");
        }catch{db.Run("ROLLBACK");throw;}
    }
    internal void Prune(Settings cfg,long now,bool ranks=true){
        db.Run("DELETE FROM batch WHERE utc < ?",now-cfg.KeepHours*3600000L);
        if(ranks)db.Run("DELETE FROM observation WHERE rowid IN (SELECT rid FROM (SELECT rowid AS rid,row_number() OVER(PARTITION BY obj ORDER BY utc DESC,batch_id DESC) AS n FROM observation) WHERE n>?)",cfg.PerObject);
    }
    static string Time(string s)=>DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(s)).LocalDateTime.ToString("MM-dd HH:mm:ss");
    static string State(string s)=>s switch{"complete"=>"完整","partial"=>"部分",_=>"失败"};
    internal List<BatchView> Batches(int limit)=>db.Run("SELECT id,utc,state,reason,observed,(SELECT count(*) FROM observation WHERE batch_id=b.id) FROM batch b ORDER BY utc DESC,id DESC LIMIT ?",limit)
        .Select(r=>new BatchView(r[0],$"{Time(r[1])}  ·  {State(r[2])}  ·  {r[3] switch{"session"=>"进入会话","scene"=>"加载场景",_=>"定时"}}  ·  采到 {r[4]} / 保留 {r[5]}")).ToList();
    internal List<ObjectView> Objects(string batch,string q,int limit,long offset,bool exact=false){
        const string select="SELECT obj,scene,path,name,self,active,types FROM observation WHERE batch_id=? AND ";
        const string page=" ORDER BY scene,path,obj LIMIT ? OFFSET ?";
        var rows=exact?db.Run(select+"instr(types,?)"+page,batch,JsonSerializer.Serialize(q,ComponentJson),limit,offset):
            db.Run(select+"(instr(lower(name),lower(?)) OR instr(lower(path),lower(?)) OR instr(lower(scene),lower(?)) OR instr(lower(types),lower(?)))"+page,batch,q,q,q,q,limit,offset);
        return rows.Select(r=>new ObjectView(r[0],r[1],r[2],r[3],r[4]=="1"?"开":"关",r[5]=="1"?"是":"否",JsonSerializer.Deserialize<string[]>(r[6])!)).ToList();
    }
    internal List<string> History(string obj,int limit)=>db.Run("SELECT utc,path,self,active FROM observation WHERE obj=? ORDER BY utc DESC,batch_id DESC LIMIT ?",obj,limit)
        .Select(r=>$"{Time(r[0])}　自身{(r[2]=="1"?"开":"关")} / 层级{(r[3]=="1"?"开":"关")}　{r[1]}").ToList();
    internal static string Sync(string home,Settings cfg,long now,bool forceRanks){
        using var store=new InventoryDb(home);var inbox=Directory.CreateDirectory(Journal.Inbox(home));int imported=0;
        foreach(var f in inbox.EnumerateFiles("*.ndjson").OrderBy(f=>f.Name)){
            Shot shot;
            try{shot=Journal.Read(f.FullName,cfg.SpoolMiB*1048576L);
                if(shot.Head.UtcMs>now && shot.Head.UtcMs>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())throw new InvalidDataException("批次时间在未来。");
            }catch(FileNotFoundException){continue;}
            catch(Exception e) when(e is JsonException or InvalidDataException or System.Text.DecoderFallbackException or InvalidOperationException){
                if(f.Exists)File.Move(f.FullName,Path.ChangeExtension(f.FullName,".invalid"),true);continue;
            }
            if(shot.Head.UtcMs>=now-cfg.KeepHours*3600000L){store.Import(shot);imported++;}
            File.Delete(f.FullName);
        }
        store.Prune(cfg,now,imported>0 || forceRanks);Journal.Trim(home,cfg,now);
        int bad=inbox.EnumerateFiles("*.invalid").Count();
        return bad==0?"已同步本机日志":$"已同步；{bad} 个无效日志已隔离";
    }
    public void Dispose()=>db.Dispose();
}
