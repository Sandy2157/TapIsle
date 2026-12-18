using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TapIsle.Core;

namespace TapIsle
{
    // Optional Windows integration harness. No network listener, real key injection or power actions.
    internal static class RuleTests
    {
        static void Check(bool value,string reason) { if(!value)throw new Exception(reason); }
        static SmartRule Rule(string trigger,string target="")
        {
            return new SmartRule{ Label=trigger, Enabled=true, Trigger=trigger,Target=target,
                Actions={new HotkeyAction("notify","Sample")} };
        }
        static void Pump(int milliseconds)
        {
            var watch=Stopwatch.StartNew();
            do { Application.DoEvents();Thread.Sleep(10); } while(watch.ElapsedMilliseconds<milliseconds);
        }

        [STAThread]
        static int Main(string[] args)
        {
            if(args.Contains("--probe")){ Thread.Sleep(4100);return 0; }
            var folder=Path.Combine(Path.GetTempPath(),"TapIsle-QA-"+Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable("TAPISLE_DATA",folder);
            Environment.SetEnvironmentVariable("TAPISLE_RECEIVE",Path.Combine(folder,"incoming"));
            try
            {
                TestKeyChords();
                Run(args.Contains("--live"));
                return 0;
            }
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
            finally
            {
                if(Directory.Exists(folder) && Path.GetDirectoryName(folder)==Path.GetTempPath().TrimEnd('\\'))
                    Directory.Delete(folder,true);
            }
        }

        private static void Live(AppController app,Control ui)
        {
            var config=app.Settings;
            var probe=Path.Combine(AppPaths.DataDir,"Probe"+Guid.NewGuid().ToString("N")+".exe");
            File.Copy(Application.ExecutablePath,probe);
            var start=Rule("start",probe);
            var exit=Rule("exit",probe);
            var target=DateTime.Now.AddMinutes(1);
            if(target.Second>54)target=target.AddMinutes(1);
            var time=Rule("time",target.ToString("HH:mm",System.Globalization.CultureInfo.InvariantCulture));
            config.Rules.AddRange(new[]{start,exit,time});
            int began=0,ended=0,due=0;
            using(var engine=new RuleEngine(ui,app,(r,t)=>{
                if(r==start)began++;
                if(r==exit)ended++;
                if(r==time)due++;
                return Task.CompletedTask;
            },()=>{}))
            {
                engine.Configure();Pump(600);
                using(var child=Process.Start(new ProcessStartInfo(probe,"--probe"){CreateNoWindow=true,UseShellExecute=false}))
                {
                    Pump(7200);
                    Check(child.HasExited && child.ExitCode==0,"test process failed");
                    Check(began==1 && ended==1,"real process events "+began+" / "+ended);
                }
                Console.WriteLine("PASS actual process start and exit once each");
                var watch=Stopwatch.StartNew();
                while(due==0 && watch.ElapsedMilliseconds<65000)Pump(100);
                Pump(250);
                Check(due==1,"real clock event");
                Console.WriteLine("PASS real scheduled event");
            }
            config.Rules.Clear();
        }

        private static void TestKeyChords()
        {
            Check(HotkeyParser.MatchesMessage("ctrl+alt+6", ('6'<<16)|3), "ctrl alt 6");
            Check(!HotkeyParser.MatchesMessage("ctrl+alt+2", ('6'<<16)|3), "stale registration");
            Check(!HotkeyParser.MatchesMessage("ctrl+alt+6", ('6'<<16)|2), "wrong modifiers");
            foreach (string key in new[]{"←","↑","→","↓","ArrowDown","PageDown","PrintScreen","NumPad6","Win","BrowserBack","BrowserForward","semicolon","F24"})
            {
                Check(HotkeyParser.TryParse(key,out uint mods,out uint vk,out string error),key);
                Check(HotkeyParser.MatchesMessage(HotkeyParser.Format(mods,vk),vk<<16),"roundtrip "+key);
            }
            var arrow=NativeMethods.ComboEvents("alt＋←");
            Check(arrow.Length==4 && arrow[1].Data.Key==0x25 && arrow[1].Data.Flags==1 && arrow[2].Data.Flags==3,"extended arrow");
            var task=NativeMethods.ComboEvents("ctrl+shift+esc");
            Check(task.Select(k=>(int)k.Data.Key).SequenceEqual(new[]{17,16,27,27,16,17}),"task manager chord");
            Check(task.Select(k=>(int)k.Data.Flags).SequenceEqual(new[]{0,0,0,2,2,2}),"release order");
            Check(System.Runtime.InteropServices.Marshal.SizeOf(typeof(NativeMethods.KeyInput))==(IntPtr.Size==8?40:28),"native input size");
            int alt=0;
            NativeMethods.WaitForTriggerRelease('6',CancellationToken.None,vk=>vk==18 && ++alt<3).GetAwaiter().GetResult();
            Check(alt==3,"must wait for physical alt");
            Console.WriteLine("PASS trigger release, stale hotkey, Ctrl+Shift+Esc, navigation and special keys");
        }

        private static void TestPointer()
        {
            var recorded=new System.Collections.Concurrent.ConcurrentQueue<string>();
            var p=new PointerInput((flags,x,y,data,up)=>recorded.Enqueue($"{flags}/{x}/{y}/{data}/{up}"));
            using(p)
            {
                p.Apply("invalid");
                p.Apply("move",2000,-31);
                p.Apply("scroll",-1,2);
                p.Apply("left");p.Apply("right");p.Apply("middle");
                p.Apply("down");p.Apply("down");p.Apply("hold");p.Apply("up");
                Check(string.Join(",",recorded)=="1/512/-31/0/0,2048/0/0/240/0,4096/0/0/-120/0,2/0/0/0/4,8/0/0/0/16,32/0/0/0/64,2/0/0/0/0,4/0/0/0/0","pointer commands");
                p.Apply("down");
                Check(SpinWait.SpinUntil(()=>recorded.Count==10,2600) && recorded.Last()=="4/0/0/0/0","drag timeout");
                p.Apply("down");
            }
            p.Apply("move",1,1);
            Check(recorded.Count==12 && recorded.Last()=="4/0/0/0/0","disconnect release");
            var guest=WebSessions.Create(false);
            var verified=WebSessions.Create(true);
            Check(WebSessions.IsValid(guest) && !WebSessions.IsValid(guest,true) &&
                WebSessions.IsValid(verified,true),"pointer requires code-verified web session");
            WebSessions.Clear();
            Check(!WebSessions.IsValid(verified,true),"revoked web session");
            var timing=new PointerInput.GlideTiming();
            double delay=0;
            for(int i=0;i<60;i++)delay=timing.Deadline(i*8,10000+i*8)-i*8;
            Check(delay>=15 && delay<18,"short window for stable input");
            double arrival=0;
            for(int i=60;i<100;i++){
                arrival=Math.Max(arrival,i*8+(i%10==0?28:0));
                delay=timing.Deadline(arrival,10000+i*8)-arrival;
                Check(delay>=8 && delay<=48.01,"bounded jitter response");
            }
            Check(delay>=35,"more headroom after late frames");
            Check(timing.Deadline(940,10940)==963 && timing.Deadline(948,0)==971,
                "restart after idle and unstamped client");
            double latest=0;
            for(int i=0;i<120;i++){
                latest=Math.Max(latest,1000+i*8+(i%14==0?56:0));
                delay=timing.Deadline(latest,12000+i*8)-latest;
                Check(delay>=12 && delay<=72.01,"severe jitter bounded");
            }
            Check(delay>48,"cover repeated long stalls");
            foreach (var ms in new[]{25,33,40,50}) {
                timing.Reset();
                for(int i=0;i<15;i++)delay=timing.Deadline(i*ms,14000+i*ms)-i*ms;
                Check(delay>=ms && delay<=ms+7,"tablet cadence "+ms);
            }
            Check(ReceivedFolder.ShouldReveal("A",0) &&
                !ReceivedFolder.ShouldReveal("a",System.Diagnostics.Stopwatch.Frequency) &&
                ReceivedFolder.ShouldReveal("B",System.Diagnostics.Stopwatch.Frequency) &&
                ReceivedFolder.ShouldReveal("B",5*System.Diagnostics.Stopwatch.Frequency),"folder reveal debounce");
            Console.WriteLine("PASS paired web permission, revocation, extended jitter");
            Console.WriteLine("PASS adaptive timing, late bursts, idle and legacy clients");
            int mx=0,my=0,horizontal=0,vertical=0,samples=0;
            using(var smooth=new PointerInput((flags,x,y,data,up)=>{
                if(flags==1){Interlocked.Add(ref mx,x);Interlocked.Add(ref my,y);Interlocked.Increment(ref samples);}
                if(flags==0x800)Interlocked.Add(ref vertical,data);
                if(flags==0x1000)Interlocked.Add(ref horizontal,data);
            }))
            {
                smooth.Apply("glide",91,-73);
                smooth.Apply("wheel",23,-81);
                Check(SpinWait.SpinUntil(()=>mx==91 && my==-73 && horizontal==23 && vertical==-81,800)
                    && samples>1,"smooth movement preserves distance and wheel fractions");
                smooth.Apply("glide",5,13);smooth.Apply("down");
                Check(mx==96 && my==-60,"movement before drag");
                smooth.Apply("glide",-5,-13);smooth.Apply("up");
                Check(mx==91 && my==-73,"movement before release");
                for(int i=0;i<25;i++)smooth.Apply("glide",4,-3,5000+i*8);
                Check(SpinWait.SpinUntil(()=>mx==191 && my==-148,500),"timestamp burst preserves distance");
                smooth.Apply("glide",-100,75,200);
                Check(SpinWait.SpinUntil(()=>mx==91 && my==-73,500),"sample clock reset");
                Console.WriteLine("PASS smooth pointer, fine scroll, click ordering and drag release");
            }
            Console.WriteLine("PASS pointer limits, click pairs, wheel, drag timeout and disconnect");
        }

        static void Run(bool live)
        {
            TestPointer();
            UiText.Configure("en");
            Check(RuleCatalog.Triggers.Concat(RuleCatalog.Fields).All(o=>o.Cost>=1 && o.Cost<=3),"resource tiers");
            var config=new AppSettings(); config.Normalize();
            Check(Path.GetFullPath(AppPaths.DataDir)==Environment.GetEnvironmentVariable("TAPISLE_DATA"),"test directory");
            File.WriteAllText(Path.Combine(AppPaths.DataDir,"settings.json"),"{\"Language\":\"en\"}");
            config=AppSettings.Load();
            Check(config.Rules.Count==0 && !config.RulesPaused && config.Hotkeys.Single().Protected,"legacy settings");
            var g=config.Groups.First();
            var a=Rule("launch");
            a.Conditions.Add(new RuleCondition{Kind="time",Op="in",Value="22:00",End="06:00"});
            a.Conditions.Add(new RuleCondition{Kind="group",Op="yes",Value=g.Id});
            config.Rules.Add(a);
            Check(config.TrySave(),"write rules");
            var reloaded=AppSettings.Load();
            Check(reloaded.Rules.Count==1 && reloaded.Rules[0].Conditions.Count==2 &&
                reloaded.Rules[0].Actions[0].Arg=="Sample" && reloaded.Rules[0].Id==a.Id,"read rules");
            using(var app=new AppController(config))
            using(var ui=new Control())
            {
                var handle=ui.Handle;
                var midnight=new DateTime(2026,12,19,0,0,0);
                var now=new RuleFacts(app,midnight);
                Check(now.Match(a) && new RuleFacts(app,midnight.AddHours(6)).Match(a) &&
                    !new RuleFacts(app,midnight.AddHours(12)).Match(a),"midnight range");
                g.Enabled=false;
                Check(!now.Match(a),"all");
                a.Any=true; Check(now.Match(a),"any");
                a.Any=false;g.Enabled=true;
                Check(RuleCatalog.Validate(a,config)==null,"valid");
                Check(!now.Test(new RuleCondition{Kind="group",Op="no",Value="missing"}),"unknown is not false");
                Check(RuleCatalog.Validate(Rule("time","25:00"),config)!=null,"bad time");
                foreach(var input in new[]{"9","09","900","0900","9:00","09:00","9：0"," ０９ ： ００ "})
                    Check(RuleCatalog.FormatTime(input)=="09:00","time input "+input);
                Check(RuleCatalog.FormatTime("9：5")=="09:05","single digit minutes");
                foreach(var input in new[]{"","24:00","11:60","9:","1:2:3","-1:00","1 00","09:001"})
                    Check(!RuleCatalog.TimeMinutes(input).HasValue,"invalid time "+input);
                var range=new RuleCondition{Kind="time",Op="out",Value="22：0",End="6:00"};
                Check(!now.Test(range) && !new RuleFacts(app,midnight.AddHours(6)).Test(range)
                    && new RuleFacts(app,midnight.AddHours(7)).Test(range),"overnight outside");
                Check(RuleFacts.TransientWindow("app","#32768",0,0) &&
                    RuleFacts.TransientWindow("app","MainWindow",0,4) &&
                    RuleFacts.TransientWindow("explorer","Shell_TrayWnd",0,0) &&
                    RuleFacts.TransientWindow("ShellExperienceHost","Windows.UI.Core.CoreWindow",0,0) &&
                    RuleFacts.TransientWindow("app","Toast",0x08000000,0) &&
                    RuleFacts.TransientWindow("app","Popup",0x80,0),"menu, tray and notification windows");
                Check(!RuleFacts.TransientWindow("explorer","CabinetWClass",0,0) &&
                    !RuleFacts.TransientWindow("app","#32770",0,0) &&
                    !RuleFacts.TransientWindow("app","Game",0,0),"normal focus");
                Console.WriteLine("PASS time formats, overnight exclusions and transient focus filters");
                Check(RuleCatalog.Validate(Rule("focus",""),config)!=null,"missing process");
                Check(RuleCatalog.Validate(Rule("groupOff","missing"),config)!=null,"missing group");
                Check(RuleCatalog.Validate(Rule("high","101"),config)!=null,"bad percent");
                var schedule=Rule("time","9:30");schedule.Days=62;
                Check(RuleEngine.Next(schedule,midnight)==midnight.AddDays(2).AddMinutes(570),"skip weekend");
                Check(RuleEngine.Next(schedule,midnight.AddDays(2).AddMinutes(570))==midnight.AddDays(3).AddMinutes(570),"next weekday");
                var low=Rule("low","20");
                Check(RuleEngine.Crosses(low,21,20) && !RuleEngine.Crosses(low,20,19) && !RuleEngine.Crosses(low,10,22),"threshold");
                Check(RuleEngine.Crosses(Rule("high","66"),60,70),"rising");
                Check(now.Test(new RuleCondition{Kind="running",Value=Process.GetCurrentProcess().ProcessName+".exe",Op="yes"}),"process snapshot");
                Check(now.Test(new RuleCondition{Kind="memory",Op="in",Value="0",End="100"}),"memory");
                Check(now.Test(new RuleCondition{Kind="uptime",Op="ge",Value="0"}),"uptime");
                Console.WriteLine("PASS settings, masks, ranges, process snapshot, memory, thresholds and missing targets");

                int hits=0;CancellationToken pending=default(CancellationToken);
                using(var engine=new RuleEngine(ui,app,(r,ct)=>{
                    hits++;pending=ct;
                    return r.Trigger=="unlock"?Task.Delay(3000,ct):Task.CompletedTask;
                },()=>{}))
                {
                    engine.Configure(true);Pump(100);
                    // Replace clock-dependent launch conditions with an unconditional test.
                    a.Conditions.Clear();engine.Forget(a.Id);hits=0;
                    engine.Configure(true);Pump(100);
                    Check(hits==1,"startup once");
                    engine.Signal("launch");
                    Check(hits==1,"cooldown");
                    engine.Configure();Pump(50);
                    Check(hits==1,"no launch on edit");
                    config.Rules.Clear();
                    for(int i=0;i<100;i++)config.Rules.Add(Rule("start","TapIsle.RuleTests.exe"));
                    engine.Configure();Pump(200);
                    Check(engine.ListenerCount==1 && hits==1,"shared process scan and no initial hit");
                    foreach(var r in config.Rules)r.Enabled=false;
                    engine.Configure();
                    Check(engine.ListenerCount==0 && engine.ActiveCount==0,"off idle");
                    config.Rules.Clear();
                    var groupRule=Rule("groupOff",g.Id);
                    config.Rules.Add(groupRule);
                    config.Rules.Add(Rule("unlock"));
                    engine.Configure();g.Enabled=false;engine.GroupsChanged();engine.GroupsChanged();Pump(80);
                    Check(hits==2,"single group edge");
                    engine.Signal("unlock");engine.Signal("unlock");
                    Check(hits==3 && !pending.IsCancellationRequested,"no reentry");
                    config.RulesPaused=true;engine.Configure();Pump(120);
                    Check(pending.IsCancellationRequested && engine.ListenerCount==0,"cancel during delay");
                    engine.Signal("unlock");Check(hits==3,"pause");
                    Console.WriteLine("PASS shared listener, pause, startup, cooldown, group changes and cancellation");
                }
                config.Rules.Clear();config.RulesPaused=false;
                using(var engine=new RuleEngine(ui,app,(r,ct)=>Task.CompletedTask,()=>{}))
                {
                    foreach(var t in RuleCatalog.Triggers)
                    {
                        string arg=t.Input=="app"?"TapIsle.RuleTests":t.Input=="time"?"15:00":t.Input=="%"?"50":t.Input=="group"?g.Id:"";
                        config.Rules.Add(Rule(t.Key,arg));
                    }
                    engine.Configure();Pump(350);
                    Check(engine.ActiveCount==RuleCatalog.Triggers.Length && engine.ListenerCount>0,"event sources");
                    Console.WriteLine("PASS configured {0} triggers, {1} subscriptions, warning: {2}",engine.ActiveCount,engine.ListenerCount,engine.Warning??"none");
                    config.Rules.Clear();engine.Configure();Check(engine.ListenerCount==0,"detached");
                }
                // Simulate an indirect loop after the normal cooldown has expired.
                config.Rules.Clear();config.RulesPaused=false;
                var other=new HotkeyGroup();config.Groups.Add(other);
                var off=Rule("groupOff",g.Id);off.Cooldown=1;
                var on=Rule("groupOff",other.Id);
                g.Enabled=true;other.Enabled=true;hits=0;
                config.Rules.AddRange(new[]{off,on});
                RuleEngine cascade=null;
                cascade=new RuleEngine(ui,app,async (r,ct)=>{
                    hits++;
                    if(r==off) { other.Enabled=false;cascade.GroupsChanged(); }
                    else
                    {
                        g.Enabled=true;cascade.GroupsChanged();
                        await Task.Delay(1150,ct);
                        g.Enabled=false;cascade.GroupsChanged();
                    }
                },()=>{});
                using(cascade)
                {
                    cascade.Configure();g.Enabled=false;cascade.GroupsChanged();Pump(1500);
                    Check(hits==2 && cascade.Status(off).Contains("guard"),"indirect group cycle");
                    Console.WriteLine("PASS indirect delayed rule loop intercepted");
                }
                config.Rules.Clear();
                if(live)Live(app,ui);
            }
        }
    }
}
