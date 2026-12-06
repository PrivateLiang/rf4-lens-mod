using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace RF4Lens;

// Normal, movable desktop window. It handles F8 only when it has focus.
internal sealed class GameCompanionWindow(Workspace window,string game,Process? owner)
{
    [StructLayout(LayoutKind.Sequential)]internal struct RectI{public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]struct MonitorInfo{public int Size;public RectI Monitor,Work;public uint Flags;}
    delegate bool MonitorCallback(nint m,nint dc,nint r,nint d);
    [DllImport("user32")]static extern bool EnumDisplayMonitors(nint dc,nint clip,MonitorCallback callback,nint data);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern bool GetMonitorInfo(nint monitor,ref MonitorInfo info);
    [DllImport("user32")]static extern bool GetWindowRect(nint h,out RectI r);
    [DllImport("user32")]static extern uint GetDpiForWindow(nint h);
    [DllImport("user32")]static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int height,uint flags);
    [DllImport("user32")]static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32")]static extern short GetAsyncKeyState(int key);
    readonly DispatcherTimer release=new(){Interval=TimeSpan.FromMilliseconds(35)};
    nint GameWindow(){
        if(owner!=null){owner.Refresh();return owner.HasExited?0:owner.MainWindowHandle;}
        foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(game)))using(p){
            try{if(string.Equals(p.MainModule?.FileName,game,StringComparison.OrdinalIgnoreCase) && p.MainWindowHandle!=0)return p.MainWindowHandle;}
            catch(Exception e)when(e is InvalidOperationException or System.ComponentModel.Win32Exception){}
        }
        return 0;
    }
    internal void Attach(){
        void Arm(){if(GetAsyncKeyState(0x77)<0)release.Start();}
        release.Tick+=(_,_)=>{if(GetAsyncKeyState(0x77)>=0)release.Stop();};
        window.Activated+=(_,_)=>Arm();Arm();window.Closed+=(_,_)=>release.Stop();
        window.PreviewKeyDown+=(_,e)=>{
            if(e.Key!=Key.F8||Keyboard.Modifiers!=ModifierKeys.None)return;
            e.Handled=true;if(e.IsRepeat||release.IsEnabled)return;
            var h=GameWindow();if(h==0)return;window.WindowState=WindowState.Minimized;SetForegroundWindow(h);
        };
        var gameH=GameWindow();if(gameH==0)return;
        window.SwitchHint.Text="F8 回游戏   ·   可拖到另一块屏幕";
        // Only choose an initial place. Later activations leave the tester's layout alone.
        var self=new WindowInteropHelper(window).Handle;
        if(!GetWindowRect(gameH,out var g)||!GetWindowRect(self,out var me))return;
        var work=new List<RectI>();
        EnumDisplayMonitors(0,0,(m,_,_,_)=>{var i=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};if(GetMonitorInfo(m,ref i))work.Add(i.Work);return true;},0);
        double scale=Math.Max(1,GetDpiForWindow(self)/96d);
        var place=Beside(g,work,me.Right-me.Left,me.Bottom-me.Top,(int)Math.Ceiling(window.MinWidth*scale),(int)Math.Ceiling(window.MinHeight*scale));
        if(place is {} p)SetWindowPos(self,0,p.Left,p.Top,p.Right-p.Left,p.Bottom-p.Top,0x14); // no z-order or activation change
    }
    internal static RectI? Beside(RectI g,IEnumerable<RectI> areas,int width,int height,int minW,int minH){
        var options=new List<RectI>();
        foreach(var a in areas){
            void Add(int left,int top,int right,int bottom){
                int w=Math.Min(width,right-left),h=Math.Min(height,bottom-top);if(w<minW||h<minH)return;
                int x=Math.Clamp(g.Right+6,left,right-w),y=Math.Clamp(g.Top,top,bottom-h);
                options.Add(new(){Left=x,Top=y,Right=x+w,Bottom=y+h});
            }
            Add(Math.Max(g.Right+6,a.Left),a.Top,a.Right,a.Bottom);
            Add(a.Left,a.Top,Math.Min(g.Left-6,a.Right),a.Bottom);
            Add(a.Left,Math.Max(g.Bottom+6,a.Top),a.Right,a.Bottom);
            Add(a.Left,a.Top,a.Right,Math.Min(g.Top-6,a.Bottom));
        }
        return options.Count==0?null:options.OrderByDescending(r=>(long)(r.Right-r.Left)*(r.Bottom-r.Top))
            .ThenBy(r=>Math.Abs((long)r.Left-g.Right)+Math.Abs((long)r.Top-g.Top)).First();
    }
}
