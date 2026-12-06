using System.Diagnostics;
using System.Runtime.InteropServices;
using RF4Lens;

namespace LensChecks;

internal static class ViewerLaunchChecks
{
    [DllImport("user32")]static extern bool ShowWindowAsync(nint handle,int command);
    [DllImport("user32")]static extern bool IsIconic(nint handle);
    internal static void Run(string root,bool bundled=false){
        // Run only in a scratch directory with a copy of the staged desktop program.
        var exe=Path.Combine(root,"Tools","RF4Lens","RF4Lens.exe");
        if(File.Exists(Path.Combine(root,"rf4_x64.exe")))throw new InvalidOperationException("Use a scratch folder without a game executable.");
        Environment.SetEnvironmentVariable("RF4_LENS_DATA_ROOT",Path.Combine(root,"test-data"));
        string runtime=Path.Combine(root,"extracted-runtime");
        string trace=Path.Combine(root,"desktop-host.txt");
        if(bundled){
            Environment.SetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR",runtime);
            Environment.SetEnvironmentVariable("DOTNET_HOST_TRACE","1");
            Environment.SetEnvironmentVariable("DOTNET_HOST_TRACEFILE",trace);
        }
        Process[] Matching()=>Process.GetProcessesByName("RF4Lens").Where(p=>string.Equals(p.MainModule?.FileName,exe,StringComparison.OrdinalIgnoreCase)).ToArray();
        void Until(Func<bool> test){var s=Stopwatch.StartNew();while(!test()){if(s.Elapsed.TotalSeconds>15)throw new TimeoutException("Viewer verification timed out.");Thread.Sleep(45);}}
        using var launch=new ViewerLauncher(root);if(Matching().Length!=0)throw new Exception("Expected no viewer before first request.");
        try{
            if(launch.Open()!="started desktop workbench")throw new Exception("First request did not start WPF.");
            Until(()=>Matching().Any(p=>p.MainWindowHandle!=0 && p.MainWindowTitle.Contains("研究工作台")));
            using var first=Matching().Single();
            if(bundled){
                // In a single-file publish CoreCLR can be linked into the exe rather than mapped as a DLL.
                var wpf=first.Modules.Cast<ProcessModule>().Single(m=>string.Equals(m.ModuleName,"PresentationNative_cor3.dll",StringComparison.OrdinalIgnoreCase));
                using var reader=new StreamReader(new FileStream(trace,FileMode.Open,FileAccess.Read,FileShare.ReadWrite));
                if(!Path.GetFullPath(wpf.FileName).StartsWith(runtime+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)
                    || !reader.ReadToEnd().Contains("is_framework_dependent=0",StringComparison.Ordinal))
                    throw new Exception("Workbench did not run self-contained with its bundled WPF runtime.");
                Console.WriteLine("Extracted ZIP: real WPF window, host confirms self-contained; desktop runtime loaded from the bundle.");
            }
            var h=first.MainWindowHandle;ShowWindowAsync(h,6);Until(()=>IsIconic(h));
            if(launch.Open()!="activated existing workbench")throw new Exception("Second request did not reuse existing viewer.");
            Until(()=>!IsIconic(h));
            if(Matching().Single().Id!=first.Id)throw new Exception("Reactivation did not preserve the process.");
            Console.WriteLine("On demand: zero viewers before first request; one real WPF workbench started; minimized then restored with same PID and HWND.");
        }finally{foreach(var p in Matching())using(p){p.CloseMainWindow();if(!p.WaitForExit(5000))throw new Exception("Test viewer did not exit.");}}
    }
}
