using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;
using static TapIsle.UiText;

namespace TapIsle.Core
{
    // Owned by the form's UI thread. Background callbacks post only, never touch controls or settings.
    internal sealed class RuleEngine : IDisposable
    {
        private readonly Control ui;
        private readonly AppController owner;
        private readonly Func<SmartRule,CancellationToken,Task> run;
        private readonly Action changed;
        private SmartRule[] active=new SmartRule[0];
        private readonly Dictionary<string,CancellationTokenSource> jobs=new Dictionary<string,CancellationTokenSource>();
        private readonly Dictionary<string,long> last=new Dictionary<string,long>();
        private readonly Dictionary<string,string> status=new Dictionary<string,string>();
        private readonly Dictionary<string,DateTime> fired=new Dictionary<string,DateTime>();
        private readonly Dictionary<string,Queue<long>> bursts=new Dictionary<string,Queue<long>>();
        // Carry causality through delayed group actions. A -> B -> A stops even after cooldown.
        private readonly AsyncLocal<string[]> chain=new AsyncLocal<string[]>();
        private readonly Stopwatch clock=Stopwatch.StartNew();
        private readonly List<Action> cleanup=new List<Action>();
        private Dictionary<string,bool> groups=new Dictionary<string,bool>();
        private HashSet<string> devices=new HashSet<string>();
        private HashSet<string> processes;
        private RuleFacts.Power power;
        private string foreground;
        private bool? wifi;
        private int displays;
        private Timer scheduled, networkDelay;
        private WinEvent callback;
        private int generation;
        private bool stopped;
        internal string Warning { get; private set; }
        internal int ListenerCount => cleanup.Count;
        internal int ActiveCount => active.Length;
        internal string Status(SmartRule rule) => status.TryGetValue(rule.Id,out var s) ? s : "";

        public RuleEngine(Control ui,AppController owner,Func<SmartRule,CancellationToken,Task> run,Action changed)
        {
            this.ui=ui;this.owner=owner;this.run=run;this.changed=changed;
        }

        private void Post(Action action)
        {
            int gen=generation;
            try
            {
                ui.BeginInvoke((Action)(()=>{
                    if (stopped || gen!=generation) return;
                    try { action(); } catch(Exception ex) { Report(ex); }
                }));
            }
            catch (InvalidOperationException) { }
        }
        private void Report(Exception ex)
        {
            Warning=T("部分监听不可用，查看日志","Some events unavailable. See log.");
            Log.Warn(T("智能规则监听失败 · ","Rule monitor failed · ")+ex.Message);
            changed();
        }
        private void Subscribe(Action attach,Action detach)
        {
            try { attach(); cleanup.Add(detach); } catch(Exception ex) { Report(ex); }
        }
        private Timer NewTimer(int interval, Action tick)
        {
            var timer=new Timer {Interval=interval};
            timer.Tick+=(s,e)=>{try{tick();}catch(Exception ex){Report(ex);}};
            cleanup.Add(()=>timer.Dispose());
            return timer;
        }
        private void ClearListeners()
        {
            generation++;
            foreach(var detach in cleanup) try {detach();} catch(Exception e) {Log.Warn(e.Message);}
            cleanup.Clear();
            scheduled=null;networkDelay=null;callback=null;processes=null;
        }
        private bool Wants(params string[] kinds) => active.Any(r=>kinds.Contains(r.Trigger));
        public void Configure(bool launch=false)
        {
            if (stopped) return;
            ClearListeners();
            Warning=null;
            var config=owner.Settings;
            active=config.RulesPaused ? new SmartRule[0] : config.Rules.Where(r=>r.Enabled && RuleCatalog.Validate(r,config)==null).ToArray();
            foreach(var job in jobs.ToArray()) if(!active.Any(r=>r.Id==job.Key)) job.Value.Cancel();
            if (active.Length==0) {bursts.Clear();changed();return;}
            groups=config.Groups.ToDictionary(g=>g.Id,g=>g.Enabled);
            devices=DeviceKeys();
            if (Wants("focus","blur"))
            {
                foreground=RuleFacts.Foreground();
                // Coalesce foreground churn from a tray click or dismissed toast.
                // No polling while idle. Read the actual window again after settling.
                Timer settle=null;
                settle=NewTimer(220,()=>{settle.Stop();FocusChanged();});
                callback=(h,e,w,o,c,t,ms)=>Post(()=>{settle.Stop();settle.Start();});
                var hook=SetWinEventHook(3,3,IntPtr.Zero,callback,0,0,0);
                if (hook!=IntPtr.Zero) cleanup.Add(()=>UnhookWinEvent(hook));
                else { Log.Warn(T("焦点事件不可用，使用低频检查","Focus hook unavailable. Using fallback.")); NewTimer(1200,FocusChanged).Start(); }
            }
            if (Wants("start","exit"))
            {
                var timer=NewTimer(3000,()=>ScanProcesses());
                ScanProcesses();
                timer.Start();
            }
            if (Wants("lock","unlock"))
                Subscribe(()=>SystemEvents.SessionSwitch+=Session,()=>SystemEvents.SessionSwitch-=Session);
            if (Wants("ac","dc","resume","low","high","time"))
            {
                power=RuleFacts.ReadPower();
                Subscribe(()=>SystemEvents.PowerModeChanged+=PowerChanged,()=>SystemEvents.PowerModeChanged-=PowerChanged);
                if (Wants("low","high")) NewTimer(60000,ReadPower).Start();
            }
            if (Wants("display"))
            {
                displays=Screen.AllScreens.Length;
                Subscribe(()=>SystemEvents.DisplaySettingsChanged+=DisplaysChanged,()=>SystemEvents.DisplaySettingsChanged-=DisplaysChanged);
            }
            if (Wants("network","wifi","noWifi"))
            {
                wifi=null;
                try { wifi=RuleFacts.Interfaces().Contains(NetworkInterfaceType.Wireless80211); } catch(Exception e){Report(e);}
                networkDelay=NewTimer(900,ReadNetwork);
                Subscribe(()=>NetworkChange.NetworkAddressChanged+=NetworkChanged,()=>NetworkChange.NetworkAddressChanged-=NetworkChanged);
            }
            if (Wants("time"))
            {
                scheduled=NewTimer(1000,()=>Schedule(true));
                Schedule(false);
                Subscribe(()=>SystemEvents.TimeChanged+=TimeChanged,()=>SystemEvents.TimeChanged-=TimeChanged);
            }
            changed();
            if (launch) Post(()=>Signal("launch"));
        }

        private void Session(object sender,SessionSwitchEventArgs e)
        {
            if (e.Reason==SessionSwitchReason.SessionLock) Post(()=>Signal("lock"));
            if (e.Reason==SessionSwitchReason.SessionUnlock) Post(()=>Signal("unlock"));
        }
        private void DisplaysChanged(object sender,EventArgs e) => Post(()=>{
            int count=Screen.AllScreens.Length;
            if(count==displays)return;
            displays=count;Signal("display");
        });
        private void NetworkChanged(object sender,EventArgs e) => Post(()=>{networkDelay?.Stop();networkDelay?.Start();});
        private void ReadNetwork()
        {
            networkDelay?.Stop();
            bool now=RuleFacts.Interfaces().Contains(NetworkInterfaceType.Wireless80211);
            bool? old=wifi;wifi=now;
            Signal("network");
            if(old.HasValue && old!=now) Signal(now?"wifi":"noWifi");
        }
        private void PowerChanged(object sender,PowerModeChangedEventArgs e) => Post(()=>{
            if(e.Mode==PowerModes.Resume) { Signal("resume"); Schedule(true); }
            if(e.Mode!=PowerModes.Suspend) ReadPower();
        });
        private void ReadPower()
        {
            var old=power;
            power=RuleFacts.ReadPower();
            if (old.OnLine.HasValue && power.OnLine.HasValue && old.OnLine!=power.OnLine)
                Signal(power.OnLine.Value?"ac":"dc");
            if (old.Level.HasValue && power.Level.HasValue && old.Level!=power.Level)
                Dispatch(r=>Crosses(r,old.Level.Value,power.Level.Value),new RuleFacts(owner,DateTime.Now));
        }
        internal static bool Crosses(SmartRule r,int before,int after)
        {
            int n;
            if(!int.TryParse(r.Target,out n))return false;
            return r.Trigger=="low" ? before>n && after<=n : r.Trigger=="high" && before<n && after>=n;
        }
        private void TimeChanged(object sender,EventArgs e) => Post(()=>Schedule(true));
        internal static DateTime Next(SmartRule r,DateTime now)
        {
            var time=now.Date.AddMinutes(RuleCatalog.Number(r.Target,"time").Value);
            while(time<=now || (r.Days & (1<<(int)time.DayOfWeek))==0) time=time.AddDays(1);
            return time;
        }
        private void Schedule(bool due)
        {
            if(scheduled==null)return;
            scheduled.Stop();
            var now=DateTime.Now;
            var timed=active.Where(r=>r.Trigger=="time").ToArray();
            var next=timed.Min(r=>Next(r,now));
            scheduled.Interval=Math.Max(200,(int)Math.Ceiling((next-now).TotalMilliseconds));
            scheduled.Start();
            if (!due) return;
            Dispatch(r=>{
                if (r.Trigger!="time" || (r.Days & (1<<(int)now.DayOfWeek))==0 ||
                    RuleCatalog.Number(r.Target,"time")!=now.Hour*60+now.Minute) return false;
                DateTime minute=now.Date.AddMinutes(now.Hour*60+now.Minute);
                if(fired.TryGetValue(r.Id,out var previous) && previous==minute)return false;
                fired[r.Id]=minute;
                return true;
            },new RuleFacts(owner,now));
        }
        private void FocusChanged()
        {
            string now=RuleFacts.Foreground();
            if(now==null || string.Equals(foreground,now,StringComparison.OrdinalIgnoreCase))return;
            string old=foreground;foreground=now;
            var facts=new RuleFacts(owner,DateTime.Now){Front=now};
            Dispatch(r=>(r.Trigger=="blur" || r.Trigger=="focus") &&
                string.Equals(RuleCatalog.ProcessKey(r.Target),r.Trigger=="blur"?old:now,StringComparison.OrdinalIgnoreCase),facts);
        }
        private int scanning=-1;
        private async void ScanProcesses()
        {
            int gen=generation;
            if(scanning==gen)return;
            scanning=gen;
            try
            {
                var names=await Task.Run(()=>RuleFacts.Snapshot());
                if (gen!=generation || stopped)return;
                if(names==null)
                {
                    if(Warning==null) Report(new InvalidOperationException(T("无法读取进程列表","Cannot read processes")));
                    return;
                }
                var old=processes;processes=names;
                if(old==null || old.SetEquals(names))return;
                Dispatch(r=>{
                    if(r.Trigger!="start" && r.Trigger!="exit")return false;
                    string app=RuleCatalog.ProcessKey(r.Target);
                    return old.Contains(app)!=names.Contains(app) && names.Contains(app)==(r.Trigger=="start");
                },new RuleFacts(owner,DateTime.Now){Processes=names});
            }
            catch(Exception ex){if(!stopped && gen==generation)Report(ex);}
            finally{if(scanning==gen)scanning=-1;}
        }
        private HashSet<string> DeviceKeys() => new HashSet<string>((owner.Server?.Peers ?? new List<IPeer>()).Select(p=>p.Key));
        public void PeersChanged()
        {
            if(!Wants("connect","disconnect"))return;
            var previous=devices;devices=DeviceKeys();
            if(previous.Except(devices).Any())Signal("disconnect");
            if(devices.Except(previous).Any())Signal("connect");
        }
        public void GroupsChanged()
        {
            if(!Wants("groupOn","groupOff"))return;
            foreach(var g in owner.Settings.Groups)
            {
                bool known=groups.TryGetValue(g.Id,out var before);
                groups[g.Id]=g.Enabled;
                if(!known || before==g.Enabled)continue;
                string kind=g.Enabled?"groupOn":"groupOff";
                // Defer until the switch, settings and hotkey registrations agree.
                var ancestors=chain.Value;
                Post(()=>Dispatch(r=>r.Trigger==kind && r.Target==g.Id,new RuleFacts(owner,DateTime.Now),ancestors));
            }
        }

        internal void Signal(string kind,string target="")
        {
            Dispatch(r=>r.Trigger==kind && r.Target==target,new RuleFacts(owner,DateTime.Now));
        }
        private void Dispatch(Func<SmartRule,bool> matches,RuleFacts facts,string[] ancestors=null)
        {
            // Evaluate all conditions before any action changes the snapshot.
            if(stopped || owner.Settings.RulesPaused)return;
            var ready=new List<SmartRule>();
            foreach(var rule in active)
            {
                if(!rule.Enabled || jobs.ContainsKey(rule.Id) || !matches(rule))continue;
                if(ancestors!=null && (ancestors.Contains(rule.Id) || ancestors.Length>=24))
                {
                    Log.Warn(T("已中止循环或过长的分组规则链 · ","Stopped cyclic or long group chain · ")+rule.Label);
                    SetStatus(rule,T("循环保护","Loop guard"));
                    continue;
                }
                if(last.TryGetValue(rule.Id,out long previous) && clock.ElapsedMilliseconds-previous < rule.Cooldown*1000L)continue;
                try
                {
                    string error=RuleCatalog.Validate(rule,owner.Settings);
                    if(error!=null){SetStatus(rule,error);continue;}
                    if(!facts.Match(rule)){SetStatus(rule,T("条件未满足","Skipped"));continue;}
                    ready.Add(rule);
                }
                catch(Exception e) {Failed(rule,e);}
            }
            foreach(var rule in ready)
            {
                if(stopped || owner.Settings.RulesPaused)break;
                Execute(rule,ancestors);
            }
        }
        private void SetStatus(SmartRule rule,string text)
        {
            status[rule.Id]=DateTime.Now.ToString("HH:mm:ss")+"  "+text;
            changed();
        }
        private void Failed(SmartRule r,Exception e)
        {
            Log.Warn(T("智能规则失败 · ","Rule failed · ")+r.Label+" · "+e.Message);
            SetStatus(r,T("失败，查看日志","Failed · see log"));
        }
        private async void Execute(SmartRule rule,string[] ancestors)
        {
            if(jobs.ContainsKey(rule.Id))return;
            var now=clock.ElapsedMilliseconds;
            if(!bursts.TryGetValue(rule.Id,out var recent)) bursts[rule.Id]=recent=new Queue<long>();
            while(recent.Count>0 && now-recent.Peek()>=15000)recent.Dequeue();
            if (recent.Count>=6)
            {
                owner.Settings.RulesPaused=true;
                owner.Settings.TrySave();
                Log.Warn(T("规则短时间内反复触发，已暂停全部规则 · ","Repeated triggers paused all rules · ")+rule.Label);
                Configure();
                SetStatus(rule,T("循环保护","Loop guard"));
                return;
            }
            recent.Enqueue(now);
            last[rule.Id]=now;
            var cancel=new CancellationTokenSource();
            jobs.Add(rule.Id,cancel);
            try
            {
                SetStatus(rule,T("执行中","Running"));
                chain.Value=ancestors==null?new[]{rule.Id}:ancestors.Concat(new[]{rule.Id}).ToArray();
                await run(rule,cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                if(stopped)return;
                Log.Info(T("智能规则已执行 · ","Rule completed · ")+rule.Label);
                SetStatus(rule,T("已执行","Done"));
            }
            catch(OperationCanceledException){if(!stopped)SetStatus(rule,T("已中止","Stopped"));}
            catch(Exception e){if(!stopped)Failed(rule,e);}
            finally{jobs.Remove(rule.Id);cancel.Dispose();}
        }
        public void Forget(string id)
        {
            if(jobs.TryGetValue(id,out var job))job.Cancel();
            last.Remove(id);bursts.Remove(id);status.Remove(id);fired.Remove(id);
        }
        public void Dispose()
        {
            if(stopped)return;
            stopped=true;
            ClearListeners();
            foreach(var job in jobs.Values.ToArray())job.Cancel();
            active=new SmartRule[0];
        }

        private delegate void WinEvent(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint ms);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min,uint max,IntPtr module,WinEvent proc,uint process,uint thread,uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    }
}
