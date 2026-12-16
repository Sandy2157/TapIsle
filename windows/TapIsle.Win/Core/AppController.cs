using System;
using System.IO;
using System.Text;

namespace TapIsle.Core
{
    internal sealed class AppController : IDisposable
    {
        private readonly object _logGate = new object();
        private bool _started;
        private bool _disposed;

        public AppSettings Settings { get; private set; }
        public PairStore Pairs { get; private set; }
        public ClipboardManager Clipboard { get; private set; }
        public LinkServer Server { get; private set; }
        public DiscoveryResponder Discovery { get; private set; }
        public BleCentral Ble { get; private set; }
        public ApkShareServer ApkShare { get; private set; }
        public WebRemoteServer WebRemote { get; private set; }

        public event Action<string> LogReceived;
        public event Action PeersChanged;
        public event Action<FileTransferInfo> TransferChanged;
        public event Action<string, string> FileReceived;
        public event Action<string> ClipboardFromPhone;
        public event Action<string> PhoneTextReceived;
        public event Func<string, bool> HotkeyRequested;
        public event Func<string, string, bool> ActionCommandRequested;

        public AppController(AppSettings settings)
        {
            Settings = settings;
            Pairs = new PairStore();
            Log.Message += OnLog;
            Log.Info("TapIsle " + Protocol.Version + UiText.T(" 启动", " started"));
        }

        public bool IsRunning { get { return _started; } }

        public void Start()
        {
            if (_started) return;
            Settings.EnsureReceiveFolder();
            // Never reuse the pairing code from a previous run; already paired
            // phones keep their tokens, only a new first-time pair needs this code.
            Settings.PairCode = AppSettings.NewPairCode();
            Settings.Save();
            try
            {
                Directory.CreateDirectory(Settings.ReceiveFolder);
            }
            catch (Exception ex)
            {
                Log.Warn(UiText.T("接收文件夹当前不可写，文件接收可能失败: ", "Download folder not writable: ") + ex.Message);
            }
            // Clipboard/keystroke service is local; keep it alive across network
            // stop/start so hotkeys and the 互联 page buttons keep working.
            if (Clipboard == null) Clipboard = new ClipboardManager();
            _started = true;
            if (Settings.ShowLinkPage) StartNetwork();
            else Log.Info(UiText.T("互联页已隐藏：不启动 TCP/UDP/HTTP/BLE，仅运行本地快捷键", "Devices hidden. Local shortcuts only."));
        }

        public void StartNetwork()
        {
            if (!_started || Server != null) return;
            try
            {
                Server = new LinkServer(Settings, Pairs, Clipboard);
                Server.PeersChanged += OnPeersChanged;
                Server.TransferChanged += OnTransferChanged;
                Server.FileReceived += OnFileReceived;
                Server.ClipboardFromPhone += OnClipboardFromPhone;
                Server.PhoneTextReceived += OnPhoneTextReceived;
                Server.HotkeyRequested = id => HotkeyRequested != null && HotkeyRequested(id);
                Server.ActionCommandRequested = (type, arg) => ActionCommandRequested != null && ActionCommandRequested(type, arg);
                Server.Start();
                Discovery = new DiscoveryResponder(Settings);
                Discovery.Start();
                ApkShare = new ApkShareServer();
                ApkShare.Start();
                WebRemote = new WebRemoteServer(Settings);
                WebRemote.TextFromWeb = text =>
                {
                    try
                    {
                        if (Clipboard != null)
                        {
                            var ignored = Clipboard.SetTextAsync(text);
                        }
                    }
                    catch { }
                };
                WebRemote.Start();
                if (Settings.BleEnabled)
                {
                    Ble = new BleCentral(Server, Pairs, Settings);
                    try { Ble.Start(); }
                    catch (Exception ex) { Log.Warn(UiText.T("BLE 初始化失败: ", "BLE init failed: ") + ex.Message); }
                }
            }
            catch (Exception ex)
            {
                Log.Warn(UiText.T("互联服务启动失败: ", "Connection failed: ") + ex.Message);
                StopNetwork();
            }
        }

        public void StopNetwork()
        {
            try { if (Ble != null) Ble.Dispose(); } catch { }
            try { if (WebRemote != null) WebRemote.Dispose(); } catch { }
            try { if (ApkShare != null) ApkShare.Dispose(); } catch { }
            try { if (Discovery != null) Discovery.Dispose(); } catch { }
            try { if (Server != null) Server.Dispose(); } catch { }
            Ble = null;
            ApkShare = null;
            WebRemote = null;
            Discovery = null;
            Server = null;
        }

        public void ApplyNetworkSetting()
        {
            if (!_started) return;
            if (Settings.ShowLinkPage)
            {
                if (Server == null) StartNetwork();
                else { try { Server.BroadcastConfig(); } catch { } }
            }
            else if (Server != null)
            {
                Log.Info(UiText.T("已关闭互联监听（显示互联页未勾选）", "Device services off"));
                StopNetwork();
            }
        }

        public void Stop()
        {
            if (!_started) return;
            _started = false;
            StopNetwork();
            Log.Info(UiText.T("TapIsle 已停止", "TapIsle stopped"));
        }

        public void Restart()
        {
            Stop();
            Start();
        }

        public string PairCode
        {
            get { return Settings.PairCode; }
        }

        public void ResetPairing()
        {
            Pairs.Clear();
            if (Server != null)
            {
                foreach (var peer in Server.Peers)
                {
                    try { peer.Close(); } catch { }
                }
            }
            Settings.PairCode = AppSettings.NewPairCode();
            Settings.Save();
            // Invalidate web console sessions as well, otherwise a logged-in
            // browser would stay authenticated after a pairing reset.
            WebSessions.Clear();
            if (Server != null) Server.ClearWebBlock();
            Log.Info(UiText.T("已重置配对码并清空全部配对设备（网页会话已失效）", "Pairings and web sessions cleared"));
        }

        public void RotatePairCode()
        {
            string next;
            do { next = AppSettings.NewPairCode(); } while (next == Settings.PairCode);
            Settings.PairCode = next;
        }

        public void SaveSettings()
        {
            Settings.Normalize();
            Settings.Save();
            ApplyNetworkSetting();
            try { if (Server != null) Server.BroadcastConfig(); } catch { }
        }

        public void NotifyAppsChanged()
        {
            Settings.Save();
            try { if (Server != null) Server.BroadcastApps(); } catch { }
        }

        public void RestartBle()
        {
            if (!_started || Server == null) return;
            try { if (Ble != null) Ble.Dispose(); } catch { }
            Ble = null;
            if (!Settings.BleEnabled) return;
            try
            {
                Ble = new BleCentral(Server, Pairs, Settings);
                Ble.Start();
            }
            catch (Exception ex)
            {
                Log.Warn(UiText.T("BLE 重启失败: ", "BLE restart failed: ") + ex.Message);
            }
        }

        internal static void UpdateStartup(string exe, bool enabled, Func<string> read, Action<string> write)
        {
            string expected = enabled ? "\"" + exe + "\" --minimized" : null;
            if (string.Equals(read(),expected,StringComparison.OrdinalIgnoreCase)) return;
            write(expected);
            if (!string.Equals(read(),expected,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(UiText.T("无法确认 Windows 启动项是否已保存。", "Could not verify startup."));
        }

        private const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ApprovalPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        internal static bool IsPreviousEntry(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return false;
            const string suffix = "\" --minimized";
            return command.Length > suffix.Length + 1 && command.StartsWith("\"") && command.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetFileName(command.Substring(1,command.Length-suffix.Length-1)),
                    "KeyDeck.exe",StringComparison.OrdinalIgnoreCase);
        }

        // Read the Windows preference only. Never write the OS approval value.
        private static bool Paused(string name)
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ApprovalPath)) {
                var bytes = key?.GetValue(name) as byte[];
                return bytes != null && bytes.Length >= 4 && (bytes[0] == 1 || bytes[0] == 3 || bytes[0] == 7);
            }
        }

        internal static string PausedEntry()
        {
            try {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunPath)) {
                    string name = key?.GetValue("TapIsle") != null ? "TapIsle" :
                        IsPreviousEntry(key?.GetValue("KeyDeck") as string) ? "KeyDeck" : null;
                    return name != null && Paused(name) ? name : null;
                }
            } catch { return null; }
        }

        internal static string StartupState()
        {
            try {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunPath)) {
                    string name = key?.GetValue("TapIsle") != null ? "TapIsle" :
                        IsPreviousEntry(key?.GetValue("KeyDeck") as string) ? "KeyDeck" : null;
                    if (name == null) return UiText.T("打开系统启动项", "Open Startup Apps");
                    if (Paused(name)) return UiText.T("系统启动项 · 检查 ", "Startup Apps · Check ") + name;
                    string expected = "\"" + System.Windows.Forms.Application.ExecutablePath + "\" --minimized";
                    return string.Equals(expected,key.GetValue(name) as string,StringComparison.OrdinalIgnoreCase)
                        ? UiText.T("系统启动项 · 已注册","Startup Apps · Registered") : UiText.T("路径待更新","Path changed");
                }
            } catch { return UiText.T("查看系统启动项","Check Startup Apps"); }
        }

        public bool ApplyStartupSetting(bool enabled)
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunPath))
                {
                    if (key == null) throw new InvalidOperationException(UiText.T("无法打开启动项","Startup entry unavailable"));
                    bool legacy = IsPreviousEntry(key.GetValue("KeyDeck") as string);
                    // Retain a disabled entry under its original key until enabled in Windows.
                    string name = legacy && key.GetValue("TapIsle") == null && Paused("KeyDeck") ? "KeyDeck" : "TapIsle";
                    var exe = System.Windows.Forms.Application.ExecutablePath;
                    if (enabled && (!File.Exists(exe) || exe.Length + 14 > 260))
                        throw new InvalidOperationException(UiText.T("请将程序移到较短的固定路径","Choose a shorter permanent path"));
                    UpdateStartup(exe, enabled, () => key.GetValue(name) as string,
                        value => {
                            if (value == null) key.DeleteValue(name,false);
                            else key.SetValue(name,value,Microsoft.Win32.RegistryValueKind.String);
                        });
                    if (legacy && name != "KeyDeck") key.DeleteValue("KeyDeck",false);
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn(UiText.T("设置开机启动失败: ", "Startup setting failed: ") + ex.Message);
                return false;
            }
        }

        public async System.Threading.Tasks.Task SendClipboardToPhoneAsync(string text)
        {
            if (Server == null) return;
            Server.BroadcastClipboard(text, true);
            Log.Info(UiText.T("已把电脑剪贴板发送到手机 (", "Sent PC clipboard (") + (text == null ? 0 : text.Length) + UiText.T(" 字符)", " chars)"));
            await System.Threading.Tasks.Task.FromResult(0);
        }

        private void OnLog(string line)
        {
            var handler = LogReceived;
            if (handler != null)
            {
                try { handler(line); } catch { }
            }
            try
            {
                lock (_logGate)
                {
                    string path = AppPaths.File("tapisle.log");
                    var info = new FileInfo(path);
                    if (info.Exists && info.Length > 1024 * 1024)
                    {
                        string old = path + ".1";
                        try { if (File.Exists(old)) File.Delete(old); File.Move(path, old); } catch { }
                    }
                    File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch { }
        }

        private void OnPeersChanged()
        {
            try { if (Ble != null) Ble.RefreshWifiState(); } catch { }
            var handler = PeersChanged;
            if (handler != null) { try { handler(); } catch { } }
        }

        private void OnTransferChanged(FileTransferInfo info)
        {
            var handler = TransferChanged;
            if (handler != null) { try { handler(info); } catch { } }
        }

        private void OnFileReceived(string path, string peer)
        {
            var handler = FileReceived;
            if (handler != null) { try { handler(path, peer); } catch { } }
        }

        private void OnClipboardFromPhone(string text)
        {
            var handler = ClipboardFromPhone;
            if (handler != null) { try { handler(text); } catch { } }
        }

        private void OnPhoneTextReceived(string text)
        {
            var handler = PhoneTextReceived;
            if (handler != null) { try { handler(text); } catch { } }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
            try { if (Clipboard != null) Clipboard.Dispose(); } catch { }
            Clipboard = null;
            Log.Message -= OnLog;
        }
    }
}
