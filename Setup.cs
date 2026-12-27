using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System.IO.Compression;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Web.Script.Serialization;

public static class Setup {
    static readonly string home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexLamp");
    static readonly string version=Path.Combine(home,"AI-Lamp-2");
    static readonly string exe=Path.Combine(version,"AILamp.exe");
    static readonly string old=Path.Combine(home,"CodexLamp.exe");
    static readonly string marker=Path.Combine(home,"ai-lamp-v2.json");
    static readonly string start=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"CodexLamp.lnk");
    static readonly string desk=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"AI 指示灯.lnk");
    static readonly string prefix=@"Local\CodexLamp-"+System.Security.Principal.WindowsIdentity.GetCurrent().User.Value+"-";
    static readonly string status=Path.Combine(home,"controller.json");
    static readonly string bridge=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),@"Documents\deepseek-harness\default-workspace\dsh-led-lamp\lib\shared-link.js");
    const string legacyBridge="A58BA3E853CF2A0E5726D209798CB4E003C85B5F8AC5A48960DB7300C69881AD";
    const string strictBridge="FFF5978E67302968B5FD6027DBFEC6B154B30FA5C4E0942C9659915AD7EBAF80";
    static readonly string stamp=DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
    static readonly string backup=Path.Combine(home,"backups",stamp);
    static bool quiet;
    static List<string> files=new List<string>();
    static void Log(string note){
        if(Directory.Exists(home))File.AppendAllText(Path.Combine(home,"installation.log"),DateTime.Now.ToString("s")+"   "+note+Environment.NewLine,Encoding.UTF8);
    }
    static void Extract(string dst){
        using(var pack=Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"))
        using(var zip=new ZipArchive(pack,ZipArchiveMode.Read)){
            foreach(var item in zip.Entries){
                if(String.IsNullOrEmpty(item.Name))continue;
                string file=Path.GetFullPath(Path.Combine(dst,item.FullName));
                if(!file.StartsWith(Path.GetFullPath(dst)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
                Directory.CreateDirectory(Path.GetDirectoryName(file));item.ExtractToFile(file,false);files.Add(item.FullName);
            }
        }
        foreach(var name in new[]{"AILamp.exe","AILampHook.exe","runtime\\node.exe","runtime\\reader.mjs","driver\\CH341SER.CAT"})
            if(!File.Exists(Path.Combine(dst,name)))throw new InvalidDataException(name);
    }
    static string Target(string file){
        if(!File.Exists(file))return "";
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        return (string)shell.CreateShortcut(file).TargetPath;
    }
    static void Link(string file,string target,bool auto){
        string current=Target(file);
        if(current!=""&&!String.Equals(current,exe,StringComparison.OrdinalIgnoreCase)&&!String.Equals(current,old,StringComparison.OrdinalIgnoreCase))
            throw new IOException("已有同名快捷方式，已保留原文件 "+file);
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic shortcut=shell.CreateShortcut(file);
        shortcut.TargetPath=target;
        shortcut.WorkingDirectory=Path.GetDirectoryName(target);
        shortcut.Arguments=auto&&target==exe?"--tray":"";
        shortcut.Description="AI 指示灯";
        shortcut.IconLocation=target+",0";
        shortcut.Save();
    }
    static Process Launch(string file,string arg){
        return Process.Start(new ProcessStartInfo(file,arg){WorkingDirectory=Path.GetDirectoryName(file),UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden});
    }
    static bool Stop(){
        var procs=Process.GetProcessesByName("AILamp").Concat(Process.GetProcessesByName("CodexLamp")).Where(p=>{
            try{var name=p.MainModule.FileName;return p.SessionId==Process.GetCurrentProcess().SessionId&&
              (String.Equals(name,exe,StringComparison.OrdinalIgnoreCase)||String.Equals(name,old,StringComparison.OrdinalIgnoreCase));}catch{return false;}
        }).ToArray();
        if(procs.Length==0)return false;
        using(var ev=EventWaitHandle.OpenExisting(prefix+"quit"))ev.Set();
        foreach(var p in procs)using(p){if(!p.WaitForExit(8500))throw new Exception("请退出原灯控后再运行安装程序");}
        return true;
    }
    static void Backup(){
        Directory.CreateDirectory(backup);
        foreach(var name in new[]{"settings.json","ai-options.json","ai-lamp-v2.json","installed.json","index.original.js","CodexLamp.exe","watch.py"}){
            var src=Path.Combine(home,name);if(File.Exists(src))File.Copy(src,Path.Combine(backup,name));
        }
        if(File.Exists(start))File.Copy(start,Path.Combine(backup,"start.lnk"));
        if(File.Exists(desk))File.Copy(desk,Path.Combine(backup,"desktop.lnk"));
    }
    static void RestoreLink(string link,string name){
        string save=Path.Combine(backup,name);
        if(File.Exists(save))File.Copy(save,link,true);
        else if(Target(link)==exe)File.Delete(link);
    }
    static string Hash(string file){
        using(var sha=System.Security.Cryptography.SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(file))).Replace("-","");
    }
    static void UpgradeBridge(){
        var meta=Path.Combine(home,"installed.json");
        var source=Path.Combine(version,"dsh","shared-link.js");
        if(!File.Exists(meta)||!File.Exists(bridge)||Hash(bridge)!=legacyBridge||Hash(source)!=strictBridge)return;
        var current=File.ReadAllText(meta);if(!current.Contains(legacyBridge))return;
        var prior=Path.Combine(backup,"shared-link.original.js");
        File.Copy(bridge,prior);
        try{
            File.Copy(source,bridge,true);
            File.WriteAllText(meta,current.Replace(legacyBridge,strictBridge));
            Log("Existing DSH fallback now selects CH341A only.");
        }catch{
            File.Copy(prior,bridge,true);
            File.Copy(Path.Combine(backup,"installed.json"),meta,true);
            throw;
        }
    }
    static void Install(){
        Directory.CreateDirectory(home);
        string stage=Path.Combine(home,"staging-"+stamp);
        if(Directory.Exists(version)&&!File.Exists(marker))throw new Exception("存在未识别的安装目录，已停止。");
        bool previous=File.Exists(marker)&&File.Exists(exe);
        if(File.Exists(start)&&Target(start)!=old&&Target(start)!=exe)throw new Exception("启动项名称冲突，原设置已保留。");
        if(File.Exists(desk)&&Target(desk)!=exe)throw new Exception("桌面已有其他同名快捷方式，原设置已保留。");
        Extract(stage);Backup();
        bool running=Stop(),replaced=false;
        string oldVersion=Path.Combine(backup,"previous");
        try{
            if(previous)Directory.Move(version,oldVersion);
            Directory.Move(stage,version);replaced=true;
            Link(start,exe,true);Link(desk,exe,false);
            var js=new JavaScriptSerializer();
            File.WriteAllText(marker,js.Serialize(new {version=LampRelease.Version,installed=stamp,files=files,legacy=File.Exists(old)}));
            using(var process=Launch(exe,"--tray")){
                for(int i=0;i<50;i++){
                    Thread.Sleep(240);
                    if(process.HasExited)throw new Exception("新版无法启动，正在恢复备份");
                    if(!File.Exists(status))continue;
                    try{
                        var s=js.Deserialize<Dictionary<string,object>>(File.ReadAllText(status));
                        if((string)s["version"]==LampRelease.Version && (bool)s["online"] && (string)s["logReader"]!="pending"){
                            Log("AI Lamp "+LampRelease.Version+" ready. Backup "+backup);
                            try{UpgradeBridge();}catch(Exception b){Log("DSH bridge unchanged: "+b.Message);}
                            return;
                        }
                    }catch{}
                }
                throw new Exception("未收到新版就绪状态，正在恢复原程序");
            }
        }catch{
            if(replaced){
                Stop();
                Directory.Move(version,Path.Combine(backup,"incomplete"));
            }
            if(Directory.Exists(oldVersion))Directory.Move(oldVersion,version);
            RestoreLink(start,"start.lnk");RestoreLink(desk,"desktop.lnk");
            if(File.Exists(Path.Combine(backup,"ai-lamp-v2.json")))File.Copy(Path.Combine(backup,"ai-lamp-v2.json"),marker,true);
            else if(File.Exists(marker))File.Delete(marker);
            if(running)Launch(previous?exe:old,previous?"--tray":"");
            throw;
        }
    }
    static void Restore(){
        if(!File.Exists(marker)||!File.Exists(exe))throw new Exception("没有找到已安装的 AI 指示灯。");
        Backup();Stop();
        if(Target(desk)==exe)File.Delete(desk);
        if(Target(start)==exe){
            if(File.Exists(old))Link(start,old,true);
            else File.Delete(start);
        }
        Directory.Move(version,Path.Combine(backup,"removed"));
        File.Delete(marker);
        if(File.Exists(old))Launch(old,"");
        Log("Removed AI Lamp. Backup "+backup);
    }
    [STAThread] public static int Main(string[] args){
        quiet=args.Contains("--quiet");
        try{
            if(args.Contains("--check")){
                string dst=Path.Combine(Directory.GetCurrentDirectory(),"verify-"+stamp);Extract(dst);return 0;
            }
            bool undo=args.Contains("--restore");
            if(!quiet){
                var message=undo?"停用 AI 指示灯，保留备份。如果之前安装过 CodexLamp，将恢复旧版。":"为当前用户安装 AI 指示灯，创建桌面快捷方式和登录启动项。已安装的设备驱动将保留。";
                if(MessageBox.Show(message,"AI 指示灯 "+LampRelease.Version,MessageBoxButtons.OKCancel)!=DialogResult.OK)return 1;
            }
            using(var mutex=new Mutex(false,prefix+"install")){
                if(!mutex.WaitOne(0))return 1;
                try{if(undo)Restore();else Install();}finally{mutex.ReleaseMutex();}
            }
            if(!quiet&&!undo)Launch(exe,"--open");
            return 0;
        }catch(Exception e){
            try{Log(e.ToString());}catch{}
            if(!quiet)MessageBox.Show(e.Message,"AI 指示灯");return 2;
        }
    }
}
