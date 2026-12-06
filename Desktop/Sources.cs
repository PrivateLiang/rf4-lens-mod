using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace RF4Lens;
internal record TRow(string Full, string Ns, string Name, int Token);
internal record Member(string Kind, string Name, string Signature, string Path);
internal interface IShapeSource : IDisposable
{
    string Id {get;} string Label {get;} string Note {get;}
    IReadOnlyList<TRow> Types {get;}
    IReadOnlyList<Member> Read(TRow t);
}
internal static class Sources
{
    public static IShapeSource Open(string path)
    {
        var f=new FileInfo(path);
        if(!f.Exists) throw new InvalidDataException("文件不存在。");
        if(path.EndsWith(".lens.json", StringComparison.OrdinalIgnoreCase))
        {
            if(f.Length>1024*1024) throw new InvalidDataException("摘录超过 1 MiB。");
            return new ExcerptSource(JsonSerializer.Deserialize<Excerpt>(File.ReadAllBytes(path)) ?? throw new InvalidDataException("空摘录。"));
        }
        if(!path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("请选择托管 DLL 或 .lens.json 摘录。");
        if(f.Length>128L*1024*1024) throw new InvalidDataException("程序集超过本版 128 MiB 上限。");
        return new AssemblySource(File.ReadAllBytes(path), f.Name);
    }

    public static IEnumerable<TRow> Search(IShapeSource source,string query)
    {
        string q=query.Trim();
        return source.Types.Where(t=>t.Full.Contains(q,StringComparison.OrdinalIgnoreCase))
          .OrderBy(t=>t.Full.Equals(q,StringComparison.OrdinalIgnoreCase)||t.Name.Equals(q,StringComparison.OrdinalIgnoreCase)?0:
             t.Name.StartsWith(q,StringComparison.OrdinalIgnoreCase)?1:2)
          .ThenBy(t=>t.Full,StringComparer.OrdinalIgnoreCase);
    }
}

internal sealed class ExcerptSource : IShapeSource
{
    readonly Excerpt s;
    public ExcerptSource(Excerpt s)
    {
        if(s.Schema!=1 || s.Source is not ("ofcm-type" or "ofcm-scene") || s.Matches==null || s.Members==null
         || s.Matches.Length>Excerpt.MaxMatches || s.Members.Length>Excerpt.MaxMembers || s.Matches.Any(string.IsNullOrWhiteSpace)
         || s.Members.Any(m=>m==null || string.IsNullOrWhiteSpace(m.Name) || m.Kind is not ("Field" or "Property" or "Method") || m.Arity<0)
         || s.Captured==default || string.IsNullOrEmpty(s.Query) || (s.Source=="ofcm-scene" && string.IsNullOrWhiteSpace(s.Scene)))
            throw new InvalidDataException("不是支持的 Lens v1 摘录。");
        this.s=s;
        Types=s.Source=="ofcm-scene" ? Array.Empty<TRow>() :
           (s.Type==null?s.Matches:s.Matches.Prepend(s.Type)).Distinct(StringComparer.Ordinal).Select(x=>{
                var split=x.LastIndexOf('.');return new TRow(x,split<0?"":x[..split],x[(split+1)..],0);
           }).ToArray();
    }
    public string Id=>"excerpt:"+s.Source+":"+s.Assembly+":"+s.Captured.UtcDateTime.Ticks;
    public string Label=>s.Source=="ofcm-scene"?"实机场景摘录":"实机类型摘录";
    public string? SceneName=>s.Source=="ofcm-scene"?s.Scene:null;
    public string Note=>s.Captured.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")+" · "+(s.Source=="ofcm-scene"?
        "当时的活动场景："+s.Scene:"查询："+s.Query+" · "+(s.MoreMatches?"还有匹配项，请缩小查询。":"按采集时刻查看。"));
    public IReadOnlyList<TRow> Types {get;}
    public string Detail(TRow t)=>t.Full!=s.Type?"本摘录只记录了这个名称。在离线客户端输入 !lens "+t.Full+" 获取成员。":
        "宿主可见成员（可能含继承项）；未提供声明者与参数类型。"+(s.MoreMembers?" 仅显示前 240 项。":"");
    public IReadOnlyList<Member> Read(TRow t)=>t.Full!=s.Type?Array.Empty<Member>():s.Members.Select(m=>{
        var sig=(m.Static?"static ":"")+m.ValueType+" "+m.Name+(m.Kind=="Method"?"（"+m.Arity+" 个参数）":"");
        // The host does not identify inherited declaring types or distinguish equal-arity overloads.
        return new Member(m.Kind switch{"Field"=>"字段","Property"=>"属性",_=>"方法"},m.Name,sig,"");
    }).ToArray();
    public void Dispose(){}
}

internal sealed class AssemblySource : IShapeSource
{
    readonly PEReader pe; readonly MetadataReader md; readonly Sig sig; readonly string assembly;
    public string Id {get;} public string Label {get;} public string Note {get;}
    public IReadOnlyList<TRow> Types {get;}
    public AssemblySource(byte[] bytes,string label)
    {
        pe=new PEReader(ImmutableArray.Create(bytes));
        try {
            if(!pe.HasMetadata) throw new InvalidDataException("这是原生 DLL。请选择 interop 或 Managed 目录下的托管程序集。");
            md=pe.GetMetadataReader();
            if(!md.IsAssembly) throw new InvalidDataException("所选文件不是托管程序集。");
            var a=md.GetAssemblyDefinition();assembly=md.GetString(a.Name);sig=new Sig(md);
            var id=md.GetGuid(md.GetModuleDefinition().Mvid);Id="assembly:"+assembly+":"+id;
            Label=assembly+" · 程序集";Note=label+" · 模块 "+id.ToString("N")[..8]+" · 文件中的声明，不代表实例正在运行";
            var rows=new List<TRow>();
            foreach(var h in md.TypeDefinitions){
                var t=md.GetTypeDefinition(h);var name=md.GetString(t.Name);if(name=="<Module>")continue;
                var full=sig.Def(h);var outer=full.Split('+')[0];var p=outer.LastIndexOf('.');
                rows.Add(new(full,p<0?"":outer[..p],name,MetadataTokens.GetToken(h)));
            }
            Types=rows;
        } catch {pe.Dispose();throw;}
    }
    public IReadOnlyList<Member> Read(TRow row)
    {
        var t=md.GetTypeDefinition((TypeDefinitionHandle)MetadataTokens.EntityHandle(row.Token));
        var list=new List<Member>();var gc=new G(Names(t.GetGenericParameters()),Array.Empty<string>());
        string[] Names(GenericParameterHandleCollection hs)=>hs.Select(h=>md.GetString(md.GetGenericParameter(h).Name)).ToArray();
        string Prefix(bool b)=>b?"static ":"";
        string path=assembly+"!"+row.Full+"::";
        foreach(var fh in t.GetFields()){
            var f=md.GetFieldDefinition(fh);string n=md.GetString(f.Name);
            list.Add(new("字段",n,Prefix(f.Attributes.HasFlag(FieldAttributes.Static))+f.DecodeSignature(sig,gc)+" "+n,path+n));}
        foreach(var ph in t.GetProperties()){
            var p=md.GetPropertyDefinition(ph);var s=p.DecodeSignature(sig,gc);var acc=p.GetAccessors();string n=md.GetString(p.Name);
            var ix=s.ParameterTypes.Length>0?"["+string.Join(", ",s.ParameterTypes)+"]":"";
            var accessor=acc.Getter.IsNil?acc.Setter:acc.Getter;
            var stat=!accessor.IsNil && md.GetMethodDefinition(accessor).Attributes.HasFlag(MethodAttributes.Static);
            list.Add(new("属性",n,Prefix(stat)+s.ReturnType+" "+n+ix+" { "+(!acc.Getter.IsNil?"get; ":"")+(!acc.Setter.IsNil?"set; ":"")+"}",path+n+ix));}
        foreach(var mh in t.GetMethods()){
            var m=md.GetMethodDefinition(mh);var name=md.GetString(m.Name);
            if(m.Attributes.HasFlag(MethodAttributes.SpecialName) && (name.StartsWith("get_")||name.StartsWith("set_")||name.StartsWith("add_")||name.StartsWith("remove_"))) continue;
            var ctx=gc with { Method=Names(m.GetGenericParameters()) };var s=m.DecodeSignature(sig,ctx);
            var n=name+(ctx.Method.Length==0?"":"<"+string.Join(", ",ctx.Method)+">");
            var ps=m.GetParameters().Select(h=>md.GetParameter(h)).Where(p=>p.SequenceNumber>0).ToDictionary(p=>(int)p.SequenceNumber);
            var pars=s.ParameterTypes.Select((pt,i)=>ps.TryGetValue(i+1,out var p)?pt+" "+md.GetString(p.Name):pt);
            list.Add(new("方法",name,Prefix(m.Attributes.HasFlag(MethodAttributes.Static))+s.ReturnType+" "+n+"("+string.Join(", ",pars)+")",path+n+"("+string.Join(", ",s.ParameterTypes)+")"));}
        return list.OrderBy(m=>m.Kind,StringComparer.Ordinal).ThenBy(m=>m.Name,StringComparer.Ordinal).ToArray();
    }
    public void Dispose()=>pe.Dispose();
}
internal record G(string[] Type,string[] Method);
internal sealed class Sig(MetadataReader m):ISignatureTypeProvider<string,G>
{
    public string Def(TypeDefinitionHandle h,int depth=0){
        if(depth>64)throw new BadImageFormatException();var d=m.GetTypeDefinition(h);var owner=d.GetDeclaringType();
        return owner.IsNil?Join(m.GetString(d.Namespace),m.GetString(d.Name)):Def(owner,depth+1)+"+"+m.GetString(d.Name);}
    string Ref(TypeReferenceHandle h,int depth=0){if(depth>64)throw new BadImageFormatException();var t=m.GetTypeReference(h);
        return t.ResolutionScope.Kind==HandleKind.TypeReference?Ref((TypeReferenceHandle)t.ResolutionScope,depth+1)+"+"+m.GetString(t.Name):Join(m.GetString(t.Namespace),m.GetString(t.Name));}
    static string Join(string ns,string n)=>ns.Length==0?n:ns+"."+n;
    public string GetTypeFromDefinition(MetadataReader r,TypeDefinitionHandle h,byte k)=>Def(h);
    public string GetTypeFromReference(MetadataReader r,TypeReferenceHandle h,byte k)=>Ref(h);
    public string GetTypeFromSpecification(MetadataReader r,G g,TypeSpecificationHandle h,byte k)=>r.GetTypeSpecification(h).DecodeSignature(this,g);
    public string GetPrimitiveType(PrimitiveTypeCode p)=>p.ToString();
    public string GetSZArrayType(string e)=>e+"[]";
    public string GetArrayType(string e,ArrayShape s)=>e+"["+(s.Rank==1?"*":new string(',',s.Rank-1))+"]";
    public string GetPointerType(string e)=>e+"*";
    public string GetByReferenceType(string e)=>e+"&";
    public string GetPinnedType(string e)=>e+" pinned";
    public string GetModifiedType(string mod,string t,bool req)=>t+(req?" modreq(":" modopt(")+mod+")";
    public string GetGenericInstantiation(string t,ImmutableArray<string> args)=>t+"<"+string.Join(", ",args)+">";
    public string GetGenericTypeParameter(G g,int ix)=>ix<g.Type.Length?g.Type[ix]:"!"+ix;
    public string GetGenericMethodParameter(G g,int ix)=>ix<g.Method.Length?g.Method[ix]:"!!"+ix;
    public string GetFunctionPointerType(MethodSignature<string> s)=> "fnptr["+s.Header.CallingConvention+"]("+string.Join(", ",s.ParameterTypes)+")->"+s.ReturnType;
}
