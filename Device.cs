using System;
using System.Linq;
using System.IO.Ports;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Diagnostics;
using Microsoft.Win32;

// The values are the lamp's channel numbers. Channel 4 belongs to the buzzer.
public enum LampColor : byte { Off=0, Yellow=1, Green=2, Red=3 }

// Only the serial worker advances this clock. The UI observes the last
// successful write, including the dark half of a blink.
public sealed class LampOutput {
    readonly Action<byte,byte> write;
    string plan;
    long started,previous=-1;
    volatile LampColor shown;
    volatile int interval;
    public LampColor Shown { get { return shown; } }
    public int LastIntervalMs { get { return interval; } }
    public event Action Changed;
    public LampOutput(Action<byte,byte> writer){write=writer;}

    public static LampColor Resolve(string value,long elapsed){
        switch(value){
            case "working":return (elapsed/500)%2==0?LampColor.Yellow:LampColor.Off;
            case "error":return (elapsed/500)%2==0?LampColor.Red:LampColor.Off;
            case "waiting":case "yellow":return LampColor.Yellow;
            case "green":return LampColor.Green;
            case "red":return LampColor.Red;
            default:return LampColor.Off;
        }
    }
    void Publish(LampColor color){
        shown=color;
        var changed=Changed;
        if(changed!=null)changed();
    }
    public void Apply(string value,long ms){
        if(value!=plan){plan=value;started=ms;}
        var next=Resolve(value,ms-started);
        var from=shown;
        if(next==from)return;
        // Only switch the individual LEDs. All-off would also stop a buzzer pulse.
        if(from!=LampColor.Off)write((byte)from,0);
        if(next!=LampColor.Off)write((byte)next,1);
        interval=previous<0?0:(int)Math.Min(Int32.MaxValue,ms-previous);
        previous=ms;
        Publish(next);
    }
    public void Reset(){
        plan=null;previous=-1;interval=0;
        if(shown!=LampColor.Off)Publish(LampColor.Off);
    }
}

public class Device : IDisposable {
    public static long Now{get{return (DateTime.UtcNow.Ticks-621355968000000000L)/10000;}}
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
    static extern uint CM_Locate_DevNodeW(out uint node,string id,uint flags);
    public static string[] Detect(out bool attached){
        attached=false;
        const string key=@"USB\VID_1A86&PID_5523";
        var present=new HashSet<string>(SerialPort.GetPortNames(),StringComparer.OrdinalIgnoreCase);
        var result=new HashSet<string>();
        using(var usb=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+key)){
            if(usb!=null)foreach(var id in usb.GetSubKeyNames()){
                uint dev;
                if(CM_Locate_DevNodeW(out dev,key+@"\"+id,0)!=0)continue;
                attached=true;
                using(var sub=usb.OpenSubKey(id+@"\Device Parameters")){
                    string port=sub==null?null:sub.GetValue("PortName") as string;
                    if(port!=null&&present.Contains(port))result.Add(port);
                }
            }
        }
        return result.OrderBy(x=>x).ToArray();
    }
    public volatile string[] Ports=new string[0];
    public volatile string Port="",Problem="正在连接",Prefer="",Wanted="off";
    public readonly LampOutput Output;
    public Device(){Output=new LampOutput(Write);}
    public volatile bool Ready,Attached,Refresh=true,Paused;
    volatile bool stop;
    int pulse;
    Thread thread;
    SerialPort serial;
    long offAt,checkAt,retry;
    public void Start(){
        thread=new Thread(Loop){IsBackground=true,Name="AI Lamp serial"};
        thread.Start();
    }
    public void Beep(int ms){if(Ready)Interlocked.Exchange(ref pulse,ms);}
    public static byte[] Frame(byte op,byte val){return new byte[]{160,op,val,(byte)(160+op+val)};}
    void Write(byte op,byte val){serial.Write(Frame(op,val),0,4);}
    void Disconnect(){
        Ready=false;offAt=0;Interlocked.Exchange(ref pulse,0);
        Output.Reset();
        if(serial!=null){
            try{if(serial.IsOpen){Write(4,0);Write(0,0);Thread.Sleep(65);}}catch{}
            try{serial.Dispose();}catch{}
            serial=null;
        }
        Port="";
    }
    void Scan(long now){
        bool found;string[] available=Detect(out found);
        Ports=available;Attached=found;
        string prefer=Prefer;
        string next=!String.IsNullOrEmpty(prefer)?available.FirstOrDefault(p=>p==prefer):
            available.Length==1?available[0]:null;
        if(Ready && (next!=Port || !serial.IsOpen || Paused))Disconnect();
        if(Paused){Problem="已暂停连接";return;}
        if(next==null){
            Problem=!found?"未连接 CH341A":available.Length==0?"已检测设备，请检查驱动":
                !String.IsNullOrEmpty(prefer)?"未找到绑定串口":"多个设备，请选择端口";return;
        }
        if(Ready||now<retry)return;
        serial=new SerialPort(next,9600,Parity.None,8,StopBits.One);
        serial.WriteTimeout=250;
        serial.Open();
        Write(4,0);Write(0,0);Thread.Sleep(50);
        Output.Reset();Port=next;Problem="";Ready=true;
    }
    void Loop(){
        var clock=Stopwatch.StartNew();
        try{
            while(!stop){
                try{
                    long now=Now;
                    if(Ready){
                        if(offAt>0 && now>=offAt){Write(4,0);offAt=0;}
                        Output.Apply(Wanted,clock.ElapsedMilliseconds);
                        int duration=Interlocked.Exchange(ref pulse,0);
                        if(duration>0){Write(4,1);offAt=Now+duration;}
                    }
                    if((Refresh||now>=checkAt)&&offAt==0){
                        Refresh=false;checkAt=now+1800;Scan(now);
                    }
                }catch(Exception ex){
                    Disconnect();Problem=ex is UnauthorizedAccessException?"串口被占用或无权限":"连接异常，正在重试";
                    retry=Now+1750;checkAt=retry;
                }
                Thread.Sleep(10);
            }
        }finally{Disconnect();}
    }
    public void Dispose(){stop=true;if(thread!=null)thread.Join(2000);}
}
