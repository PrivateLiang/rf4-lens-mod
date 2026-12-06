using System.Text.Json;
namespace RF4Lens;
internal sealed class History
{
    internal bool Transient {get;init;}
    public List<string> Stars {get;set;}=[];
    public List<string> Recent {get;set;}=[];
    static string FileName=>Path.Combine(Path.GetDirectoryName(Excerpt.LocalFile)!,"navigation.json");
    public static History Load()
    {
        try{
            if(!File.Exists(FileName)||new FileInfo(FileName).Length>512*1024)return new();
            var h=JsonSerializer.Deserialize<History>(File.ReadAllBytes(FileName));
            return h?.Stars!=null && h.Recent!=null?h:new();
        }catch{return new();}
    }
    public bool Save(){
        if(Transient)return true;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
            var tmp=FileName+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllBytes(tmp,JsonSerializer.SerializeToUtf8Bytes(this));File.Move(tmp,FileName,true);}
            finally{if(File.Exists(tmp))File.Delete(tmp);}return true;
        }catch{return false;}
    }
}
