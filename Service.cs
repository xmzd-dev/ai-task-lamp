using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.Web.Script.Serialization;

static class Store {
    public static readonly string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexLamp");
    public static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    public static readonly string Inbox=Path.Combine(Home,"events");
    public static readonly string Config=Path.Combine(Home,"ai-options.json");
    public static readonly string Status=Path.Combine(Home,"controller.json");
    public static readonly string DshFile=Path.Combine(Home,"dsh.json");
    public static readonly string DshMute=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),@".dsh\storages\dsh-led-lamp\state.json");
    public static string Json(object obj){return new JavaScriptSerializer().Serialize(obj);}
    public static T Read<T>(string file) where T:class {
        try{
            using(var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var sr=new StreamReader(f,Encoding.UTF8)){
                if(f.Length>131072)return null;
                return new JavaScriptSerializer().Deserialize<T>(sr.ReadToEnd());
            }
        }catch{return null;}
    }
    public static bool Save(string file,object data){
        try{
            string tmp=file+".new";
            File.WriteAllText(tmp,Json(data),new UTF8Encoding(false));
            if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);
            return true;
        }catch{return false;}
    }
    public static Options Get(){
        var o=Read<Options>(Config);
        if(o!=null){try{o.Validate();return o;}catch{}}
        o=new Options();
        var old=Read<Dictionary<string,object>>(Path.Combine(Home,"settings.json"));
        if(old!=null){
            if(old.ContainsKey("enabled"))o.Enabled[0]=object.Equals(old["enabled"],true);
            if(old.ContainsKey("muted"))o.Muted[0]=object.Equals(old["muted"],true);
        }
        return o;
    }
}
class Report {
    public string id {get;set;}
    public bool online {get;set;}
    public long at {get;set;}
    public bool muted {get;set;}
}
sealed class StreamReaderHost:IDisposable {
    readonly object gate=new object();
    Process child;
    long last,next;
    Snapshot current;
    readonly List<TaskInfo> events=new List<TaskInfo>();
    public Snapshot Poll(long now,List<TaskInfo> done){
        if(child!=null && (child.HasExited||now-System.Threading.Interlocked.Read(ref last)>30000))Dispose();
        if(child==null&&now>=next){
            try{
                next=now+5000;
                var dir=Path.Combine(Store.Root,"runtime");
                var p=new Process();
                p.StartInfo=new ProcessStartInfo(Path.Combine(dir,"node.exe"),"--no-warnings reader.mjs"){
                    WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
                    RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
                };
                p.StartInfo.EnvironmentVariables.Remove("NODE_OPTIONS");
                p.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e){
                    if(e.Data==null)return;
                    try{
                        var x=new JavaScriptSerializer().Deserialize<Snapshot>(e.Data);
                        lock(gate){
                            if(sender!=child)return;
                            System.Threading.Interlocked.Exchange(ref last,Device.Now);
                            if(x==null||x.error)return;
                            if(x.done!=null)events.AddRange(x.done);
                            current=x;
                        }
                    }catch{}
                };
                p.ErrorDataReceived+=delegate{};
                child=p;System.Threading.Interlocked.Exchange(ref last,now);
                p.Start();p.BeginOutputReadLine();p.BeginErrorReadLine();
            }catch{Dispose();}
        }
        lock(gate){
            done.AddRange(events);events.Clear();
            return current!=null&&now-current.at<6500?current:null;
        }
    }
    public void Dispose(){
        var p=child;lock(gate){child=null;current=null;events.Clear();}
        if(p!=null){try{if(!p.HasExited){p.Kill();p.WaitForExit(1200);}}catch{}p.Dispose();}
    }
}

public class Relay {
    public readonly long[] Last=new long[6];
    readonly Dictionary<string,TaskInfo> jobs=new Dictionary<string,TaskInfo>();
    readonly long start;
    public Relay(long start){this.start=start;}
    public void Accept(TaskInfo v,List<TaskInfo> done,long now){
        if(v==null||v.app<2||v.app>5||v.at<start||v.at>now+2000||now-v.at>30000||String.IsNullOrEmpty(v.session))return;
        var k=v.app+"/"+v.session;
        TaskInfo prior;jobs.TryGetValue(k,out prior);
        if(prior!=null&&v.at<prior.at)return;
        Last[v.app]=v.at;
        if(v.phase=="done"||v.phase=="offline"){
            jobs.Remove(k);
            if(v.phase=="done"&&prior!=null&&prior.phase!="error"){
                v.key=prior.key;v.duration=v.at-prior.duration;done.Add(v);
            }
        }else if(v.phase=="working"||v.phase=="waiting"||v.phase=="error"){
            v.duration=prior==null||prior.phase=="error"?v.at:prior.duration;
            v.key=v.duration.ToString();
            jobs[k]=v;
        }
    }
    public IEnumerable<TaskInfo> Poll(long now,List<TaskInfo> done){
        try{
            foreach(string file in Directory.EnumerateFiles(Store.Inbox,"*.json").OrderBy(f=>f).Take(100)){
                var name=Path.GetFileName(file);
                if(!System.Text.RegularExpressions.Regex.IsMatch(name,@"^\d{19}-[a-f0-9]{32}\.json$"))continue;
                var info=Store.Read<TaskInfo>(file);
                File.Delete(file);
                Accept(info,done,now);
            }
        }catch{}
        foreach(string key in jobs.Where(x=>now-x.Value.at>(x.Value.phase=="waiting"?1800000:1200000)).Select(x=>x.Key).ToList())jobs.Remove(key);
        return jobs.Values;
    }
    public static void Templates(){
        var docs=Path.Combine(Store.Home,"接入配置");Directory.CreateDirectory(docs);
        var exe=Path.Combine(Store.Root,"AILampHook.exe").Replace('\\','/');
        string[] keys={"","","PreInvocation Stop","BeforeAgent Notification AfterTool BeforeModel AfterAgent SessionEnd",
            "UserPromptSubmit PreToolUse PostToolUse PermissionRequest Notification Stop StopFailure SessionEnd Interrupt",
            "userPromptSubmitted notification postToolUse errorOccurred agentStop sessionEnd"};
        for(int a=2;a<6;a++){
            var d=new Dictionary<string,object>();
            foreach(string evt in keys[a].Split(' ')){
                string args=" "+a+" "+evt;
                var cmd=new {type="command",command="\""+exe+"\""+args,timeout=4};
                if(a==2)d[evt]=new[]{cmd};
                else if(a==5)d[evt]=new[]{new {type="command",powershell="& '"+exe.Replace("'","''")+"'"+args,timeoutSec=4}};
                else if(evt=="PreToolUse")d[evt]=new[]{new{matcher="AskUserQuestion",hooks=new[]{cmd}}};
                else d[evt]=new[]{new{hooks=new[]{cmd}}};
            }
            object envelope;
            if(a==2)envelope=new Dictionary<string,object>{{"ai-lamp",d}};
            else if(a==5)envelope=new{version=1,hooks=d};
            else envelope=new{hooks=d};
            Store.Save(Path.Combine(docs,Engine.Tags[a]+".sample.json"),envelope);
        }
    }
}
