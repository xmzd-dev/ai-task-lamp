using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Automation;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Win32;
using Path=System.IO.Path;
public partial class Board {
    const int W=1062,H=706;
    const string Bg="#F2F5F3",Ink="#182F29",Fg="#647770",Accent="#067357",Pale="#E2F3EB",Line="#DFE7E2",White="#FFFFFF",Gray="#F1F4F2";
    readonly Canvas main=new Canvas{Width=W,Height=H,Background=B(Bg)};
    Canvas layer;
    static readonly string[] tabs={"运行概览","提醒规则","设备与接入","提醒记录"};
    readonly Border[] nav=new Border[4],enabled=new Border[6],muted=new Border[6],badges=new Border[6];
    readonly TextBlock[] details=new TextBlock[6];
    readonly Beacon beacon=new Beacon();
    TextBlock who,how,clockText,latest,portText,notice,stat,sub,deviceText,readerInfo;
    Border master,globalSound,finish;
    int page;long toastUntil,updated;
    readonly List<Action> bindings=new List<Action>();
    readonly Dictionary<string,SolidColorBrush> palette=new Dictionary<string,SolidColorBrush>();
    static SolidColorBrush B(string hex){var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));b.Freeze();return b;}
    SolidColorBrush BrushOf(string hex){
        if(!palette.ContainsKey(hex))palette.Add(hex,B(hex));return palette[hex];
    }
    T Put<T>(T view,double x,double y) where T:UIElement{
        var area=layer??main;area.Children.Add(view);Canvas.SetLeft(view,x);Canvas.SetTop(view,y);return view;
    }
    Border Rect(double x,double y,double w,double h,string bg,int radius=10,string edge=null){
        return Put(new Border{Width=w,Height=h,CornerRadius=new CornerRadius(radius),Background=BrushOf(bg),
          BorderBrush=edge==null?null:BrushOf(edge),BorderThickness=new Thickness(edge==null?0:1)},x,y);
    }
    TextBlock Label(string s,double size,string color,bool bold=false){
        return new TextBlock{Text=s,FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=size,Foreground=BrushOf(color),
            TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center};
    }
    TextBlock T(string s,double x,double y,double size=14,string color=Ink,bool bold=false,double width=0,bool center=false){
        var t=Put(Label(s,size,color,bold),x,y);
        if(width>0)t.Width=width;if(center)t.TextAlignment=TextAlignment.Center;return t;
    }
    TextBlock Middle(Border b,string text,string color=Ink,double size=14,bool bold=true){
        var t=Label(text,size,color,bold);t.HorizontalAlignment=HorizontalAlignment.Center;b.Child=t;return t;
    }
    Border Btn(string title,double x,double y,double w,double h,Action fn,string hint=null){
        var b=Rect(x,y,w,h,White,8,Line);Middle(b,title,Ink,13);
        AutomationProperties.SetName(b,hint??title);
        if(hint!=null)b.ToolTip=hint;
        b.Focusable=true;b.Cursor=Cursors.Hand;
        b.MouseEnter+=delegate{b.Opacity=.74;};b.MouseLeave+=delegate{b.Opacity=1;};
        Action act=()=>{try{fn();}catch(Exception ex){Toast("操作失败 · "+ex.GetType().Name);}};
        b.MouseLeftButtonUp+=delegate{b.Focus();act();};
        b.KeyDown+=(o,e)=>{if(e.Key==Key.Enter || e.Key==Key.Space){act();e.Handled=true;}};
        b.GotKeyboardFocus+=delegate{b.BorderThickness=new Thickness(2);};b.LostKeyboardFocus+=delegate{b.BorderThickness=new Thickness(1);};
        return b;
    }
    void Skin(Border b,string text,string bg,string fg,string edge){
        b.Background=BrushOf(bg);b.BorderBrush=BrushOf(edge);
        var t=(TextBlock)b.Child;t.Text=text;t.Foreground=BrushOf(fg);
    }
    void On(Border b,bool selected,string label){
        Skin(b,label,selected?Pale:White,selected?Accent:Fg,selected?"#BCDECE":Line);
    }
    void Build(){
        TextOptions.SetTextFormattingMode(main,TextFormattingMode.Display);
        Background=BrushOf(Bg);UseLayoutRounding=true;
        Content=new Viewbox{Child=main,Stretch=Stretch.Uniform};
        Rect(28,24,44,44,"#153D34",13);
        for(int i=0;i<3;i++)Put(new Ellipse{Width=7,Height=7,Fill=BrushOf(new[]{"#FF8169","#FFD467","#79EDB7"}[i])},36.5+i*10,42.5);
        T("AI 指示灯",84,27,24,Ink,true);
        string[] captions=tabs;
        for(int i=0;i<4;i++){int k=i;nav[i]=Btn(captions[i],250+i*112,26,106,40,()=>Navigate(k));}
        portText=Middle(Rect(779,26,255,40,"#E3EDE7",20),"正在连接设备","#39574F",13);
        var hero=Rect(28,91,277,505,"#123630",19);
        hero.Background=new LinearGradientBrush(BrushOf("#244E43").Color,BrushOf("#102723").Color,78);
        T("实时灯效",51,113,16,White,true);
        clockText=T("",144,116,12,"#AFD9C9",false,138);clockText.TextAlignment=TextAlignment.Right;
        Put(beacon,166.5-beacon.Width/2,143);
        how=T("",30,379,24,White,true,273,true);
        who=T("",38,422,14,"#C1DFD3",false,257,true);
        Rect(53,461,227,1,"#42635A",0);
        stat=T("",32,480,14,"#F1FDF7",true,269,true);
        sub=T("",38,509,12,"#ACCDC0",false,257,true);
        finish=Btn("结束本次提醒",77,545,179,34,()=>ActionFor("ack"),"结束绿灯提示，停止当前错误蜂鸣，保留任务状态");
        Skin(finish,"结束本次提醒","#295349","#EBFFF8","#477166");
        Rect(324,91,710,505,White,19,Line);
        Rect(28,614,1006,68,White,15,Line);
        T("最近动态",49,628,13,Fg,true);
        latest=T("",49,650,13,Ink,true,527);
        globalSound=Btn("全局静音",597,631,125,35,()=>{opt.Silence=!opt.Silence;opt.Snooze=0;Changed(opt.Silence?"全部声音已关闭":"全局静音已取消");});
        master=Btn("全部熄灯",733,631,125,35,()=>{opt.Dark=!opt.Dark;Changed(opt.Dark?"已暂停全部灯光与声音":"已恢复灯控");});
        Btn("隐藏到托盘",869,631,142,35,()=>Hide());
        notice=T("",32,685,12,Accent,true,993);
        Navigate(0);
    }
    void Navigate(int i){
        page=i;bindings.Clear();
        if(layer!=null)main.Children.Remove(layer);
        layer=new Canvas{Width=W,Height=H,IsHitTestVisible=true};main.Children.Add(layer);
        for(int n=0;n<4;n++)Skin(nav[n],tabs[n],n==i?"#193D34":Bg,n==i?White:Fg,n==i?"#193D34":Bg);
        if(i==0)Overview();else if(i==1)Rules();else if(i==2)Devices();else History();
        updated=0;Redraw();
    }
    void Overview(){
        T("应用状态",348,112,19,Ink,true);
        readerInfo=T("",510,117,13,Fg,false,496);readerInfo.TextAlignment=TextAlignment.Right;
        T("应用",350,163,13,Fg,true);
        T("当前状态",633,163,13,Fg,true,108,true);
        T("参与灯控",765,163,13,Fg,true,105,true);
        T("蜂鸣器",888,163,13,Fg,true,105,true);
        var names=new[]{"CX","DS","AG","G","CC","GH"};
        var colors=new[]{"#26483E","#4256C4","#3065B8","#216F85","#A34731","#674397"};
        var backgrounds=new[]{"#E0EEE7","#EBEEFF","#E5EFFF","#E5F5F6","#FBE8DE","#F2EBFB"};
        for(int i=0;i<6;i++){
            int a=i,y=189+61*i;
            Rect(348,y,660,1,"#EEF1EF",0);
            Middle(Rect(348,y+11,39,39,backgrounds[i],11),names[i],colors[i]);
            T(Engine.Names[i],400,y+9,15,Ink,true);
            details[i]=T("",400,y+34,12,Fg,false,226);
            badges[i]=Rect(633,y+14,108,33,Gray,15,Gray);Middle(badges[i],"",Fg,13);
            enabled[i]=Btn("",765,y+13,105,35,()=>{
                opt.Enabled[a]=!opt.Enabled[a];
                Changed(Engine.Names[a]+(opt.Enabled[a]?" 已参与灯控":" 已停止参与"));
            },Engine.Names[i]+" · 参与灯控");
            muted[i]=Btn("",888,y+13,105,35,()=>{
                opt.Muted[a]=!opt.Muted[a];Changed(Engine.Names[a]+(opt.Muted[a]?" 已静音":" 已开启声音"));
            },Engine.Names[i]+" · 蜂鸣器");
        }
        T("快捷键",350,562,13,Fg,true);
        var keys=T("",428,562,13,Ink,true);
        bindings.Add(()=>keys.Text="Codex 灯控    "+hotLight+"          Codex 静音    "+hotSound);
    }
    void Toast(string s){if(notice==null)return;notice.Text=s;toastUntil=Device.Now+3500;updated=0;}
    void ShowOutput(){
        beacon.ShowColor(dev.Ready?dev.Output.Shown:LampColor.Off);
    }
    void Redraw(){
        long now=Device.Now;if(now>=toastUntil)notice.Text="";
        engine.Tick(now);
        if(demo)beacon.ShowColor(LampOutput.Resolve(engine.Display,0));
        else ShowOutput();
        if(now<updated)return;updated=now+230;
        int total=engine.Tasks.Count(t=>engine.Included(t.app));
        bool quiet=opt.Quiet(now);
        string mode=new[]{"自动协调","Codex 优先","DSH 优先"}[opt.Mode];
        clockText.Text=engine.Held?"离开模式":engine.Until>now?"还剩 "+((engine.Until-now+999)/1000)+" 秒":mode;
        how.Text=opt.Dark?"全部熄灯":trial!=""?"灯光测试":Engine.Caption(engine.Group);
        who.Text=engine.Until>0?engine.LastApp+" 已完成"+(engine.Mixed?"  ·  "+Engine.Caption(engine.State):""):
            engine.State!="off"?engine.Owner+(total>1?" 等 "+total+" 项任务":""):"等待下一项任务";
        stat.Text="进行中 "+total+" 项      本次完成 "+engine.Completed+" 项";
        sub.Text=opt.Snooze>now?"暂停声音还剩 "+((opt.Snooze-now+59999)/60000)+" 分钟":quiet?"当前全局静音":
            (opt.Away?"离开模式  ·  等待手动确认":"完成提示 "+opt.Seconds+" 秒  ·  按应用控制声音");
        latest.Text=engine.History.Count>0?engine.History[0]:"暂无记录";
        portText.Text=demo?"●    界面预览    ·    未操作设备":dev.Ready?"●    CH341A    ·    "+dev.Port+"    已连接":dev.Problem;
        On(globalSound,opt.Silence,opt.Silence?"取消全局静音":"全局静音");
        On(master,opt.Dark,opt.Dark?"恢复灯控":"全部熄灯");
        if(page==0){
            readerInfo.Text=demo?"模拟数据":last==null?"正在读取本地任务…":
                last.bad>0?"部分记录暂不可读，稍后重试":last.log!="ok"&&codexProcess?"重试和审批信息受限":mode+"    /    只在本机处理";
            for(int i=0;i<6;i++){
                string p=engine.States[i];bool live=demo?i<2:i==0?engine.CodexLive:i==1?engine.DshLive:relay.Last[i]>0;
                string info=i<2?(live?(i==1&&dshBridge?"本地会话 · DSH 按钮已连接":"本地会话 · 已连接"):"等待应用启动"):
                    (live?"已收到事件 · "+DateTimeOffset.FromUnixTimeMilliseconds(relay.Last[i]).LocalDateTime.ToString("HH:mm:ss"):"待接入 · 见设备与接入");
                details[i].Text=!opt.Enabled[i]?"已忽略":!engine.Included(i)?"当前由其他应用优先控制":info;
                bool done=engine.Until>0&&engine.LastSource==i&&p=="off";
                string label=done?"刚刚完成":p=="off"&&!live?"未连接":Engine.Caption(p)+(engine.Counts[i]>1?" "+engine.Counts[i]:"");
                string bg=p=="waiting"?"#FFF0CF":p=="error"?"#FFE4DF":p=="working"||done?Pale:Gray;
                Skin(badges[i],label,bg,p=="waiting"?"#996002":p=="error"?"#B1352E":p=="working"||done?Accent:Fg,bg);
                On(enabled[i],opt.Enabled[i],opt.Enabled[i]?"参与":"关闭");On(muted[i],false,opt.Muted[i]?"已静音":"有声");
            }
        }
        if(page==2)deviceText.Text=demo?"CH341A    ·    预览模式":(dev.Ready?"已连接    "+dev.Port+"     /     WCH CH341A     /     驱动可用":dev.Problem);
        foreach(var action in bindings)action();
    }
    public void RenderSamples(){
        for(int p=0;p<4;p++){
            Navigate(p);
            main.Measure(new Size(W,H));main.Arrange(new Rect(0,0,W,H));main.UpdateLayout();
            var img=new RenderTargetBitmap(W,H,96,96,PixelFormats.Pbgra32);img.Render(main);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(img));
            using(var f=File.Create(Path.Combine(Directory.GetCurrentDirectory(),"panel-"+p+".png")))enc.Save(f);
        }
    }
}
