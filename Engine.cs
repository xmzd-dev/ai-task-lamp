using System;
using System.Collections.Generic;
using System.Linq;

public class Options {
    public bool[] Enabled = {true,true,true,true,true,true};
    public bool[] Muted = {false,false,false,false,false,false};
    public bool Silence, Dark, Away, Schedule, LockQuiet=true, Notify=true;
    public int Seconds=6, Pulse=140, AlarmLimit=3, Mode=0, NightStart=22, NightEnd=8, MinSeconds=0;
    public int LightKey=120,SoundKey=121,CueMode=0;
    public long Snooze;
    public string Port="";
    public bool? LastDshMute=null;
    public void Validate(){
        if(Enabled==null || Enabled.Length!=6 || Muted==null || Muted.Length!=6)throw new ArgumentException();
        Seconds=Math.Max(1,Math.Min(120,Seconds));Pulse=Math.Max(60,Math.Min(300,Pulse));CueMode=Math.Max(0,Math.Min(2,CueMode));
        AlarmLimit=Math.Max(0,Math.Min(20,AlarmLimit));Mode=Math.Max(0,Math.Min(2,Mode));
        MinSeconds=Math.Max(0,Math.Min(60,MinSeconds));
        if(NightStart<0||NightStart>23||NightEnd<0||NightEnd>23||NightEnd==NightStart){NightStart=22;NightEnd=8;}
        if(LightKey<112||LightKey>122 || SoundKey<112||SoundKey>122||SoundKey==LightKey){LightKey=120;SoundKey=121;}
    }
    public bool Quiet(long now) {
        int h=DateTime.Now.Hour;
        return Dark || Silence || now<Snooze || (Schedule && (NightStart<NightEnd ?
            h>=NightStart && h<NightEnd : h>=NightStart || h<NightEnd));
    }
}
public class TaskInfo {
    public int app;
    public string session,key,phase;
    public long at,duration;
    public string Identity {get{return app+"/"+session+"/"+key;}}
}
public class Snapshot {
    public long at;
    public TaskInfo[] active,done;
    public bool[] exists;
    public int bad;
    public string log;
    public bool error;
}
public sealed class Engine {
    public static readonly string[] Names={"Codex","DeepSeek Harness","Antigravity","Gemini CLI","Claude Code","Copilot CLI"};
    public static readonly string[] Tags={"Codex","DSH","Antigravity","Gemini CLI","Claude Code","Copilot CLI"};
    public readonly Options Opt;
    public readonly List<string> History=new List<string>();
    public TaskInfo[] Tasks=new TaskInfo[0];
    public int[] Counts=new int[6];
    public string[] States=new string[6];
    public bool Locked, CodexLive, DshLive;
    public string State="off", Display="off", LastApp="", Owner="none";
    public int Completed, AlarmCount, LastSource=-1, GreenCount;
    public long Started,Until,LastDone;
    public bool Held, AlarmAck;
    public bool Mixed { get {return Until>0 && State!="off"&&Opt.CueMode==0;} }
    public string Group {get{return Until==0?State:!Mixed?"green":State=="error"?"green-red":"green-yellow";}}
    long nextSound,nextAlarm,waitAlarm;
    readonly Queue<int> queue=new Queue<int>();
    readonly Dictionary<string,long> seen=new Dictionary<string,long>();

    string alarmId="";
    public Engine(Options opt){Opt=opt;States=Enumerable.Repeat("off",6).ToArray();}
    public static string Caption(string state){
        switch(state){case "working":return "工作中";case "waiting":return "等待确认";case "error":return "执行出错";
            case "green":return "任务完成";case "green-yellow":return "绿黄交替";case "green-red":return "绿红交替";default:return "空闲";}
    }
    public void Note(string text){
        History.Insert(0,DateTime.Now.ToString("HH:mm:ss")+"     "+text);
        if(History.Count>50)History.RemoveAt(History.Count-1);
    }
    public bool Included(int a){
        if(a<0||a>=6||!Opt.Enabled[a])return false;
        if(Opt.Mode==1&&Opt.Enabled[0]&&CodexLive)return a==0;
        if(Opt.Mode==2&&Opt.Enabled[1]&&DshLive)return a==1;
        return true;
    }
    public bool Silent(int a,long now) {
        return !Included(a)||Opt.Quiet(now)||Opt.Muted[a]||(Locked&&Opt.LockQuiet);
    }
    static int Rank(string phase){return phase=="waiting"?3:phase=="error"?2:phase=="working"?1:0;}
    public void Update(IEnumerable<TaskInfo> list,IEnumerable<TaskInfo> done,long now){
        Tasks=list.Where(t=>t.app>=0&&t.app<6&&Rank(t.phase)>0).ToArray();
        var prev=States;
        States=Enumerable.Repeat("off",6).ToArray();Counts=new int[6];
        State="off";Owner="none";
        foreach(var t in Tasks){
            int a=t.app;Counts[a]++;
            if(Rank(t.phase)>Rank(States[a]))States[a]=t.phase;
            if(Included(a)&&Rank(t.phase)>Rank(State)){State=t.phase;Owner=Tags[a];}
        }
        for(int i=0;i<6;i++)if(prev[i]!=States[i] && States[i]!="off")Note(Tags[i]+"    "+Caption(States[i]));
        if(State!="off" && Held)ClearGreen();
        string key=String.Join("|",Tasks.Where(t=>t.phase=="error"&&Included(t.app)).Select(t=>t.Identity).OrderBy(x=>x));
        if(key!=alarmId){alarmId=key;AlarmAck=false;AlarmCount=0;nextAlarm=0;}
        foreach(string k in seen.Where(p=>now-p.Value>3600000).Select(p=>p.Key).ToList())seen.Remove(k);
        var batch=done.ToArray();
        for(int i=0;i<batch.Length;i++){
            var t=batch[i];
            if(t.app<0||t.app>=6||String.IsNullOrEmpty(t.key)||seen.ContainsKey(t.Identity))continue;
            seen[t.Identity]=now;
            if(!Included(t.app) || now-t.at>15000 || t.at-now>3000 || t.duration<Opt.MinSeconds*1000L)continue;
            bool last=State=="off";
            if(Opt.CueMode==1&&(!last||batch.Skip(i+1).Any(x=>Included(x.app)&&x.Identity!=t.Identity)))continue;
            {
                if(Opt.Dark || Locked&&Opt.LockQuiet)continue;
                if(Opt.Seconds<=0)continue;
                if(Until<=now)GreenCount=0;
                GreenCount++;Completed++;Started=LastDone=now;LastSource=t.app;LastApp=Tags[t.app];
                Held=Opt.Away&&last;Until=Held?long.MaxValue:now+1000L*Opt.Seconds;
                bool quiet=Silent(t.app,now);
                if(!quiet)queue.Enqueue(t.app);
                Note(LastApp+"    完成一项"+(quiet?" · 静音":"")+"    "+(last||Opt.CueMode==2?"绿灯":State=="error"?"绿红交替":"绿黄交替"));
                waitAlarm=now+Math.Max(1000L,Opt.Seconds*1000L);
            }
        }
        Tick(now);
    }
    public void Tick(long now){
        if(Opt.Dark || (Locked&&Opt.LockQuiet)){ClearGreen();queue.Clear();Display="off";return;}
        if(Until>0 && (now>=Until||!Included(LastSource)||Held&&!Opt.Away))ClearGreen();
        if(Until==0)Display=State;
        else if(!Mixed || ((now-Started)/500)%2==0)Display="green";
        else Display=State=="error"?"red":"yellow";
    }
    // Each completion enqueues exactly one pulse. Errors are suspended during a completion cue.
    public bool Sound(long now,bool ready){
        if(!ready || Opt.Quiet(now) || Locked&&Opt.LockQuiet){queue.Clear();return false;}
        if(now<nextSound)return false;
        while(queue.Count>0){
            int a=queue.Dequeue();if(Silent(a,now))continue;
            nextSound=now+Opt.Pulse+300;
            return true;
        }
        if(State!="error" || Until>0 || AlarmAck || now<nextAlarm || now<waitAlarm ||
           (Opt.AlarmLimit!=0&&AlarmCount>=Opt.AlarmLimit))return false;
        if(!Tasks.Any(t=>t.phase=="error"&&!Silent(t.app,now)))return false;
        nextAlarm=now+2000;AlarmCount++;nextSound=now+Opt.Pulse+300;
        return true;
    }
    public void ClearGreen(){Until=0;Held=false;GreenCount=0;}
    public void Acknowledge(){ClearGreen();AlarmAck=true;queue.Clear();}
    public void Flush(){ClearGreen();queue.Clear();waitAlarm=0;}
}
