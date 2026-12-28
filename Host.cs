using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Drawing;
using System.Diagnostics;
using System.Text;
using System.Linq;
using System.IO;
using System.Threading;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

public partial class Board : Window {
    readonly Engine engine;
    readonly Options opt;
    readonly Device dev=new Device();
    readonly StreamReaderHost host=new StreamReaderHost();
    readonly Relay relay=new Relay(Device.Now);
    readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Normal);
    readonly Forms.NotifyIcon tray=new Forms.NotifyIcon();
    readonly Dictionary<LampColor,System.Drawing.Icon> trayIcons=new Dictionary<LampColor,System.Drawing.Icon>();
    LampColor trayColor;
    readonly string id=Guid.NewGuid().ToString("N");
    readonly int session=Process.GetCurrentProcess().SessionId;
    readonly Dictionary<string,EventWaitHandle> commands=new Dictionary<string,EventWaitHandle>();
    Forms.ToolStripMenuItem switchC,muteC,muteAll,blackout;
    Snapshot last;
    long nextProcess,nextRead,nextBeat,nextUi,trialUntil;
    readonly long born=Device.Now;
    string lastTip="",prevGroup="",previousWaiting="",hotLight="",hotSound="",trial="";
    bool dshBridge,dshProcess,codexProcess,stopped,demo,closing;
    int[] seenCount=new int[6];
    IntPtr hwnd;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int n,uint mods,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int n);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    public Board(bool example){
        demo=example;
        opt=demo?new Options():Store.Get();
        engine=new Engine(opt);
        Title="AI 指示灯";WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Width=Math.Min(1082,SystemParameters.WorkArea.Width*.96);Height=Math.Min(758,SystemParameters.WorkArea.Height*.94);
        MinWidth=700;MinHeight=490;
        if(demo){
            engine.CodexLive=engine.DshLive=true;
            engine.Update(new[]{new TaskInfo{app=0,phase="working"},new TaskInfo{app=0,phase="working"},new TaskInfo{app=1,phase="waiting"}},
                new[]{new TaskInfo{app=0,session="a",key="b",at=Device.Now}},Device.Now);
            opt.Muted[1]=true;hotLight="Ctrl+Alt+F9";hotSound="Ctrl+Alt+F10";
        }
        Build();
        if(demo)return;
        Directory.CreateDirectory(Store.Inbox);
        Relay.Templates();
        foreach(var name in new[]{"quit","toggle","mute","open","ack"})commands[name]=new EventWaitHandle(false,EventResetMode.AutoReset,Program.Prefix+name);
        hwnd=new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(hwnd).AddHook(Wnd);
        Hotkeys();
        MakeTray();
        SystemEvents.SessionSwitch+=SessionSwitch;
        SystemEvents.PowerModeChanged+=PowerChange;
        Application.Current.SessionEnding+=delegate{Shutdown();};
        Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){if(!closing){e.Cancel=true;Hide();}};
        engine.Note("灯控已启动，历史任务不会重新提示");
        Beat(true);
        dev.Output.Changed+=OutputChanged;
        dev.Prefer=opt.Port;dev.Start();
        timer.Interval=TimeSpan.FromMilliseconds(24);
        timer.Tick+=delegate{Tick();};
        Tick();timer.Start();
    }
    void OutputChanged(){
        // Never block the serial worker. Read the latest output when dispatched
        // so a busy UI cannot replay old transitions after a pause.
        Dispatcher.BeginInvoke(DispatcherPriority.Render,new Action(delegate{
            if(!stopped)ShowOutput();
        }));
    }
    void SessionSwitch(object sender,SessionSwitchEventArgs e){
        Dispatcher.BeginInvoke(new Action(delegate{
            if(e.Reason==SessionSwitchReason.SessionLock)engine.Locked=true;
            if(e.Reason==SessionSwitchReason.SessionUnlock)engine.Locked=false;
        }));
    }
    void PowerChange(object sender, PowerModeChangedEventArgs e){
        Dispatcher.BeginInvoke(new Action(delegate{
            if(e.Mode==PowerModes.Suspend){dev.Wanted="off";dev.Paused=true;dev.Refresh=true;engine.Flush();}
            if(e.Mode==PowerModes.Resume){dev.Paused=false;dev.Refresh=true;engine.Flush();host.Dispose();nextProcess=0;}
        }));
    }
    void Hotkeys(){
        UnregisterHotKey(hwnd,1);UnregisterHotKey(hwnd,2);
        hotLight=Bind(1,opt.LightKey);hotSound=Bind(2,opt.SoundKey);
    }
    string Bind(int n,int k){
        if(RegisterHotKey(hwnd,n,0x4003,(uint)k))return "Ctrl+Alt+F"+(k-111);
        if(RegisterHotKey(hwnd,n,0x4007,(uint)k))return "Ctrl+Alt+Shift+F"+(k-111);
        return "快捷键占用";
    }
    IntPtr Wnd(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){
        if(msg==0x312){handled=true;ActionFor(w.ToInt32()==1?"toggle":"mute");}
        if(msg==0x219){dev.Refresh=true;}
        return IntPtr.Zero;
    }
    void ActionFor(string action){
        switch(action){
            case "quit": Shutdown();return;
            case "open":Show();if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Activate();Redraw();return;
            case "toggle":opt.Enabled[0]=!opt.Enabled[0];Changed("Codex 灯控已"+(opt.Enabled[0]?"开启":"关闭"));break;
            case "mute":opt.Muted[0]=!opt.Muted[0];Changed("Codex 蜂鸣已"+(opt.Muted[0]?"静音":"开启"));break;
            case "ack":engine.Acknowledge();Changed("已结束本次提醒");break;
        }
    }
    void Changed(string message){
        if(demo)return;
        if(!Store.Save(Store.Config,opt))message="设置保存失败，本次仍生效";
        engine.Note(message);lastTip="";nextRead=nextBeat=nextUi=0;
        if(opt.Dark){trialUntil=0;engine.Flush();dev.Wanted="off";}
        if(!IsVisible&&opt.Notify)tray.ShowBalloonTip(1500,"AI 指示灯",message,Forms.ToolTipIcon.None);
        else{Toast(message);Redraw();}
    }
    Forms.ToolStripMenuItem Item(string label,Action fn){
        var item=new Forms.ToolStripMenuItem(label);item.Click+=delegate{fn();};tray.ContextMenuStrip.Items.Add(item);return item;
    }
    void MakeTray(){
        tray.ContextMenuStrip=new Forms.ContextMenuStrip();
        Item("打开 AI 指示灯",()=>ActionFor("open"));
        tray.ContextMenuStrip.Items.Add(new Forms.ToolStripSeparator());
        switchC=Item("Codex 参与",()=>ActionFor("toggle"));
        muteC=Item("Codex 静音",()=>ActionFor("mute"));
        muteAll=Item("全部静音",()=>{opt.Silence=!opt.Silence;opt.Snooze=0;Changed("全局声音已更新");});
        blackout=Item("全部熄灯",()=>{opt.Dark=!opt.Dark;Changed(opt.Dark?"全部熄灯":"已恢复灯光");});
        Item("勿扰 1 小时",()=>{opt.Snooze=Device.Now+3600000;Changed("暂停蜂鸣 1 小时");});
        Item("结束本次提醒",()=>ActionFor("ack"));
        tray.ContextMenuStrip.Items.Add(new Forms.ToolStripSeparator());
        Item("退出并交还 DSH",()=>ActionFor("quit"));
        tray.MouseDoubleClick+=delegate(object sender,Forms.MouseEventArgs e){if(e.Button==Forms.MouseButtons.Left)ActionFor("open");};
        ShowOutput();UpdateTrayMenu();tray.Visible=true;
    }
    void UpdateTrayMenu(){
        string caption=opt.Dark?"已熄灯":Engine.Caption(engine.Group);
        string title="AI 指示灯  ·  "+(dev.Ready?dev.Port:dev.Problem)+"  ·  "+caption+
            (engine.Owner!="none"?"  ·  "+engine.Owner:"")+(opt.Quiet(Device.Now)?"  ·  静音":"");
        if(title==lastTip)return;lastTip=title;
        tray.Text=title.Substring(0,Math.Min(63,title.Length));
        switchC.Text="Codex 参与    "+hotLight;switchC.Checked=opt.Enabled[0];
        muteC.Text="Codex 静音    "+hotSound;muteC.Checked=opt.Muted[0];
        muteAll.Checked=opt.Silence;blackout.Checked=opt.Dark;
    }
    // Both views use the same serial output sample, even when the window is hidden.
    internal void ShowLight(LampColor color){
        beacon.ShowColor(color);
        if(tray.Icon!=null && trayColor==color)return;
        System.Drawing.Icon icon;
        if(!trayIcons.TryGetValue(color,out icon)){
            icon=MakeTrayIcon(color);
            trayIcons.Add(color,icon);
        }
        tray.Icon=icon;
        trayColor=color;
    }
    static System.Drawing.Icon MakeTrayIcon(LampColor color){
        using(var bitmap=new Bitmap(32,32))
        using(var g=Graphics.FromImage(bitmap))
        using(var lens=new SolidBrush(ColorTranslator.FromHtml(Beacon.LensColor(color)))){
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillEllipse(Brushes.White,0,0,31,31);g.FillEllipse(Brushes.DarkSlateGray,1,1,29,29);
            g.FillEllipse(lens,6,6,19,19);
            var h=bitmap.GetHicon();
            try{using(var icon=System.Drawing.Icon.FromHandle(h))return (System.Drawing.Icon)icon.Clone();}
            finally{DestroyIcon(h);}
        }
    }
    internal void DisposeTray(){
        tray.Visible=false;tray.Dispose();
        foreach(var icon in trayIcons.Values)icon.Dispose();
        trayIcons.Clear();
    }
    bool Alive(string name){
        bool found=false;
        foreach(var p in Process.GetProcessesByName(name))using(p){try{if(p.SessionId==session&&!p.HasExited)found=true;}catch{}}
        return found;
    }
    void Scan(long now){
        if(now>=nextProcess){
            nextProcess=now+1400;codexProcess=Alive("codex");dshProcess=Alive("DeepSeek Harness")||Alive("dsh");
        }
        var report=Store.Read<Report>(Store.DshFile);
        dshBridge=report!=null&&report.online&&report.id==id&&now-report.at<4800&&now-report.at>=-1500;
        if(dshBridge&&report.muted!=opt.LastDshMute){
            opt.Muted[1]=report.muted;opt.LastDshMute=report.muted;
            Store.Save(Store.Config,opt);
            engine.Note("已同步 DSH 扬声器设置");
        }
        var done=new List<TaskInfo>();
        last=host.Poll(now,done);
        engine.CodexLive=codexProcess && last!=null;
        engine.DshLive=(dshBridge||dshProcess) && last!=null;
        var tasks=new List<TaskInfo>();
        if(last!=null&&last.active!=null)tasks.AddRange(last.active.Where(t=>t.app==0?engine.CodexLive:engine.DshLive));
        tasks.AddRange(relay.Poll(now,done));
        engine.Update(tasks,done.OrderBy(t=>t.at),now);
        var waits=String.Join("、",tasks.Where(t=>engine.Included(t.app)&&t.phase=="waiting").Select(t=>Engine.Tags[t.app]).Distinct());
        if(!String.IsNullOrEmpty(waits)&&previousWaiting!=waits && opt.Notify&&!engine.Locked&&!opt.Dark && now>born+3500)
            tray.ShowBalloonTip(3500,"需要确认",waits+" 正在等待操作",Forms.ToolTipIcon.None);
        previousWaiting=waits;
    }
    void Tick(){
        if(stopped)return;
        long now=Device.Now;
        foreach(var pair in commands)if(pair.Value.WaitOne(0)){ActionFor(pair.Key);if(stopped)return;}
        if(now>=nextRead){
            nextRead=now+150;
            try{Scan(now);}catch(Exception ex){engine.Note("状态读取异常 · "+ex.GetType().Name);nextRead=now+1300;}
        }
        engine.Tick(now);
        if(now>=trialUntil||opt.Dark||engine.Locked&&opt.LockQuiet)trial="";
        dev.Wanted=trial!=""?trial:engine.Display;
        if(engine.Sound(now,dev.Ready && trial=="" && now>=born+2000))dev.Beep(opt.Pulse);
        if(prevGroup!=engine.Group || now>=nextBeat){
            prevGroup=engine.Group;nextBeat=now+1100;Beat(true);UpdateTrayMenu();
        }
        if(now>=nextUi){
            nextUi=now+90;
            if(IsVisible)Redraw();
        }
    }
    void Beat(bool online){
        Store.Save(Store.Status,new {id=id,at=Device.Now,online=online,owner=engine.Owner,plan=engine.Group,
            enabled=opt.Enabled[0],muted=opt.Muted[0],codexRunning=codexProcess,codexState=engine.States[0],
            dshOnline=dshBridge||dshProcess,dshBridge=dshBridge,dshMuted=opt.Muted[1],
            logReader=last==null?"pending":last.log,serialReady=dev.Ready,port=dev.Port,hardwareError=dev.Problem,
            output=dev.Output.Shown.ToString(),preview=beacon.Current.ToString(),tray=trayColor.ToString(),lastIntervalMs=dev.Output.LastIntervalMs,
            lightKey=hotLight,soundKey=hotSound,version=LampRelease.Version,counts=engine.Counts,seconds=opt.Seconds,completed=engine.Completed});
    }
    public void Shutdown(){
        if(stopped)return;stopped=true;closing=true;
        timer.Stop();UnregisterHotKey(hwnd,1);UnregisterHotKey(hwnd,2);
        SystemEvents.SessionSwitch-=SessionSwitch;SystemEvents.PowerModeChanged-=PowerChange;
        dev.Output.Changed-=OutputChanged;
        dev.Dispose();ShowOutput();Beat(false);host.Dispose();
        DisposeTray();
        foreach(var ev in commands.Values)ev.Dispose();
        Application.Current.Shutdown();
    }
}
public static class Program {
    public static readonly string Prefix=@"Local\CodexLamp-"+System.Security.Principal.WindowsIdentity.GetCurrent().User.Value+"-";
    [STAThread] public static int Main(string[] args){
        string action=args.Length>0?args[0].TrimStart('-'):"open";
        bool demo=action=="render",first;
        using(var mutex=new Mutex(true,Prefix+(demo?"render":"single"),out first)){
            if(!first){
                if(demo)return 1;
                try{using(var e=EventWaitHandle.OpenExisting(Prefix+(action=="tray"?"open":action)))e.Set();return 0;}catch{return 2;}
            }
            if(action!="open"&&action!="tray"&&!demo)return 3;
            try{
                var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                var view=new Board(demo);
                if(demo){view.RenderSamples();return 0;}
                app.DispatcherUnhandledException+=delegate(object sender,DispatcherUnhandledExceptionEventArgs e){
                    e.Handled=true;view.Shutdown();
                };
                if(action=="open")view.Show();
                app.Run();
            }catch(Exception ex){
                try{File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"launch.log"),ex.ToString());}catch{}
                return 4;
            }finally{mutex.ReleaseMutex();}
        }
        return 0;
    }
}
