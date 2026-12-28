using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using System.Threading;

class TestHost {
    static int count;
    static void Check(bool result,string name){
        if(!result)throw new Exception(name);
        count++;
    }
    static void Click(Border b){
        b.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonUpEvent});
    }
    static void CheckBeacon(Board ui,Beacon lamp,System.Windows.Forms.NotifyIcon tray) {
        Check(!ui.IsVisible && !tray.Visible,"test hidden without registering a shell icon");
        var output=new LampOutput((channel,value)=>{});
        var frames=new Dictionary<LampColor,System.Drawing.Icon>();
        output.Changed+=()=>{
            var color=output.Shown;
            ui.ShowLight(color);
            Check(lamp.Current==color && tray.Icon!=null,"hidden preview and tray "+color);
            if(frames.ContainsKey(color)){
                Check(Object.ReferenceEquals(tray.Icon,frames[color]),"reuse tray icon "+color);
            }else{
                frames.Add(color,tray.Icon);
                int rgb=System.Drawing.ColorTranslator.FromHtml(Beacon.LensColor(color)).ToArgb();
                using(var bitmap=tray.Icon.ToBitmap()){
                    Check(bitmap.GetPixel(11,16).ToArgb()==rgb && bitmap.GetPixel(20,16).ToArgb()==rgb,
                        "single colour on both sides of the tray light "+color);
                }
            }
        };
        output.Apply("working",100); Check(lamp.Current==LampColor.Yellow,"blink amber on");
        output.Apply("working",600); Check(lamp.Current==LampColor.Off,"blink amber off");
        output.Apply("working",1100); Check(lamp.Current==LampColor.Yellow,"blink amber on again");
        output.Apply("waiting",1200);output.Apply("waiting",1800);Check(lamp.Current==LampColor.Yellow,"steady amber");
        output.Apply("error",1900); Check(lamp.Current==LampColor.Red,"blink red on");
        output.Apply("error",2400); Check(lamp.Current==LampColor.Off,"blink red off");
        foreach(string state in new[]{"working","waiting","error"}){
            output.Reset();
            var engine=new Engine(new Options());
            engine.Update(new[]{new TaskInfo{app=0,phase=state,session="one"}},
                new[]{new TaskInfo{app=1,session="two",key="done",at=1300}},1300);
            output.Apply(engine.Display,1300);
            Check(lamp.Current==LampColor.Green,"mixed green "+state);
            engine.Tick(1800);output.Apply(engine.Display,1800);
            Check(lamp.Current==(state=="error"?LampColor.Red:LampColor.Yellow),"mixed second colour "+state);
            engine.Tick(7300);output.Apply(engine.Display,7300);
            engine.Tick(7800);output.Apply(engine.Display,7800);
            Check(lamp.Current==(state=="waiting"?LampColor.Yellow:LampColor.Off),"after completion "+state);
        }
        output.Apply("yellow",7900); Check(lamp.Current==LampColor.Yellow,"trial light");
        output.Reset(); Check(lamp.Current==LampColor.Off,"light off after disconnect");
        Check(frames.Count==4,"all four tray icons exercised");
    }
    static void RenderBeaconStates(){
        var phases=new[]{LampColor.Off,LampColor.Red,LampColor.Yellow,LampColor.Green};
        string[] labels={"熄灯","红灯","黄灯","绿灯"};
        int w=992,h=274;
        var strip=new Canvas{Width=w,Height=h,Background=new LinearGradientBrush(
            Color.FromRgb(0x23,0x4e,0x43),Color.FromRgb(0x11,0x2b,0x25),90)};
        for(int i=0;i<phases.Length;i++){
            var lamp=new Beacon();
            lamp.ShowColor(phases[i]);
            Check(lamp.Current==phases[i],"preview "+phases[i]);
            var label=new TextBlock{Text=labels[i],TextAlignment=TextAlignment.Center,Width=lamp.Width,
                Foreground=Brushes.White,FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=15,FontWeight=FontWeights.SemiBold};
            Canvas.SetLeft(lamp,lamp.Width*i);Canvas.SetTop(lamp,7);
            Canvas.SetLeft(label,lamp.Width*i);Canvas.SetTop(label,236);
            strip.Children.Add(lamp);strip.Children.Add(label);
        }
        strip.Measure(new Size(w,h));strip.Arrange(new Rect(0,0,w,h));strip.UpdateLayout();
        var bmp=new RenderTargetBitmap(w*2,h*2,192,192,PixelFormats.Pbgra32);
        bmp.Render(strip);
        var pixels=new byte[4];
        int[] colors={0x314C44,0xFF806D,0xFFD466,0x57E6AC};
        for(int i=0;i<colors.Length;i++){
            bmp.CopyPixels(new Int32Rect((i*248+124)*2,180,1,1),pixels,4,0);
            Check((BitConverter.ToInt32(pixels,0)&0xffffff)==colors[i],"rendered colour "+phases[i]);
        }
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
        using(var file=File.Create("beacon-states.png"))encoder.Save(file);
    }
    [STAThread] public static void Main(){
        var app=new Application();
        var ui=new Board(true);
        var fl=BindingFlags.Instance|BindingFlags.NonPublic;
        try{
            CheckBeacon(ui,(Beacon)typeof(Board).GetField("beacon",fl).GetValue(ui),
                (System.Windows.Forms.NotifyIcon)typeof(Board).GetField("tray",fl).GetValue(ui));
        }finally{ui.DisposeTray();}
        RenderBeaconStates();
        var nav=(Border[])typeof(Board).GetField("nav",fl).GetValue(ui);
        var en=(Border[])typeof(Board).GetField("enabled",fl).GetValue(ui);
        var m=(Border[])typeof(Board).GetField("muted",fl).GetValue(ui);
        var opts=(Options)typeof(Board).GetField("opt",fl).GetValue(ui);
        for(int i=0;i<6;i++){
            var prior=opts.Muted[i];
            Click(m[i]); Check(opts.Muted[i]!=prior,"sound");
            Click(en[i]);Check(!opts.Enabled[i],"disabled");
            Click(en[i]);Click(m[i]);Check(opts.Enabled[i] && opts.Muted[i]==prior,"restored");
        }
        foreach(int i in new[]{1,2,3,0}){
            Click(nav[i]);
            Check((int)typeof(Board).GetField("page",fl).GetValue(ui)==i,"tab");
        }
        var hub=new Relay(0);
        var e=new Engine(new Options());
        string[] begin={"PreInvocation","BeforeAgent","UserPromptSubmit","userPromptSubmitted"};
        string[] end={"Stop","AfterAgent","Stop","agentStop"};
        for(int i=2;i<6;i++){
            string json=@"{""session_id"":""S"",""sessionId"":""S"",""conversationId"":""S"",""fullyIdle"":true,""terminationReason"":""NO_TOOL_CALL""}";
            var a=Hooks.Parse(Engine.Tags[i],begin[i-2],json);
            var b=Hooks.Parse(Engine.Tags[i],end[i-2],json);
            Check(a.Phase==Phase.Working&&b.Phase==Phase.Done,"hook mapped");
            var done=new List<TaskInfo>();
            hub.Accept(new TaskInfo{app=i,phase="working",session=a.Session,at=1},done,1);
            hub.Accept(new TaskInfo{app=i,phase="done",session=b.Session,at=125},done,125);
            hub.Accept(new TaskInfo{app=i,phase="done",session=b.Session,at=130},done,130);
            Check(done.Count==1,"duplicate");
            var tasks=new[]{new TaskInfo{app=0,phase="waiting",session="live"}};
            e.Update(tasks,done,130);Check(e.Group=="green-yellow","mixed");
            e.Tick(630);Check(e.Display=="yellow","mixed yellow");
        }
        var ns=new TaskInfo[0];
        var work=new[]{new TaskInfo{app=0,phase="working",session="main"}};
        var success=new[]{new TaskInfo{app=1,session="dsh",key="X",at=1000}};
        e=new Engine(new Options{CueMode=1});e.Update(work,success,1000);
        Check(e.Group=="working"&&!e.Sound(1000,true),"all-only");
        e=new Engine(new Options{CueMode=2});e.Update(work,success,1000);e.Tick(1500);
        Check(e.Display=="green"&&e.Sound(1500,true),"exclusive");
        e=new Engine(new Options{Away=true});e.Update(ns,success,1000);e.Tick(100000);
        Check(e.Display=="green","held");
        e.Acknowledge();e.Tick(100001);Check(e.Display=="off","acknowledged");
        e=new Engine(new Options{Silence=true});e.Update(work,success,1000);
        Check(e.Display=="green"&&!e.Sound(1000,true),"silent");
        e=new Engine(new Options{Mode=1});e.CodexLive=true;e.Update(work,success,1000);
        Check(e.Display=="working"&&!e.Sound(1000,true),"priority");
        Console.WriteLine("{0} UI, hook and scheduling checks passed",count);
    }
}
