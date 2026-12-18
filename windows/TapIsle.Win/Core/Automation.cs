using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TapIsle.Core
{
    internal sealed class AppEntry
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string Target { get; set; }

        public AppEntry()
        {
            Id = Guid.NewGuid().ToString("N");
            Label = UiText.T("应用", "App");
            Target = "";
        }

        public override string ToString()
        {
            return string.IsNullOrEmpty(Label) ? Target : Label;
        }
    }

    internal sealed class HotkeyAction
    {
        public string Type { get; set; }
        public string Arg { get; set; }

        public HotkeyAction()
        {
            Type = "key";
            Arg = "";
        }

        public HotkeyAction(string type, string arg)
        {
            Type = type;
            Arg = arg ?? "";
        }
    }

    internal sealed class HotkeyBinding
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string Combo { get; set; }
        public bool Enabled { get; set; }
        public string GroupId { get; set; }
        public bool Protected { get; set; }
        public List<HotkeyAction> Actions { get; set; }

        public HotkeyBinding()
        {
            Id = Guid.NewGuid().ToString("N");
            Label = UiText.T("快捷键", "Shortcut");
            Combo = "ctrl+alt+1";
            Enabled = true;
            Actions = new List<HotkeyAction>();
        }
    }

    internal static class ActionCatalog
    {
        public static readonly string[] TypeKeys =
        {
            "key", "open_url", "open_app", "paste_text", "system", "window", "delay",
            "toggle_hotkey", "enable_hotkey", "disable_hotkey", "notify"
        };

        public static string[] TypeLabels => new string[]
        {
            UiText.T("按键组合", "Key combo"), UiText.T("打开网址", "Open URL"), UiText.T("打开应用或文件", "Open app or file"), UiText.T("写入剪贴板", "Copy text"), UiText.T("系统命令", "System"), UiText.T("窗口命令", "Window"), UiText.T("延迟(毫秒)", "Delay (ms)"),
            UiText.T("切换快捷键", "Toggle shortcut"), UiText.T("启用快捷键", "Enable shortcut"), UiText.T("停用快捷键", "Disable shortcut"), UiText.T("电脑通知", "PC notification")
        };

        public static string[] SystemLabels => new string[]
        {
            UiText.T("锁定电脑", "Lock PC"), UiText.T("睡眠", "Sleep"), UiText.T("显示桌面", "Show desktop"), UiText.T("静音", "Mute"), UiText.T("音量 +", "Volume +"), UiText.T("音量 -", "Volume −"),
            UiText.T("关闭当前窗口", "Close window"), UiText.T("任务管理器", "Task Manager"), UiText.T("自定义…", "Custom")
        };
        public static readonly string[] SystemValues =
        {
            "lock", "sleep", "show_desktop", "mute", "volume_up", "volume_down",
            "close_window", "task_manager", "__custom__"
        };
        public static string[] WindowLabels => new string[]
        {
            UiText.T("左半屏", "Left half"), UiText.T("右半屏", "Right half"), UiText.T("最大化", "Maximize"), UiText.T("最小化", "Minimize"), UiText.T("居中", "Center"), UiText.T("下一个显示器", "Next monitor"), UiText.T("自定义…", "Custom")
        };
        public static readonly string[] WindowValues =
        {
            "left", "right", "maximize", "minimize", "center", "next_monitor", "__custom__"
        };

        public static string LabelFor(string type)
        {
            for (int i = 0; i < TypeKeys.Length; i++)
                if (TypeKeys[i] == type) return TypeLabels[i];
            return UiText.T("未知动作", "Unknown action");
        }

        public static string HintFor(string type)
        {
            switch (type)
            {
                case "key": return UiText.T("例如 ctrl+c、ctrl+shift+s、alt+tab、win+d", "e.g. Ctrl+C, Ctrl+Shift+S, Alt+Tab or Win+D");
                case "open_url": return UiText.T("例如 https://www.baidu.com", "e.g. https://example.com");
                case "open_app": return UiText.T("选择已添加的应用，或选“其他（路径）”输入程序、文件或文件夹的完整路径。", "Choose an app or select Other (path) for a program, file or folder.");
                case "paste_text": return UiText.T("把右侧文本写入 Windows 剪贴板，不会自动粘贴", "Copy text to the Windows clipboard without pasting.");
                case "system":
                    return UiText.T("选择常用系统命令；选“自定义”可填写多行 cmd 命令", "Select a preset or enter a custom cmd script.");
                case "window":
                    return UiText.T("选择窗口布局；选“自定义”可填 x,y,w,h 或 win+方向键等", "Choose a layout or enter x,y,w,h or Win+arrow.");
                case "delay": return UiText.T("毫秒，例如 500", "Milliseconds, e.g. 500");
                case "toggle_hotkey": return UiText.T("选择要启用/禁用的自定义快捷键；每触发一次切换一次状态", "Toggle a shortcut each time this runs.");
                case "enable_hotkey": return UiText.T("要启用的快捷键；可选择“全部快捷键”", "Choose shortcuts to enable.");
                case "disable_hotkey": return UiText.T("要停用的快捷键；可选择“全部快捷键”", "Choose shortcuts to disable.");
                case "notify": return UiText.T("电脑右下角通知的内容", "Text for a desktop notification");
                default: return "";
            }
        }
    }

    internal static class HotkeyParser
    {
        public const uint ModAlt = 0x0001;
        public const uint ModControl = 0x0002;
        public const uint ModShift = 0x0004;
        public const uint ModWin = 0x0008;
        public const uint ModNoRepeat = 0x4000;

        public static bool TryParse(string combo, out uint modifiers, out uint key, out string error)
        {
            modifiers = 0;
            key = 0;
            error = null;
            if (string.IsNullOrWhiteSpace(combo))
            {
                error = UiText.T("快捷键不能为空", "Enter a shortcut.");
                return false;
            }
            string[] parts = combo.ToLowerInvariant().Replace('＋','+').Split('+');
            if (parts.Length == 0)
            {
                error = UiText.T("快捷键格式不正确", "Invalid shortcut");
                return false;
            }
            for (int i = 0; i < parts.Length - 1; i++)
            {
                switch (parts[i].Trim())
                {
                    case "ctrl":
                    case "control": modifiers |= ModControl; break;
                    case "alt": modifiers |= ModAlt; break;
                    case "shift": modifiers |= ModShift; break;
                    case "win":
                    case "windows": modifiers |= ModWin; break;
                    default:
                        error = UiText.T("无法识别修饰键: ", "Unknown modifier: ") + parts[i];
                        return false;
                }
            }
            string name = parts[parts.Length - 1].Trim();
            key = VirtualKey(name);
            if (key == 0)
            {
                error = UiText.T("无法识别按键: ", "Unknown key: ") + name;
                return false;
            }
            return true;
        }

        public static uint VirtualKey(string name)
        {
            if (name.Length == 1)
            {
                char c = char.ToUpperInvariant(name[0]);
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) return c;
            }
            if (name.StartsWith("f", StringComparison.Ordinal) &&
                int.TryParse(name.Substring(1), out int f) && f >= 1 && f <= 24)
                return (uint)(0x70 + f - 1);

            if (name.Length==7 && name.StartsWith("numpad",StringComparison.Ordinal) && name[6]>='0' && name[6]<='9')
                return (uint)(0x60+name[6]-'0');
            switch (name)
            {
                case "browserback": return 0xA6;
                case "browserforward": return 0xA7;
                case "space": return 0x20;
                case "tab":
                case "tap": return 0x09;
                case "win": return 0x5B;
                case "enter":
                case "return": return 0x0D;
                case "esc":
                case "escape": return 0x1B;
                case "backspace": return 0x08;
                case "delete":
                case "del": return 0x2E;
                case "insert":
                case "ins": return 0x2D;
                case "home": return 0x24;
                case "end": return 0x23;
                case "pageup":
                case "pgup": return 0x21;
                case "pagedown":
                case "pgdn": return 0x22;
                case "←": case "arrowleft": case "left": return 0x25;
                case "→": case "arrowright": case "right": return 0x27;
                case "↑": case "arrowup": case "up": return 0x26;
                case "↓": case "arrowdown": case "down": return 0x28;
                case "printscreen": return 0x2C;
                case "pause": return 0x13;
                case "minus": return 0xBD;
                case "plus": return 0xBB;
                case "comma": return 0xBC;
                case "period": return 0xBE;
                case "slash": return 0xBF;
                case "semicolon": return 0xBA;
                case "quote": return 0xDE;
                case "backtick": return 0xC0;
                case "leftbracket": return 0xDB;
                case "rightbracket": return 0xDD;
                default: return 0;
            }
        }

        public static string ToSendKeys(string combo)
        {
            uint mods, vk;
            string error;
            if (!TryParse(combo, out mods, out vk, out error)) throw new ArgumentException(error);
            string prefix = "";
            if ((mods & ModControl) != 0) prefix += "^";
            if ((mods & ModAlt) != 0) prefix += "%";
            if ((mods & ModShift) != 0) prefix += "+";
            string key = SendKeyName(vk);
            if ((mods & ModWin) != 0) throw new ArgumentException(UiText.T("Win 组合键请使用系统命令，或改用 ctrl/alt 组合", "Use a system command for Win keys or use Ctrl/Alt."));
            return prefix + key;
        }

        private static string SendKeyName(uint vk)
        {
            if (vk >= 'A' && vk <= 'Z') return "{" + ((char)vk).ToString().ToLowerInvariant() + "}";
            if (vk >= '0' && vk <= '9') return "{" + ((char)vk) + "}";
            if (vk >= 0x70 && vk <= 0x87) return "{F" + (vk - 0x70 + 1) + "}";
            switch (vk)
            {
                case 0x20: return " ";
                case 0x09: return "{TAB}";
                case 0x0D: return "{ENTER}";
                case 0x1B: return "{ESC}";
                case 0x08: return "{BACKSPACE}";
                case 0x2E: return "{DELETE}";
                case 0x2D: return "{INSERT}";
                case 0x24: return "{HOME}";
                case 0x23: return "{END}";
                case 0x21: return "{PGUP}";
                case 0x22: return "{PGDN}";
                case 0x25: return "{LEFT}";
                case 0x27: return "{RIGHT}";
                case 0x26: return "{UP}";
                case 0x28: return "{DOWN}";
                case 0x2C: return "{PRTSC}";
                case 0x13: return "{PAUSE}";
                default: throw new ArgumentException(UiText.T("该按键暂不支持 SendKeys", "Key unsupported by SendKeys"));
            }
        }

        public static bool MatchesMessage(string combo, long data)
        {
            return TryParse(combo,out uint mods,out uint key,out _) &&
                ((data >> 16) & 0xffff)==key && (data & 0x0f)==mods;
        }

        public static string Format(uint modifiers, uint key)
        {
            var parts = new List<string>();
            if ((modifiers & ModControl) != 0) parts.Add("ctrl");
            if ((modifiers & ModAlt) != 0) parts.Add("alt");
            if ((modifiers & ModShift) != 0) parts.Add("shift");
            if ((modifiers & ModWin) != 0) parts.Add("win");
            parts.Add(KeyName(key));
            return string.Join("+", parts.ToArray());
        }

        public static string KeyName(uint vk)
        {
            if (vk>=0x60 && vk<=0x69) return "numpad"+(vk-0x60);
            if (vk==0xA6) return "browserback";
            if (vk==0xA7) return "browserforward";
            if (vk==0x5B) return "win";
            if (vk >= 'A' && vk <= 'Z') return ((char)vk).ToString().ToLowerInvariant();
            if (vk >= '0' && vk <= '9') return ((char)vk).ToString();
            if (vk >= 0x70 && vk <= 0x87) return "f" + (vk - 0x70 + 1);
            switch (vk)
            {
                case 0x20: return "space";
                case 0x09: return "tab";
                case 0x0D: return "enter";
                case 0x1B: return "esc";
                case 0x08: return "backspace";
                case 0x2E: return "delete";
                case 0x2D: return "insert";
                case 0x24: return "home";
                case 0x23: return "end";
                case 0x21: return "pageup";
                case 0x22: return "pagedown";
                case 0x25: return "left";
                case 0x27: return "right";
                case 0x26: return "up";
                case 0x28: return "down";
                case 0x2C: return "printscreen";
                case 0x13: return "pause";
                case 0xBD: return "minus";
                case 0xBB: return "plus";
                case 0xBC: return "comma";
                case 0xBE: return "period";
                case 0xBF: return "slash";
                case 0xBA: return "semicolon";
                case 0xDE: return "quote";
                case 0xC0: return "backtick";
                case 0xDB: return "leftbracket";
                case 0xDD: return "rightbracket";
                default: return "?";
            }
        }
    }

    internal static class ActionRunner
    {
        public static async Task RunAsync(IEnumerable<HotkeyAction> actions, ClipboardManager clipboard, AppSettings settings)
        {
            foreach (var action in actions ?? Enumerable.Empty<HotkeyAction>())
            {
                if (action == null || string.IsNullOrWhiteSpace(action.Type)) continue;
                string arg = action.Arg ?? "";
                switch (action.Type)
                {
                    case "key":
                        if (clipboard == null) throw new InvalidOperationException(UiText.T("剪贴板/按键服务尚未启动", "Clipboard/key service offline"));
                        await clipboard.SendKeysAsync(arg).ConfigureAwait(false);
                        break;
                    case "open_url":
                        ActionExecutor.OpenUrl(arg);
                        break;
                    case "open_app":
                        ActionExecutor.OpenApp(ResolveApp(arg, settings));
                        break;
                    case "paste_text":
                        if (clipboard == null) throw new InvalidOperationException(UiText.T("剪贴板服务尚未启动", "Clipboard offline"));
                        await clipboard.SetTextAsync(arg).ConfigureAwait(false);
                        break;
                    case "system":
                        ExecuteSystem(arg);
                        break;
                    case "window":
                        ExecuteWindow(arg);
                        break;
                    case "delay":
                        int ms;
                        if (int.TryParse(arg, out ms) && ms > 0 && ms <= 60000)
                            await Task.Delay(ms).ConfigureAwait(false);
                        break;
                    default:
                        throw new InvalidOperationException(UiText.T("未知动作: ", "Unknown action: ") + action.Type);
                }
            }
        }

        // Only locally configured actions may supply arbitrary shell targets.
        internal static string ResolveRemoteApp(string arg, AppSettings settings, bool allowPreset)
        {
            string value = (arg ?? "").Trim();
            if (allowPreset)
            {
                switch (value.ToLowerInvariant())
                {
                    case "notepad": case "notepad.exe": return System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe");
                    case "calc": case "calc.exe": return System.IO.Path.Combine(Environment.SystemDirectory, "calc.exe");
                    case "ms-settings:": return "ms-settings:";
                }
            }
            var match = settings.Apps.FirstOrDefault(app => app != null && value.Length > 0 &&
                (string.Equals(app.Id, value, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(app.Label, value, StringComparison.OrdinalIgnoreCase) ||
                 (allowPreset && string.Equals(app.Target, value, StringComparison.OrdinalIgnoreCase))));
            if (match == null || string.IsNullOrWhiteSpace(match.Target))
                throw new InvalidOperationException(UiText.T("请先在电脑端添加该应用", "Add this app on the PC first"));
            return match.Target;
        }

        public static string ResolveApp(string arg, AppSettings settings)
        {
            if (string.IsNullOrWhiteSpace(arg)) throw new ArgumentException(UiText.T("应用标签/路径为空", "Missing app or path"));
            var app = settings.Apps.FirstOrDefault(a =>
                string.Equals(a.Id, arg, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a.Label, arg, StringComparison.OrdinalIgnoreCase));
            return app == null ? arg.Trim().Trim('"').Trim() : app.Target;
        }

        public static void ExecuteSystem(string command)
        {
            switch ((command ?? "").Trim().ToLowerInvariant())
            {
                case "lock": if (!NativeMethods.LockWorkStation()) throw new InvalidOperationException(UiText.T("系统未能锁定电脑", "Lock failed")); break;
                case "sleep": if (!NativeMethods.SetSuspendState(false, false, false)) throw new InvalidOperationException(UiText.T("系统未能进入睡眠", "Sleep failed")); break;
                case "show_desktop": NativeMethods.WinD(); break;
                case "minimize_all": NativeMethods.WinD(); break;
                case "mute": NativeMethods.KeyPress(0xAD); break;
                case "volume_up": NativeMethods.KeyPress(0xAF); break;
                case "volume_down": NativeMethods.KeyPress(0xAE); break;
                case "close_window": NativeMethods.CloseForegroundWindow(); break;
                case "task_manager": NativeMethods.CtrlShiftEsc(); break;
                default:
                    RunShellCommand(command);
                    break;
            }
        }

        private static void RunShellCommand(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
                throw new ArgumentException(UiText.T("系统命令为空", "Missing command"));

            if (command.IndexOf('\n') >= 0)
            {
                string script = Path.Combine(Path.GetTempPath(),
                    "tapisle_cmd_" + Guid.NewGuid().ToString("N") + ".cmd");
                File.WriteAllText(script, "@echo off\r\n" + command.Replace("\r\n", "\n").Replace("\n", "\r\n"));
                var process = Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c \"" + script + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                if (process != null)
                {
                    Task.Run(() =>
                    {
                        try { process.WaitForExit(); } catch { }
                        try { File.Delete(script); } catch { }
                    });
                }
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c " + command,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }

        public static void ExecuteWindow(string command)
        {
            IntPtr hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero) throw new InvalidOperationException(UiText.T("没有前台窗口", "No active window"));
            ExecuteWindow(hwnd, command);
        }

        internal static void ExecuteWindow(IntPtr hwnd, string command)
        {
            switch ((command ?? "").Trim().ToLowerInvariant())
            {
                case "maximize": NativeMethods.ShowWindow(hwnd, 3); break;
                case "minimize": NativeMethods.ShowWindow(hwnd, 6); break;
                case "left": NativeMethods.SnapWindow(hwnd, false); break;
                case "right": NativeMethods.SnapWindow(hwnd, true); break;
                case "center": NativeMethods.CenterWindow(hwnd); break;
                case "next_monitor": NativeMethods.MoveToNextMonitor(hwnd); break;
                default:
                    string raw = (command ?? "").Trim();
                    string key = raw.ToLowerInvariant().Replace(" ", "");
                    if (key == "win+left" || key == "left") { NativeMethods.SnapWindow(hwnd, false); break; }
                    if (key == "win+right" || key == "right") { NativeMethods.SnapWindow(hwnd, true); break; }
                    if (key == "win+up" || key == "maximize") { NativeMethods.ShowWindow(hwnd, 3); break; }
                    if (key == "win+down" || key == "minimize") { NativeMethods.ShowWindow(hwnd, 6); break; }
                    if (key == "win+center" || key == "center") { NativeMethods.CenterWindow(hwnd); break; }
                    if (key == "win+next_monitor" || key == "next_monitor") { NativeMethods.MoveToNextMonitor(hwnd); break; }
                    string[] parts = raw.Split(',');
                    int x, y, w, h;
                    if (parts.Length == 4 &&
                        int.TryParse(parts[0].Trim(), out x) &&
                        int.TryParse(parts[1].Trim(), out y) &&
                        int.TryParse(parts[2].Trim(), out w) &&
                        int.TryParse(parts[3].Trim(), out h) &&
                        w > 100 && h > 100)
                    {
                        NativeMethods.SetWindowRect(hwnd, x, y, w, h);
                        break;
                    }
                    throw new ArgumentException(UiText.T("未知窗口命令，可用：left/right/maximize/minimize/center/next_monitor、win+left 等，或 x,y,w,h", "Unknown layout. Use left/right/maximize/minimize/center/next_monitor, Win+arrow or x,y,w,h."));
            }
        }
    }

    internal static class NativeMethods
    {
        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        public static extern bool LockWorkStation();

        [DllImport("powrprof.dll", SetLastError = true)]
        public static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        private const uint KeyUp = 0x0002;

        public static void KeyPress(byte vk)
        {
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, KeyUp, UIntPtr.Zero);
        }

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vk);

        internal static async Task WaitForTriggerRelease(int key, CancellationToken token, Func<int,bool> down=null)
        {
            if (down==null) down=vk=>(GetAsyncKeyState(vk)&0x8000)!=0;
            var watch=Stopwatch.StartNew();
            while (down(key) || down(0x11) || down(0x12) || down(0x10) || down(0x5B) || down(0x5C))
            {
                if(watch.ElapsedMilliseconds>=2500)
                    throw new TimeoutException(UiText.T("快捷键仍被按住，已取消本次动作","Shortcut still held. Action cancelled."));
                await Task.Delay(10,token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
        }

        // INPUT's union must also fit MOUSEINPUT (8 bytes larger than KEYBDINPUT).
        [StructLayout(LayoutKind.Sequential)]
        internal struct KeyboardData {
            public ushort Key,Scan;
            public uint Flags,Time;
            public UIntPtr Extra;
            private uint padding1,padding2;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct KeyInput { public uint Type; public KeyboardData Data; }
        [DllImport("user32.dll",SetLastError=true)]
        private static extern uint SendInput(uint count,KeyInput[] events,int size);

        internal static KeyInput[] ComboEvents(string combo)
        {
            uint mods, key;
            string error;
            if (!HotkeyParser.TryParse(combo, out mods, out key, out error))
                throw new ArgumentException(error);
            var keys = new List<ushort>(5);
            if ((mods & HotkeyParser.ModControl) != 0) keys.Add(0x11);
            if ((mods & HotkeyParser.ModAlt) != 0) keys.Add(0x12);
            if ((mods & HotkeyParser.ModShift) != 0) keys.Add(0x10);
            if ((mods & HotkeyParser.ModWin) != 0) keys.Add(0x5B);
            keys.Add((ushort)key);
            var events=new KeyInput[keys.Count*2];
            for(int i=0;i<keys.Count;i++){
                ushort vk=keys[i];
                bool extended=(vk>=0x21 && vk<=0x28) || (vk>=0x2c && vk<=0x2e) ||
                    vk==0x5B || vk==0xA6 || vk==0xA7;
                var input=new KeyInput{Type=1,Data=new KeyboardData{Key=vk,Flags=extended?1u:0u}};
                events[i]=input;
                input.Data.Flags|=KeyUp;
                events[events.Length-i-1]=input;
            }
            return events;
        }

        public static void SendCombo(string combo)
        {
            var events=ComboEvents(combo);
            if (SendInput((uint)events.Length,events,Marshal.SizeOf(typeof(KeyInput)))!=events.Length)
                throw new InvalidOperationException(UiText.T("系统未接受按键组合，请检查目标窗口权限","Windows rejected the shortcut. Check target window permissions."));
        }

        public static void WinD()
        {
            keybd_event(0x5B, 0, 0, UIntPtr.Zero);
            keybd_event((byte)'D', 0, 0, UIntPtr.Zero);
            keybd_event((byte)'D', 0, KeyUp, UIntPtr.Zero);
            keybd_event(0x5B, 0, KeyUp, UIntPtr.Zero);
        }

        public static void CtrlShiftEsc()
        {
            keybd_event(0x11, 0, 0, UIntPtr.Zero);
            keybd_event(0x10, 0, 0, UIntPtr.Zero);
            keybd_event(0x1B, 0, 0, UIntPtr.Zero);
            keybd_event(0x1B, 0, KeyUp, UIntPtr.Zero);
            keybd_event(0x10, 0, KeyUp, UIntPtr.Zero);
            keybd_event(0x11, 0, KeyUp, UIntPtr.Zero);
        }

        public static void CloseForegroundWindow()
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd != IntPtr.Zero) PostMessage(hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero);
        }

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hwnd);

        private static void RestoreForLayout(IntPtr hwnd)
        {
            if (IsZoomed(hwnd) || IsIconic(hwnd)) ShowWindow(hwnd, 9);
        }

        public static void SnapWindow(IntPtr hwnd, bool right)
        {
            Rectangle area = Screen.FromHandle(hwnd).WorkingArea;
            int half = area.Width / 2;
            SetWindowRect(hwnd, right ? area.Left + half : area.Left, area.Top,
                right ? area.Width - half : half, area.Height);
        }

        public static void SetWindowRect(IntPtr hwnd, int x, int y, int width, int height)
        {
            RestoreForLayout(hwnd);
            if (!SetWindowPos(hwnd, IntPtr.Zero, x, y, width, height, 0x0044))
                throw new InvalidOperationException(UiText.T("无法调整目标窗口", "Cannot resize window"));
        }

        public static void CenterWindow(IntPtr hwnd)
        {
            RestoreForLayout(hwnd);
            RECT rect;
            if (!GetWindowRect(hwnd, out rect)) throw new InvalidOperationException(UiText.T("无法读取目标窗口尺寸", "Cannot read window size"));
            Rectangle area = Screen.FromHandle(hwnd).WorkingArea;
            int width = Math.Max(400, rect.Right - rect.Left);
            int height = Math.Max(300, rect.Bottom - rect.Top);
            int x = area.Left + (area.Width - width) / 2;
            int y = area.Top + (area.Height - height) / 2;
            SetWindowRect(hwnd, x, y, width, height);
        }

        public static void MoveToNextMonitor(IntPtr hwnd)
        {
            Screen current = Screen.FromHandle(hwnd);
            var screens = Screen.AllScreens;
            if (screens.Length < 2) throw new InvalidOperationException(UiText.T("未检测到第二台显示器", "No second display"));
            int index = Array.IndexOf(screens, current);
            Screen next = screens[(index + 1) % screens.Length];
            Rectangle target = next.WorkingArea;
            SetWindowRect(hwnd, target.Left + 40, target.Top + 40,
                Math.Min(1000, target.Width - 80), Math.Min(700, target.Height - 80));
        }
    }
}
