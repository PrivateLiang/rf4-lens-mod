using System.Text.Json;
namespace RF4Lens;

// Optional comparison provider for the user's own export. Resolves one definition,
// never looks at method bodies, addresses, offsets, literal tables or the binary.
internal sealed class RetailEvidence : IShapeSource
{
    readonly List<Member> members=new();
    public IReadOnlyList<TRow> Types {get;}
    public string Label=>"零售取证 · 单类型";
    public string Note {get;}
    public string Id {get;}
    public string Detail {get;}
    record Def(int Index,int Native,int Decl,string Ns,string Name,string Assembly,int Token);
    static string S(JsonElement x,string k)=>x.GetProperty(k).GetString()??"";
    static int N(JsonElement x,string k)=>x.GetProperty(k).GetInt32();
    static IEnumerable<JsonDocument> Lines(string path){
        var file=new FileInfo(path);
        if(!file.Exists || file.Length>192L*1024*1024)throw new InvalidDataException("缺少所需的本地表，或文件超过读取上限："+file.Name);
        foreach(var line in File.ReadLines(path)){if(string.IsNullOrWhiteSpace(line))continue;
            if(line.Length>256*1024)throw new InvalidDataException("单条记录过大。");
            yield return JsonDocument.Parse(line);}
    }
    public RetailEvidence(string file,string exact)
    {
        var dir=Path.GetDirectoryName(Path.GetFullPath(file))!;
        if(!Path.GetFileName(file).Equals("types.jsonl",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("请选择本地导出目录中的 types.jsonl。");
        string Nearby(string n)=>Path.Combine(dir,n);
        var summaryFile=new FileInfo(Nearby("summary.json"));
        if(!summaryFile.Exists||summaryFile.Length>65536)throw new InvalidDataException("缺少同批导出的 summary.json。");
        using var summary=JsonDocument.Parse(File.ReadAllBytes(summaryFile.FullName));
        var sum=summary.RootElement;string hash=S(sum,"retail_sha256");
        if(hash.Length!=64||!hash.All(char.IsAsciiHexDigit)||S(sum,"status")!="verified_retail_registration_join")
            throw new InvalidDataException("导出清单缺少零售来源标记。");
        Dictionary<int,Def> byNative=new();var candidates=new List<Def>();int typeCount=0;
        foreach(var d in Lines(file))using(d){var e=d.RootElement;typeCount++;
            var def=new Def(N(e,"index"),N(e,"native_type"),N(e,"declaring_type"),S(e,"namespace"),S(e,"name"),S(e,"assembly"),N(e,"token"));
            byNative.Add(def.Native,def);if(def.Assembly=="Assembly-CSharp.dll")candidates.Add(def);}
        if(typeCount!=N(sum,"types"))throw new InvalidDataException("类型行数与导出清单不一致。");
        string Full(Def t,int depth=0){if(depth>64)throw new InvalidDataException("嵌套类型引用异常。");
            return t.Decl<0?(t.Ns.Length>0?t.Ns+".":"")+t.Name:
                byNative.TryGetValue(t.Decl,out var parent)?Full(parent,depth+1)+"+"+t.Name:"<未知外层>+"+t.Name;}
        var hits=candidates.Where(t=>t.Name==exact || Full(t)==exact).ToList();
        if(hits.Count==0)throw new InvalidDataException("该批导出里没有这个 Assembly-CSharp 类型。");
        if(hits.Count>1)throw new InvalidDataException("短名对应多个类型，请输入完整路径。");
        var t=hits[0];var full=Full(t);string T(int i)=>byNative.TryGetValue(i,out var def)?Full(def):"未解析类型["+i+"]";
        string path=t.Assembly+"!"+full+"::";int fields=0,methods=0,frows=0,mrows=0;
        foreach(var d in Lines(Nearby("fields.jsonl")))using(d){var e=d.RootElement;frows++;if(N(e,"owner")!=t.Index)continue;
            string n=S(e,"name");members.Add(new("字段",n,T(N(e,"native_type"))+" "+n,path+n));fields++;}
        foreach(var d in Lines(Nearby("methods.jsonl")))using(d){var e=d.RootElement;mrows++;if(N(e,"owner")!=t.Index)continue;
            if(S(e,"assembly")!=t.Assembly||S(e,"type")!=t.Name)throw new InvalidDataException("方法所属类型与选中记录不一致。");
            string n=S(e,"name");var ps=e.GetProperty("parameters").EnumerateArray().Select(p=>(T(N(p,"native_type")),S(p,"name"))).ToArray();
            string args=string.Join(", ",ps.Select(p=>p.Item1+" "+p.Item2));var id=N(e,"token");
            members.Add(new("方法",n,((N(e,"flags")&16)!=0?"static ":"")+T(N(e,"native_return_type"))+" "+n+"("+args+")",path+n+"("+string.Join(", ",ps.Select(p=>p.Item1))+") #"+id.ToString("X8")));methods++;}
        if(frows!=N(sum,"fields")||mrows!=N(sum,"methods"))throw new InvalidDataException("成员行数与导出清单不一致。");
        Types=[new(full,t.Ns,t.Name,t.Token)];Id="retail:"+hash;Note="本地导出记录的构建指纹 "+hash[..12]+" · 仅核对 "+full;
        Detail=$"本批记录：{fields} 个字段、{methods} 个方法；没有独立属性表。数值类型索引不猜名。";
    }
    public IReadOnlyList<Member> Read(TRow t)=>members;
    public void Dispose(){}
}
