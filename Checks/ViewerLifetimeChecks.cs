using System.Diagnostics;
using System.Runtime.InteropServices;
using RF4Lens;

namespace LensChecks;

internal static class ViewerLifetimeChecks
{
    [DllImport("user32")]static extern bool ShowWindowAsync(nint hwnd,int cmd);
    [DllImport("user32")]static extern bool IsIconic(nint hwnd);
    [DllImport("kernel32")]static extern bool GetExitCodeProcess(Microsoft.Win32.SafeHandles.SafeProcessHandle process,out uint code);

    internal static void Run(string root){
        var game=Path.Combine(root,"rf4_x64.exe");
        if(File.Exists(game))throw new InvalidOperationException("Run in a scratch folder without the game.");
        var exe=Path.Combine(root,"Tools","RF4Lens","RF4Lens.exe");
        var home=Path.Combine(root,"test-data");
        string checks=Path.ChangeExtension(typeof(ViewerLifetimeChecks).Assembly.Location,".exe");
        void Wait(Func<bool> ok,string step){var sw=Stopwatch.StartNew();while(!ok()){
            if(sw.Elapsed.TotalSeconds>12)throw new TimeoutException(step);Thread.Sleep(40);}}
        Process? Viewer(){
            foreach(var p in Process.GetProcessesByName("RF4Lens")){
                try{if(string.Equals(p.MainModule?.FileName,exe,StringComparison.OrdinalIgnoreCase) && p.MainWindowHandle!=0)return p;}
                catch(InvalidOperationException){}p.Dispose();
            }
            return null;
        }
        Process Start(bool manual,string? ownerToken=null){
            var psi=new ProcessStartInfo(manual?exe:checks){UseShellExecute=false,
                RedirectStandardInput=!manual,RedirectStandardOutput=!manual,CreateNoWindow=!manual};
            psi.Environment["RF4_LENS_DATA_ROOT"]=home;psi.Environment["RF4_LENS_CLIENT_EXE"]=game;
            psi.Environment.Remove(ViewerLink.OwnerVariable);if(ownerToken!=null)psi.Environment[ViewerLink.OwnerVariable]=ownerToken;
            if(!manual){psi.ArgumentList.Add("--fixture-game-owner");psi.ArgumentList.Add(root);}
            return Process.Start(psi)!;
        }
        void Announced(Process p,string expected){
            string? result=p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(12)).GetAwaiter().GetResult();
            if(result!=expected)throw new Exception("Unexpected launcher result: "+result);
        }
        void Finish(Process p){p.StandardInput.WriteLine();if(!p.WaitForExit(5000)||p.ExitCode!=0)throw new Exception("Fixture exit failed.");}
        try{
            foreach(bool minimized in new[]{false,true}){
                using var host=Start(false);
                try{
                    Announced(host,"started desktop workbench");Process? found=null;Wait(()=>(found=Viewer())!=null,"real WPF window");
                    using var viewer=found!;var handle=viewer.SafeHandle;var hwnd=viewer.MainWindowHandle;
                    if(minimized){ShowWindowAsync(hwnd,6);Wait(()=>IsIconic(hwnd),"minimize");host.Kill();host.WaitForExit();}
                    else Finish(host);
                    if(!viewer.WaitForExit(10000)||!GetExitCodeProcess(handle,out var code)||code!=0)throw new Exception("Workbench did not shut down normally.");
                    Console.WriteLine(minimized?"Minimized WPF viewer closed on abrupt owner exit.":"Visible WPF viewer closed on normal owner exit.");
                }finally{if(!host.HasExited){host.Kill();host.WaitForExit();}}
            }
            using(var manual=Start(true)){
                try{
                    Wait(()=>{manual.Refresh();return manual.MainWindowHandle!=0;},"standalone");
                    using var host=Start(false);Announced(host,"activated existing workbench");Finish(host);
                    if(manual.WaitForExit(650))throw new Exception("A manual viewer was closed with the game.");
                    Console.WriteLine("Manually opened viewer stayed open after F8 reactivation and owner exit.");
                }finally{manual.CloseMainWindow();if(!manual.WaitForExit(5000))throw new Exception("Standalone did not exit.");}
            }
            using var self=Process.GetCurrentProcess();using var stale=Start(true,self.Id+":1");
            if(!stale.WaitForExit(5000)||stale.ExitCode!=0)throw new Exception("Stale PID with wrong start time was accepted.");
            Console.WriteLine("Stale owner identity rejected at startup.");
        }finally{using var leftover=Viewer();if(leftover!=null){leftover.CloseMainWindow();leftover.WaitForExit(5000);}}
    }
}
