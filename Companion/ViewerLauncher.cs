using System.Diagnostics;
using System.Runtime.InteropServices;
using RF4Lens.Inventory;

namespace RF4Lens;

// This entry is called only on the focused offline player's F8 down edge.
// No shells, commands or executable names are accepted from mods, logs or UI.
internal sealed class ViewerLauncher(string gameRoot):IDisposable
{
    readonly string file=Path.GetFullPath(Path.Combine(gameRoot,"Tools","RF4Lens","RF4Lens.exe"));
    readonly string game=Path.GetFullPath(Path.Combine(gameRoot,"rf4_x64.exe"));
    Process? started;
    [DllImport("user32")]static extern bool AllowSetForegroundWindow(uint pid);
    internal string Open(){
        if(!OperatingSystem.IsWindows())return "desktop workbench requires Windows";
        var scope=ViewerLink.Scope(game,Settings.Home);
        if(EventWaitHandle.TryOpenExisting(scope,out var existing)){
            using(existing){
                if(started!=null && !started.HasExited)AllowSetForegroundWindow((uint)started.Id);
                else foreach(var p in Process.GetProcessesByName("RF4Lens"))using(p){
                    try{if(string.Equals(p.MainModule?.FileName,file,StringComparison.OrdinalIgnoreCase))AllowSetForegroundWindow((uint)p.Id);}
                    catch(Exception ex)when(ex is InvalidOperationException or System.ComponentModel.Win32Exception){}
                }
                existing.Set();
            }
            return "activated existing workbench";
        }
        if(started!=null && !started.HasExited)return "workbench is starting";
        if(!File.Exists(file))throw new FileNotFoundException("缺少 Tools/RF4Lens/RF4Lens.exe，请安装桌面工作台。");
        var psi=new ProcessStartInfo(file){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(file)!};
        psi.Environment["RF4_LENS_CLIENT_EXE"]=game;
        using(var owner=Process.GetCurrentProcess())psi.Environment[ViewerLink.OwnerVariable]=ViewerLink.Instance(owner);
        // Do not pass the game's embedded CoreCLR settings to the separate desktop process.
        foreach(var key in psi.Environment.Keys.Where(k=>k.StartsWith("DOTNET_ROOT",StringComparison.OrdinalIgnoreCase)||k.StartsWith("DOORSTOP_",StringComparison.OrdinalIgnoreCase)).ToArray())psi.Environment.Remove(key);
        started?.Dispose();started=Process.Start(psi)??throw new IOException("工作台启动失败。");
        AllowSetForegroundWindow((uint)started.Id);return "started desktop workbench";
    }
    public void Dispose()=>started?.Dispose();
}
