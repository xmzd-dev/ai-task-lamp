using System;
using System.Linq;
class Validate {
    static int count;
    static TaskInfo A(int app,string key,string phase,long t=0){return new TaskInfo{app=app,key=key,session=key,phase=phase,at=t};}
    static void Check(bool b,string name){if(!b)throw new Exception(name);count++;}
    static void CheckOutput(){
        foreach(var phase in new[]{"working","error"}){
            int writes=0,changes=0;
            byte expected=(byte)(phase=="working"?1:3);
            var output=new LampOutput((op,val)=>{
                Check(op==expected && val==(writes%2==0?1:0),"alternating explicit LED commands");
                writes++;
            });
            output.Changed+=()=>{
                changes++;
                Check(writes==changes,"notification must follow successful write");
                Check((byte)output.Shown==(writes%2==0?0:expected),"UI mirrors channel");
            };
            // Start off the whole second; simulated worker wakeups vary by 1-31 ms.
            const long start=17389;
            for(int ms=0;ms<60000;ms+=1+(ms*13+7)%31){
                output.Apply(phase,start+ms);
                Check(changes==ms/500+1,"no repeated command, drift or missed change");
                if(changes>1)Check(Math.Abs(output.LastIntervalMs-500)<=31,"blink cadence");
            }
            Check(writes==120,"one minute of blinking");
        }
        var frames=new System.Collections.Generic.List<string>();
        var led=new LampOutput((op,val)=>frames.Add(BitConverter.ToString(Device.Frame(op,val))));
        led.Apply("working",872);led.Apply("working",1371);
        Check(frames.Count==1 && led.Shown==LampColor.Yellow,"bright immediately");
        led.Apply("working",1372);
        Check(led.Shown==LampColor.Off && led.LastIntervalMs==500,"dark half");
        led.Apply("waiting",1373);led.Apply("waiting",3910);led.Apply("yellow",4180);
        Check(frames.Count==3 && led.Shown==LampColor.Yellow,"waiting remains steady");
        led.Apply("green",4330);led.Apply("green",4500);led.Apply("off",4830);
        Check(String.Join(",",frames)=="A0-01-01-A2,A0-01-00-A1,A0-01-01-A2,A0-01-00-A1,A0-02-01-A3,A0-02-00-A2","protocol transitions");
        led.Apply("working",4900);led.Reset();
        Check(led.Shown==LampColor.Off,"disconnect");
        led.Apply("working",5600);Check(led.Shown==LampColor.Yellow,"reconnect restarts bright");
        led.Apply("working",9200);Check(led.Shown==LampColor.Off && frames.Count==9,"skip missed edges without burst");
        int notifications=0;
        var failing=new LampOutput((op,val)=>{throw new TimeoutException();});
        failing.Changed+=()=>notifications++;
        try{failing.Apply("working",100);}catch(TimeoutException){}
        Check(failing.Shown==LampColor.Off && notifications==0,"failed write cannot light preview");
    }
    public static void Main(){
        CheckOutput();
        var none=new TaskInfo[0];
        foreach(int sec in new[]{3,6,10})foreach(string phase in new[]{"waiting","working","error","off"}){
            var e=new Engine(new Options{Seconds=sec});
            var active=phase=="off"?none:new[]{A(0,"A",phase)};
            var cue=new[]{A(1,"B","done",100)};
            e.Update(active,cue,100);
            Check(e.Sound(100,true),"one");
            for(int i=0;i<sec*1000;i+=25){
                e.Tick(i+100);
                Check(e.Display==(i%1000<500||phase=="off"?"green":phase=="error"?"red":"yellow"),"phase "+phase+i);
                Check(!e.Sound(i+100,true),"unexpected audio");
            }
            e.Update(active,cue,sec*1000+100);Check(e.Display==phase,"restore");
            Check(e.Sound(sec*1000+100,true)==(phase=="error"),"resume alarm");
        }
        var o=new Options();var r=new Engine(o);
        r.Update(new[]{A(0,"main","working")},new[]{A(0,"A","done",1)},1);
        Check(r.Sound(1,true),"A");
        r.Update(new[]{A(1,"B","waiting")},none,600);Check(r.Display=="yellow","change");
        r.Update(new[]{A(2,"C","error")},none,800);Check(r.Display=="red","error instead");
        r.Update(none,new[]{A(1,"B","done",4001)},4001);
        Check(r.Sound(4001,true)&&r.Until==10001&&r.Display=="green","extend");
        r.Tick(10000);Check(r.Display=="green","deadline");r.Tick(10001);Check(r.Display=="off","deadline 2");
        r.Update(none,new[]{A(1,"1","done",12000),A(1,"2","done",12000),A(0,"3","done",12000)},12000);
        Check(r.Sound(12000,true)&&!r.Sound(12300,true)&&r.Sound(12440,true)&&r.Sound(12880,true)&&!r.Sound(14000,true),"pulse spacing");
        o.Muted[1]=true;r.Update(none,new[]{A(1,"4","done",17000)},17000);Check(!r.Sound(17000,true)&&r.Display=="green","mute");
        o.Enabled[1]=false;r.Flush();r.Update(none,new[]{A(1,"5","done",18000)},18000);Check(r.Display=="off","off");
        o.Enabled[1]=true;o.Muted[1]=false;
        r.Update(new[]{A(0,"1","working")},none,19000);r.Update(none,none,20000);Check(r.Display=="off","missing is not done");
        r.Update(new[]{A(1,"1","waiting"),A(0,"2","error")},none,21000);Check(r.Display=="waiting","priority");
        r.Update(new[]{A(0,"2","error")},none,22000);Check(r.Sound(22000,true)&&r.Sound(24000,true)&&r.Sound(26000,true)&&!r.Sound(28000,true),"alarm cap");
        r.Update(none,new[]{A(0,"6","done",30000)},30000);o.Dark=true;r.Tick(30500);Check(r.Display=="off"&&!r.Sound(31000,true),"dark");
        bool attached;
        Console.WriteLine("{0} timing / routing assertions, matching ports (not opened): {1}",count,String.Join(",",Device.Detect(out attached)));
    }
}
