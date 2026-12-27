using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using Microsoft.Win32;

public partial class Board {
    void Switch(string title,int x,int y,int w,Func<bool> get,Action<bool> set){
        var b=Btn(title,x,y,w,34,()=>{set(!get());Changed(title+(get()?" · 开启":" · 关闭"));});
        bindings.Add(()=>On(b,get(),title+"  "+(get()?"开":"关")));
    }
    TextBox Field(int x,int y,int w,int value){
        return Put(new TextBox{Width=w,Height=32,Text=value.ToString(),FontFamily=new FontFamily("Segoe UI"),FontSize=15,
            HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,BorderBrush=B(Line)},x,y);
    }
    int IntVal(TextBox f,int min,int max){int val;if(!int.TryParse(f.Text,out val)||val<min||val>max)throw new ArgumentException();return val;}
    void Rules(){
        T("提醒规则",348,113,19,Ink,true);T("设置自动保存在这台电脑上",786,120,13,Fg);
        T("应用协调",349,170,14,Ink,true);
        for(int i=0;i<3;i++){
            int k=i;string label=new[]{"自动协调","Codex 优先","DSH 优先"}[i];
            var b=Btn(label,468+i*145,162,135,34,()=>{opt.Mode=k;engine.Flush();Changed("应用协调 · "+label);});
            bindings.Add(()=>On(b,opt.Mode==k,label));
        }
        T("完成绿灯",349,219,14,Ink,true);
        var sec=Field(750,212,58,opt.Seconds);
        for(int i=0;i<3;i++){
            int s=new[]{3,6,10}[i];
            var b=Btn(s+" 秒",468+i*92,211,82,34,()=>{opt.Seconds=s;sec.Text=s.ToString();Changed("绿灯将显示 "+s+" 秒");});
            bindings.Add(()=>On(b,opt.Seconds==s,s+" 秒"));
        }
        T("秒",817,219,13,Fg);
        Btn("应用自定义",850,211,123,34,()=>{try{opt.Seconds=IntVal(sec,1,120);Changed("完成时长已更新");}catch{Toast("请输入 1 至 120 秒");}});
        T("提示方式",349,264,14,Ink,true);
        for(int i=0;i<3;i++){
            int k=i;string label=new[]{"逐项混合","全部完成再提示","逐项独占绿灯"}[i];
            var b=Btn(label,468+i*145,257,135,31,()=>{opt.CueMode=k;engine.Flush();Changed("提示方式 · "+label);},
                new[]{"每项成功均短鸣一次，绿灯与其他任务颜色每 0.5 秒交替","仅在最后一项成功结束时提醒","每项成功后短暂只显示绿灯"}[k]);
            bindings.Add(()=>On(b,opt.CueMode==k,label));
        }
        Rect(349,297,660,1,Line,0);
        T("错误蜂鸣",349,315,14,Ink,true);
        var limit=Field(468,308,50,opt.AlarmLimit);T("次后停响（0 不限）",525,316,13,Fg);
        T("短鸣",686,316,13,Fg);var pulse=Field(731,308,52,opt.Pulse);T("毫秒",791,316,13,Fg);
        T("忽略短于",349,364,14,Ink,true);var min=Field(468,356,50,opt.MinSeconds);T("秒的任务",525,365,13,Fg);
        var from=Field(680,356,43,opt.NightStart);T("时至",730,364,13,Fg);
        var to=Field(766,356,43,opt.NightEnd);T("时",817,364,13,Fg);
        Btn("保存参数",850,308,123,34,()=>{
            try{
                int l=IntVal(limit,0,20),p=IntVal(pulse,60,300),s=IntVal(from,0,23),e=IntVal(to,0,23),m=IntVal(min,0,60);
                if(s==e)throw new ArgumentException();
                opt.AlarmLimit=l;opt.Pulse=p;opt.NightStart=s;opt.NightEnd=e;opt.MinSeconds=m;Changed("声音与时间参数已保存");
            }catch{Toast("次数 0–20，短鸣 60–300 毫秒，忽略 0–60 秒，勿扰时段使用不同的整点数");}
        });
        Switch("夜间静音",850,355,123,()=>opt.Schedule,v=>{opt.Schedule=v;});
        T("临时勿扰",349,411,14,Ink,true);
        for(int i=0;i<4;i++){
            int minutes=new[]{15,30,60,0}[i];
            Btn(minutes==0?"结束勿扰":minutes+" 分钟",468+i*128,404,117,34,()=>{
                opt.Snooze=minutes==0?0:Device.Now+minutes*60000L;Changed(minutes==0?"临时勿扰已结束":"已暂停声音 "+minutes+" 分钟");
            });
        }
        Switch("离开模式",349,459,142,()=>opt.Away,v=>{opt.Away=v;});
        Switch("锁屏熄灯",504,459,142,()=>opt.LockQuiet,v=>{opt.LockQuiet=v;});
        Switch("桌面通知",659,459,142,()=>opt.Notify,v=>{opt.Notify=v;});
        Btn("确认当前提醒",816,459,157,34,()=>ActionFor("ack"));
        T("离开模式下，最后一个任务完成后保持绿灯，直到手动确认或开始新任务。",349,512,13,Fg);
        T("静音只影响声音。错误每 2 秒提醒，完成提示期间暂停错误蜂鸣。",349,543,13,Fg);
    }
    void TryLight(string phase){
        if(!dev.Ready || opt.Dark || engine.Locked){Toast("请先确认设备已连接、未熄灯且电脑已解锁");return;}
        trial=phase;trialUntil=Device.Now+1400;Toast("正在试灯，结束后自动恢复当前状态");
    }
    void Driver(){
        if(dev.Ready || dev.Ports.Length>0){Toast("已能识别串口，无需重装驱动");return;}
        if(!dev.Attached){Toast("未检测到 CH341A，请先插入设备");return;}
        string file=Path.Combine(Store.Root,@"driver\CH341SER.INF");
        using(var sha=System.Security.Cryptography.SHA256.Create()){
            if(BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(file))).Replace("-","")!="1BBB1DFE5E311F53C2AE3928493DD884CABC12F992C7414A9509B28BF1F729DF"){
                Toast("驱动文件校验失败，已取消");return;
            }
        }
        if(MessageBox.Show(this,"将使用 Windows 安装随附的 WCH 驱动，可能需要管理员确认。继续吗？","安装 CH341 驱动",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        var p=new Process();
        p.StartInfo=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"pnputil.exe"),"/add-driver \""+file+"\" /install"){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
        p.EnableRaisingEvents=true;
        p.Exited+=delegate{Dispatcher.BeginInvoke(new Action(()=>{Toast(p.ExitCode==0?"安装命令已执行，重新检查设备":"安装未完成，请检查设备管理器");dev.Refresh=true;p.Dispose();}));};
        p.Start();
    }
    void OpenPath(string path){Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}
    void Devices(){
        T("设备与接入",348,112,19,Ink,true);
        deviceText=T("",350,157,14,Accent,true,654);
        var ports=Put(new ComboBox{Width=180,Height=33,VerticalContentAlignment=VerticalAlignment.Center,FontSize=14},350,193);
        ports.Items.Add("自动识别 CH341A");
        foreach(string s in dev.Ports)ports.Items.Add(s);
        if(!String.IsNullOrEmpty(opt.Port)&&!ports.Items.Contains(opt.Port))ports.Items.Add(opt.Port);
        ports.SelectedIndex=String.IsNullOrEmpty(opt.Port)?0:ports.Items.IndexOf(opt.Port);
        Btn("应用端口",544,192,99,34,()=>{opt.Port=ports.SelectedIndex<=0?"":ports.SelectedItem.ToString();dev.Prefer=opt.Port;dev.Refresh=true;Changed("设备选择已更新");});
        Btn("重新检测",654,192,99,34,()=>{dev.Refresh=true;Toast("正在重新检测设备");var dt=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};dt.Tick+=delegate{dt.Stop();if(page==2)Navigate(2);};dt.Start();});
        Btn("检查驱动",764,192,99,34,()=>Driver());
        Btn("设备管理器",874,192,127,34,()=>OpenPath(Path.Combine(Environment.SystemDirectory,"devmgmt.msc")));
        T("设备自检",350,252,14,Ink,true);
        Btn("红灯",468,244,84,34,()=>TryLight("red"));
        Btn("黄灯",562,244,84,34,()=>TryLight("yellow"));
        Btn("绿灯",656,244,84,34,()=>TryLight("green"));
        Btn("蜂鸣一次",750,244,112,34,()=>{
            if(!dev.Ready||opt.Quiet(Device.Now)||engine.Locked){Toast("设备未连接或处于勿扰状态");return;}
            if(MessageBox.Show(this,"将让实物蜂鸣器短鸣一次。继续吗？","蜂鸣自检",MessageBoxButton.YesNo)==MessageBoxResult.Yes)dev.Beep(opt.Pulse);
        });
        Rect(350,298,658,1,Line,0);
        T("快捷键",350,322,15,Ink,true);
        var k1=Field(541,316,42,opt.LightKey-111);var k2=Field(750,316,42,opt.SoundKey-111);
        T("灯控  Ctrl+Alt+F",436,324,13,Fg);T("静音  Ctrl+Alt+F",641,324,13,Fg);
        Btn("保存快捷键",839,315,160,34,()=>{
            try{
                int x=IntVal(k1,1,11),y=IntVal(k2,1,11);if(x==y)throw new ArgumentException();
                int a=opt.LightKey,b=opt.SoundKey;opt.LightKey=x+111;opt.SoundKey=y+111;Hotkeys();
                if(hotLight=="快捷键占用"||hotSound=="快捷键占用"){
                    opt.LightKey=a;opt.SoundKey=b;Hotkeys();Toast("快捷键已占用，已恢复原设置");return;
                }
                Changed("已注册 "+hotLight+" 和 "+hotSound);
            }catch{Toast("请输入不同的功能键序号，范围 1–11");}
        });
        T("更多 AI 客户端",350,379,16,Ink,true);
        T("Codex 和 DSH 自动读取本机任务。其他客户端需要启用相应的事件配置。",350,411,13,Fg);
        T("配置样例不会覆盖现有设置。收到事件后，运行概览会显示最近接入时间。",350,436,13,Fg);
        Btn("接入配置",350,471,137,34,()=>OpenPath(Path.Combine(Store.Home,"接入配置")));
        Btn("使用说明",499,471,137,34,()=>OpenPath(Path.Combine(Store.Root,"使用说明.txt")));
        Btn("导出设置",648,471,137,34,()=>Export());
        Btn("导入设置",797,471,137,34,()=>Import());
        T("本地处理   /   仅识别 CH341A   /   9600 8N1   /   AI 指示灯 "+LampRelease.Version,350,548,13,Fg);
    }
    void Export(){
        var box=new SaveFileDialog{Filter="JSON 文件|*.json",FileName="AI-Lamp.json"};
        if(box.ShowDialog(this)==true){File.WriteAllText(box.FileName,Store.Json(opt));Toast("已导出设置");}
    }
    void Import(){
        var box=new OpenFileDialog{Filter="JSON 文件|*.json"};
        if(box.ShowDialog(this)!=true)return;
        var data=Store.Read<Options>(box.FileName);
        if(data==null){Toast("无法读取此设置文件");return;}
        data.Validate();if(data.Port!=""&&!dev.Ports.Contains(data.Port))data.Port="";
        if(MessageBox.Show(this,"应用这份配置并替换当前提醒设置？","导入",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        foreach(var f in typeof(Options).GetFields())f.SetValue(opt,f.GetValue(data));
        engine.Flush();dev.Prefer=opt.Port;dev.Refresh=true;Hotkeys();Changed("配置已导入");Navigate(0);
    }
    void History(){
        T("本次运行记录",348,112,19,Ink,true);
        Btn("清空记录",883,108,118,33,()=>{engine.History.Clear();updated=0;});
        T("只保留最近 50 条状态变化。退出即清空，不记录对话、命令或工具输出。",350,160,13,Fg);
        var list=Put(new ListBox{Width=654,Height=366,BorderThickness=new Thickness(0),FontFamily=new FontFamily("Microsoft YaHei UI"),
            FontSize=14,Foreground=B(Ink),Background=B(White)},348,198);
        string cache="";
        bindings.Add(()=>{
            var marker=String.Join("\n",engine.History);if(marker==cache)return;cache=marker;
            list.Items.Clear();
            foreach(string line in engine.History)list.Items.Add(new ListBoxItem{Content=line,Padding=new Thickness(10,9,5,9)});
        });
    }
}
