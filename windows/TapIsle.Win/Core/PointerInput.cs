using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace TapIsle.Core
{
    // Owned by one authenticated TCP connection. No periodic work while idle.
    internal sealed class PointerInput : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Input
        {
            public uint Type;
            public Mouse Payload;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Mouse
        {
            public int X, Y, Data;
            public uint Flags, Time;
            public UIntPtr Extra;
        }
        [DllImport("user32.dll")]
        private static extern uint SendInput(uint count, Input[] events, int size);
        [DllImport("kernel32.dll",ExactSpelling=true)]
        private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes,IntPtr name,uint flags,uint access);
        [DllImport("kernel32.dll")]
        private static extern bool SetWaitableTimer(IntPtr timer,ref long due,int period,IntPtr cb,IntPtr arg,bool resume);
        [DllImport("kernel32.dll")]
        private static extern uint WaitForSingleObject(IntPtr timer,uint timeout);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
        private static readonly int InputSize=Marshal.SizeOf(typeof(Input));
        private int dx,dy,sx,sy;
        private static double Now => System.Diagnostics.Stopwatch.GetTimestamp()*(1000.0/System.Diagnostics.Stopwatch.Frequency);
        private const double Tick=1000.0/240, InitialWindow=23;
        private double deadline,lastStep;
        private readonly GlideTiming timing = new GlideTiming();
        internal sealed class GlideTiming
        {
            private double offset,lastArrival,interval,latePeak,window;
            private long lastSample;
            private double previousSpacing;
            internal void Reset(){lastSample=0;}
            internal double Deadline(double now,long sample)
            {
                if(sample<=0 || lastSample<=0 || sample<lastSample || sample-lastSample>100 || now-lastArrival>100){
                    offset=now-sample;
                    interval=16;
                    previousSpacing=0;
                    latePeak=0;
                    window=InitialWindow;
                }else{
                    // A sample at the end of a delayed burst must not be played in a
                    // single tick. Retain a little more motion for the next late packet.
                    double spacing=sample-lastSample;
                    offset=Math.Min(now-sample,offset+.005);
                    // Tablets can deliver a steady 20–30 Hz. A single large interval can
                    // also mean a skipped subpixel sample. Confirm the cadence before
                    // expanding the window, without penalizing fast sensors.
                    if(spacing>0 && spacing<=66) {
                        if(spacing>=24 && Math.Abs(previousSpacing-spacing)<=spacing*.20) {
                            interval+=.55*(spacing-interval);
                            window=Math.Max(window,interval+4);
                        } else if(spacing<=32) interval+=.15*(spacing-interval);
                    }
                    previousSpacing=spacing;
                    double late=Math.Max(0,now-sample-offset);
                    latePeak=Math.Min(56,Math.Max(late,latePeak-spacing*.003));
                    double target=Math.Max(15,Math.Min(72,interval+latePeak+5));
                    // Vary the buffer gradually so clock correction doesn't change the
                    // apparent speed of a constant stroke. Keep idle latency bounded.
                    // Preserve headroom across repeated Wi-Fi stalls, and spread catch-up
                    // across several samples instead of making one large jump.
                    window+=Math.Min(latePeak>32?4:2,Math.Max(-.35,target-window));
                }
                lastArrival=now;lastSample=sample;
                return sample<=0 ? now+InitialWindow : Math.Max(now+Math.Min(window,3*Tick),Math.Min(now+window,offset+sample+window));
            }
        }
        private double fractionX,fractionY;
        private bool pumping;
        private readonly Input[] events = new Input[2];
        private readonly Action<uint,int,int,int,uint> emit;
        private readonly object gate = new object();
        private Timer watchdog;
        private bool held, closed;
        private long renewed;
        private const int Lease = 1300;
        internal PointerInput(Action<uint,int,int,int,uint> testSink=null) { emit=testSink ?? Send; }
        private void Send(uint flags,int x,int y,int data,uint up)
        {
            if(flags==1)
            {
                // Deltas are already scaled in phone settings. Avoid applying Windows
                // relative mouse acceleration a second time to batched packets.
                var pos=System.Windows.Forms.Cursor.Position;
                System.Windows.Forms.Cursor.Position=new System.Drawing.Point(pos.X+x,pos.Y+y);
                return;
            }
            events[0].Payload=new Mouse { Flags=flags,X=x,Y=y,Data=data };
            events[1].Payload=new Mouse { Flags=up };
            SendInput(up==0 ? 1u : 2u,events,InputSize);
        }
        private bool Pending => (dx|dy|sx|sy)!=0;
        private static int Take(ref int total,ref double remainder,double ratio)
        {
            if(total==0 || ratio>=1){
                int all=total;total=0;remainder=0;return all;
            }
            double next=remainder+(total-remainder)*ratio;
            int n=(int)Math.Round(next);
            remainder=next-n;
            total-=n;
            return n;
        }
        private void Step(bool flush,double now)
        {
            double ratio=flush || now>=deadline ? 1 : Math.Max(0,(now-lastStep)/(deadline-lastStep));
            lastStep=now;
            int x=Take(ref dx,ref fractionX,ratio),y=Take(ref dy,ref fractionY,ratio);
            if((x|y)!=0)emit(1,x,y,0,0);
            if(sy!=0){emit(0x800,0,0,sy,0);sy=0;}
            if(sx!=0){emit(0x1000,0,0,sx,0);sx=0;}
        }
        private void QueueMotion(string op,int x,int y,long sample)
        {
            if(op=="glide"){
                // Map the phone's monotonic clock to ours using the least delayed
                // samples. Neither wall-clock sync nor a queue of stale positions is needed.
                double now=Now;
                if((dx|dy)==0){lastStep=now-Tick;fractionX=fractionY=0;}
                deadline=timing.Deadline(now,sample);
                dx=Limit(dx+Limit(x,512),1024);dy=Limit(dy+Limit(y,512),1024);
            }else{
                sx=Limit(sx+Limit(x,720),1440);sy=Limit(sy+Limit(y,720),1440);
            }
            if(!Pending)return;
            if(pumping){ Monitor.Pulse(gate);return; }
            pumping=true;
            new Thread(Pump){IsBackground=true,Name="TapIsle pointer"}.Start();
        }
        private void Pump()
        {
            IntPtr timer=IntPtr.Zero;
            try
            {
                // Local high-resolution wait where available. Never change global timer settings.
                try { timer=CreateWaitableTimerExW(IntPtr.Zero,IntPtr.Zero,2,0x100002); }
                catch(EntryPointNotFoundException) { }
                double next=Now;
                while(true)
                {
                    lock(gate)
                    {
                        if(!closed && !Pending)Monitor.Wait(gate,1500);
                        if(closed || !Pending){pumping=false;return;}
                        double now=Now;
                        if(now-next>Tick)next=now;
                        Step(false,now);
                    }
                    next+=Tick;
                    long due=-(long)(Math.Max(.5,next-Now)*10000);
                    if(timer!=IntPtr.Zero && SetWaitableTimer(timer,ref due,0,IntPtr.Zero,IntPtr.Zero,false))
                        WaitForSingleObject(timer,24);
                    else Thread.Sleep(5);
                }
            }
            catch(Exception ex)
            {
                lock(gate){pumping=false;dx=dy=sx=sy=0;}
                Log.Warn("Pointer: "+ex.Message);
            }
            finally { if(timer!=IntPtr.Zero)CloseHandle(timer); }
        }
        private static int Limit(int n,int max) => Math.Min(max,Math.Max(-max,n));
        internal void Apply(string op,int x=0,int y=0,long sample=0)
        {
            lock(gate)
            {
                if(closed)return;
                if(op=="glide" || op=="wheel"){QueueMotion(op,x,y,sample);return;}
                if(op=="center"){
                    dx=dy=sx=sy=0;timing.Reset();
                    Release();
                    var area=System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).Bounds;
                    System.Windows.Forms.Cursor.Position=new System.Drawing.Point(area.Left+area.Width/2,area.Top+area.Height/2);
                    return;
                }
                if(Pending && op!="hold")Step(true,Now);
                switch(op)
                {
                    case "move": emit(1,Limit(x,512),Limit(y,512),0,0);break;
                    case "scroll":
                        if(y!=0)emit(0x800,0,0,Limit(y,6)*120,0);
                        if(x!=0)emit(0x1000,0,0,Limit(x,6)*120,0);
                        break;
                    case "left": if(!held)emit(2,0,0,0,4);break;
                    case "right": if(!held)emit(8,0,0,0,16);break;
                    case "middle": if(!held)emit(32,0,0,0,64);break;
                    case "down":
                        if(!held)emit(2,0,0,0,0);
                        held=true;
                        goto case "hold";
                    case "hold":
                        if(!held)return;
                        renewed=System.Diagnostics.Stopwatch.GetTimestamp();
                        if(watchdog==null)watchdog=new Timer(Expire,null,Timeout.Infinite,Timeout.Infinite);
                        watchdog.Change(Lease,Timeout.Infinite);
                        break;
                    case "up": Release();break;
                }
            }
        }
        private void Expire(object state)
        {
            lock(gate)
            {
                if(!held || closed)return;
                var elapsed=(System.Diagnostics.Stopwatch.GetTimestamp()-renewed)*1000/System.Diagnostics.Stopwatch.Frequency;
                if(elapsed>=Lease)Release();
                else watchdog.Change(Lease-(int)elapsed,Timeout.Infinite);
            }
        }
        private void Release()
        {
            if(held)emit(4,0,0,0,0);
            held=false;
            watchdog?.Dispose();
            watchdog=null;
        }
        public void Dispose() { lock(gate){closed=true;Monitor.PulseAll(gate);Release();} }
    }
}
