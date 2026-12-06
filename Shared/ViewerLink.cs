using System.Security.Cryptography;
using System.Text;
using System.Diagnostics;
using System.Globalization;

namespace RF4Lens;

internal static class ViewerLink
{
    internal const string OwnerVariable="RF4_LENS_GAME_INSTANCE";
    internal static string Instance(Process game)=>FormattableString.Invariant($"{game.Id}:{game.StartTime.ToFileTimeUtc()}");
    internal static Process? OpenOwner(string token){
        var parts=token.Split(':');
        if(parts.Length!=2 || !int.TryParse(parts[0],NumberStyles.None,CultureInfo.InvariantCulture,out int id) || id<=0)return null;
        Process? p=null;
        try{
            p=Process.GetProcessById(id);
            _=p.SafeHandle; // Pin this Windows process object before checking its creation time.
            if(!p.HasExited && token==Instance(p))return p;
        }catch(Exception e)when(e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){}
        p?.Dispose();return null;
    }
    internal static string Scope(string game,string home){
        var key=Path.GetFullPath(game).ToUpperInvariant()+"|"+Path.GetFullPath(home).ToUpperInvariant();
        return "Local\\RF4Lens."+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }
}
