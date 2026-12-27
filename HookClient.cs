using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

// Hook process never returns a permission decision or the client payload.
public static class HookClient {
    static string Key(string value) {
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-","").Substring(0,20);
    }
    static void Receive(string[] args){
        int a;
        if(args.Length<2||!int.TryParse(args[0],out a)||a<2||a>5)return;
        var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexLamp","events");
        if(!Directory.Exists(dir))return;
        Console.InputEncoding=new UTF8Encoding(false);
        var s=Hooks.Parse(new[]{"","","Antigravity","Gemini CLI","Claude Code","Copilot CLI"}[a],args[1],Console.In.ReadToEnd());
        if(s==null)return;
        var now=DateTime.UtcNow.Ticks;
        var row=new {app=a,session=Key(s.Session),at=(now-621355968000000000L)/10000,phase=s.Phase.ToString().ToLowerInvariant()};
        var dst=Path.Combine(dir,now.ToString("D19")+"-"+Guid.NewGuid().ToString("N"));
        File.WriteAllText(dst+".tmp",new JavaScriptSerializer().Serialize(row),new UTF8Encoding(false));
        File.Move(dst+".tmp",dst+".json");
    }
    public static void Main(string[] args){
        try{Receive(args);}catch{}
        Console.WriteLine("{}");
    }
}
