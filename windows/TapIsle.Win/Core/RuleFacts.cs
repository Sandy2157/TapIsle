using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace TapIsle.Core
{
    // A single event shares one lazy snapshot across all matching rules.
    internal sealed class RuleFacts
    {
        private readonly AppController owner;
        internal readonly DateTime Now;
        internal HashSet<string> Processes;
        internal string Front;
        private Power? power;
        private Memory? memory;
        private NetworkInterfaceType[] networks;
        private List<IPeer> peers;

        public RuleFacts(AppController owner, DateTime now) { this.owner=owner; Now=now; }
        private List<IPeer> Peers => peers ?? (peers = owner.Server?.Peers ?? new List<IPeer>());
        private Power PowerInfo => power ?? (power = ReadPower()).Value;
        private Memory MemoryInfo => memory ?? (memory = ReadMemory()).Value;
        private NetworkInterfaceType[] Networks => networks ?? (networks = Interfaces());

        public bool Match(SmartRule rule)
        {
            if (rule.Conditions.Count==0) return true;
            return rule.Any ? rule.Conditions.Any(Test) : rule.Conditions.All(Test);
        }
        public bool Test(RuleCondition condition)
        {
            var field = RuleCatalog.Fields.FirstOrDefault(f=>f.Key==condition.Kind);
            if (field==null) return false;
            int? n = Read(condition.Kind,condition.Value);
            // Unknown (e.g. no battery) never satisfies a negative comparison.
            if (!n.HasValue) return false;
            if (!RuleCatalog.Numeric(field.Input)) return condition.Op=="yes" ? n==1 : condition.Op=="no" && n==0;
            var a = RuleCatalog.Number(condition.Value,field.Input);
            var b = RuleCatalog.Number(condition.End,field.Input);
            if (!a.HasValue || (RuleCatalog.Range(condition.Op) && !b.HasValue)) return false;
            switch (condition.Op)
            {
                case "gt":return n>a;
                case "ge":return n>=a;
                case "lt":return n<a;
                case "le":return n<=a;
                case "eq":return n==a;
                case "ne":return n!=a;
                case "in":case "out":
                    bool inside = a<=b ? n>=a && n<=b : field.Input=="time" && (n>=a || n<=b);
                    return condition.Op=="in" ? inside : !inside;
                default:return false;
            }
        }

        private static int? Flag(bool? value) => value.HasValue ? (value.Value ? 1 : 0) : (int?)null;
        private int? Read(string kind,string arg)
        {
            switch(kind)
            {
                case "time":return Now.Hour*60+Now.Minute;
                case "day":int mask;return int.TryParse(arg,out mask) ? Flag((mask & (1<<(int)Now.DayOfWeek))!=0) : null;
                case "ac":return Flag(PowerInfo.OnLine);
                case "charging":return Flag(PowerInfo.Charging);
                case "battery":return PowerInfo.Level;
                case "memory":return MemoryInfo.Length==0 ? null : (int?)MemoryInfo.Load;
                case "free":return MemoryInfo.Length==0 ? null : (int?)(MemoryInfo.Available/1048576);
                case "displays":return Screen.AllScreens.Length;
                case "uptime":return (int)(GetTickCount64()/60000);
                case "idle":
                    var info=new Input {Size=8};
                    return GetLastInputInfo(ref info) ? (int?)(unchecked((uint)Environment.TickCount-info.Last)/60000) : null;
                case "wifi":return Flag(Networks.Contains(NetworkInterfaceType.Wireless80211));
                case "ethernet":return Flag(Networks.Contains(NetworkInterfaceType.Ethernet));
                case "lan":return Flag(Networks.Length>0);
                case "peers":return Peers.Count;
                case "web":return Flag(Peers.Any(p=>p.IsWeb));
                case "front":
                    if (Front==null) Front=Foreground();
                    return Front==null ? null : Flag(string.Equals(Front,RuleCatalog.ProcessKey(arg),StringComparison.OrdinalIgnoreCase));
                case "running":
                    if (Processes==null) Processes=Snapshot();
                    return Flag(Processes?.Contains(RuleCatalog.ProcessKey(arg)));
                case "group":return Flag(owner.Settings.Groups.FirstOrDefault(g=>g.Id==arg)?.Enabled);
                case "enabled":case "active":
                    var h=owner.Settings.Hotkeys.FirstOrDefault(k=>k.Id==arg && !k.Protected);
                    return h==null ? null : Flag(kind=="enabled" ? h.Enabled : owner.Settings.Active(h));
                default:return null;
            }
        }

        internal static NetworkInterfaceType[] Interfaces()
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up &&
                n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.NetworkInterfaceType!=NetworkInterfaceType.Tunnel)
                .Select(n=>n.NetworkInterfaceType).ToArray();
        }

        // Ignore temporary surfaces without treating them as a switch away from
        // the last application. A borderless game or a normal dialog still counts.
        internal static bool TransientWindow(string name, string cls, int exStyle, uint guiFlags)
        {
            const int noActivate=0x08000000, toolWindow=0x80, appWindow=0x40000;
            const uint menus=0x4 | 0x8 | 0x10; // menu mode, system menu, popup menu
            if ((guiFlags & menus)!=0 || (exStyle & noActivate)!=0 ||
                (exStyle & (toolWindow | appWindow))==toolWindow) return true;
            switch(cls)
            {
                case "#32768": case "tooltips_class32": case "NotifyIconOverflowWindow":
                case "TopLevelWindowForOverflowXamlIsland": case "Shell_TrayWnd":
                case "Shell_SecondaryTrayWnd": case "TrayNotifyWnd":
                case "Windows.UI.Composition.DesktopWindowContentBridge":
                    return true;
            }
            return string.Equals(name,"ShellExperienceHost",StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name,"ShellHost",StringComparison.OrdinalIgnoreCase) ||
                (string.Equals(name,"explorer",StringComparison.OrdinalIgnoreCase) &&
                 (cls=="Windows.UI.Core.CoreWindow" || cls=="XamlExplorerHostIslandWindow"));
        }
        internal static string Foreground()
        {
            try
            {
                IntPtr hwnd=GetForegroundWindow();
                uint id;
                uint thread=GetWindowThreadProcessId(hwnd,out id);
                if (thread==0 || id==0 || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return null;
                var cls=new StringBuilder(256);
                if (GetClassName(hwnd,cls,cls.Capacity)==0) return null;
                var info=new GuiThreadInfo { Size=Marshal.SizeOf(typeof(GuiThreadInfo)) };
                uint flags=GetGUIThreadInfo(thread,ref info) ? info.Flags : 0;
                int exStyle=GetWindowLongW(hwnd,-20);
                using(var p=Process.GetProcessById((int)id))
                {
                    string name=p.ProcessName;
                    return TransientWindow(name,cls.ToString(),exStyle,flags) || hwnd!=GetForegroundWindow() ? null : name;
                }
            }
            catch { return null; }
        }

        internal static HashSet<string> Snapshot()
        {
            // Toolhelp reads process names without opening handles for each process.
            var handle=CreateToolhelp32Snapshot(2,0);
            if (handle==new IntPtr(-1)) return null;
            try
            {
                var entry=new Entry { Size=(uint)Marshal.SizeOf(typeof(Entry)) };
                if (!Process32FirstW(handle,ref entry)) return null;
                var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                do { names.Add(RuleCatalog.ProcessKey(entry.Name)); } while(Process32NextW(handle,ref entry));
                return Marshal.GetLastWin32Error()==18 ? names : null;
            }
            finally { CloseHandle(handle); }
        }

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct Entry
        {
            public uint Size, Usage, Id;
            public UIntPtr Heap;
            public uint Module, Threads, Parent, Priority, Flags;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Power
        {
            public byte Source, Flags, Percent, Saver;
            public uint Life, FullLife;
            public bool? OnLine => Source<=1 ? (bool?)(Source==1) : null;
            public bool? Charging => Flags==255 || (Flags&128)!=0 ? null : (bool?)((Flags&8)!=0);
            public int? Level => Percent>100 || (Flags&128)!=0 ? null : (int?)Percent;
        }
        internal static Power ReadPower()
        {
            Power p;
            return GetSystemPowerStatus(out p) ? p : new Power {Source=255,Flags=255,Percent=255};
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Memory
        {
            public uint Length,Load;
            public ulong Total,Available,Page,FreePage,Virtual,FreeVirtual,Extended;
        }
        private static Memory ReadMemory()
        {
            var m=new Memory {Length=(uint)Marshal.SizeOf(typeof(Memory))};
            return GlobalMemoryStatusEx(ref m) ? m : new Memory();
        }
        [StructLayout(LayoutKind.Sequential)] private struct Input { public uint Size,Last; }
        [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out Power power);
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref Memory memory);
        [DllImport("kernel32.dll")] private static extern ulong GetTickCount64();
        [DllImport("kernel32.dll",SetLastError=true)] private static extern IntPtr CreateToolhelp32Snapshot(uint flags,uint pid);
        [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)] private static extern bool Process32FirstW(IntPtr snapshot,ref Entry e);
        [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)] private static extern bool Process32NextW(IntPtr snapshot,ref Entry e);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref Input info);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [StructLayout(LayoutKind.Sequential)]
        private struct GuiThreadInfo
        {
            public int Size;
            public uint Flags;
            public IntPtr Active,Focus,Capture,MenuOwner,MoveSize,Caret;
            public int Left,Top,Right,Bottom;
        }
        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread,ref GuiThreadInfo info);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd,StringBuilder name,int count);
        [DllImport("user32.dll",ExactSpelling=true)] private static extern int GetWindowLongW(IntPtr hwnd,int index);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window,out uint id);
    }
}
