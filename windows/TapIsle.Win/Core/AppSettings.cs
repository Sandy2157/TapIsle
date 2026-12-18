using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace TapIsle.Core
{
    internal static class AppPaths
    {
        public static readonly string DataDir = ResolveDataDir();

        public static bool IsFallbackDataDir
        {
            get
            {
                if (!string.IsNullOrWhiteSpace((Environment.GetEnvironmentVariable("TAPISLE_DATA") ?? Environment.GetEnvironmentVariable("DESKLINK_DATA")))) return false;
                string normal = Profile(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
                try
                {
                    return !string.Equals(Path.GetFullPath(DataDir), Path.GetFullPath(normal), StringComparison.OrdinalIgnoreCase);
                }
                catch { return true; }
            }
        }

        // Reuse an existing profile in place. This also keeps paired devices and backups together.
        private static string Profile(string root)
        {
            var current = Path.Combine(root, "TapIsle");
            var legacy = Path.Combine(root, "DeskLink");
            if (!System.IO.File.Exists(Path.Combine(current, "settings.json")) &&
                (System.IO.File.Exists(Path.Combine(legacy, "settings.json")) ||
                 System.IO.File.Exists(Path.Combine(legacy, "devices.json")))) return legacy;
            return current;
        }

        private static string ResolveDataDir()
        {
            var candidates = new List<string>();
            string custom = (Environment.GetEnvironmentVariable("TAPISLE_DATA") ?? Environment.GetEnvironmentVariable("DESKLINK_DATA"));
            if (!string.IsNullOrWhiteSpace(custom)) candidates.Add(custom);
            candidates.Add(Profile(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)));
            candidates.Add(Profile(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));
            candidates.Add(Path.Combine(Path.GetTempPath(), "TapIsle"));
            try { candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TapIsleData")); } catch { }

            foreach (string candidate in candidates)
            {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                if (CanWriteToFolder(candidate)) return candidate;
            }
            return Path.Combine(Path.GetTempPath(), "TapIsle");
        }

        public static string File(string name)
        {
            Directory.CreateDirectory(DataDir);
            return Path.Combine(DataDir, name);
        }

        public static string DefaultReceiveFolder
        {
            get
            {
                string custom = (Environment.GetEnvironmentVariable("TAPISLE_RECEIVE") ?? Environment.GetEnvironmentVariable("DESKLINK_RECEIVE"));
                if (!string.IsNullOrWhiteSpace(custom)) return custom;
                string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrWhiteSpace(user)) return Path.Combine(user, "Downloads", "TapIsle");
                return Path.Combine(Path.GetTempPath(), "TapIsle");
            }
        }

        public static bool CanWriteToFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) return false;
            string probe = null;
            try
            {
                Directory.CreateDirectory(folder);
                probe = Path.Combine(folder, ".tapisle-write-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.WriteByte(1);
                }
                System.IO.File.Delete(probe);
                probe = null;
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (probe != null)
                {
                    try { if (System.IO.File.Exists(probe)) System.IO.File.Delete(probe); } catch { }
                }
            }
        }

        private static readonly object WriteGate = new object();

        /// <summary>Writes text to disk atomically (temp file + replace), keeping a .bak copy.</summary>
        public static void AtomicWrite(string path, string text)
        {
            // Settings can be saved from the UI timer and from the network thread
            // at the same time; serialize writes and use a unique temp file.
            lock (WriteGate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
                try
                {
                    System.IO.File.WriteAllText(tmp, text, new UTF8Encoding(false));
                    bool replaced = false;
                    try
                    {
                        if (System.IO.File.Exists(path))
                        {
                            System.IO.File.Replace(tmp, path, path + ".bak", true);
                            replaced = true;
                        }
                    }
                    catch { }
                    if (!replaced) System.IO.File.Copy(tmp, path, true);
                }
                finally
                {
                    try { if (System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp); } catch { }
                }
            }
        }

        /// <summary>Moves a damaged settings/devices file aside so it can be recovered manually.</summary>
        public static void Quarantine(string path)
        {
            try
            {
                if (!System.IO.File.Exists(path)) return;
                string bad = path + ".bad-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                System.IO.File.Move(path, bad);
                Log.Warn(UiText.T("已保留损坏的文件: ", "Kept damaged file: ") + bad);
            }
            catch { }
        }

        public static string FindWritableReceiveFolder(string preferred)
        {
            var candidates = new List<string>();
            void Add(string value)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                string full;
                try { full = Path.GetFullPath(value.Trim()); } catch { return; }
                if (!candidates.Exists(c => string.Equals(c, full, StringComparison.OrdinalIgnoreCase)))
                    candidates.Add(full);
            }

            Add(preferred);
            Add(DefaultReceiveFolder);
            Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "TapIsle"));
            Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "TapIsle"));
            Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TapIsle", "received"));
            Add(Path.Combine(Path.GetTempPath(), "TapIsle", "received"));
            Add(Path.Combine(DataDir, "received"));

            foreach (string candidate in candidates)
            {
                if (CanWriteToFolder(candidate)) return candidate;
            }
            return null;
        }
    }

    internal sealed class HotkeyGroup
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = UiText.T("默认分组", "Default");
        public bool Enabled { get; set; } = true;
        public override string ToString() { return Name; }
    }

    internal sealed class AppSettings
    {
        public int Port { get; set; }
        public bool RequirePairing { get; set; }
        [System.Web.Script.Serialization.ScriptIgnore]
        public string PairCode { get; set; }
        public string ServerName { get; set; }
        public bool AutoClipboardPush { get; set; }
        public bool AutoClipboardSync { get; set; }
        public string ReceiveFolder { get; set; }
        public bool BleEnabled { get; set; }
        public bool MinimizeToTray { get; set; }
        public bool ShowLinkPage { get; set; }
        public string Language { get; set; } = "system";
        public bool AcrylicBlur { get; set; }
        public string DefaultConnectMode { get; set; }
        public bool RunAtStartup { get; set; }
        public bool StartMinimized { get; set; }
        public bool FirewallPrompted { get; set; }
        public bool AutoCheckUpdates { get; set; }
        public string LastSeenVersion { get; set; }
        public List<AppEntry> Apps { get; set; }
        public List<HotkeyGroup> Groups { get; set; } = new List<HotkeyGroup> { new HotkeyGroup() };
        public bool GroupActive(HotkeyBinding h)
        {
            return h != null && (h.Protected || Groups.Any(g => g.Enabled &&
                (g.Id == h.GroupId || (string.IsNullOrEmpty(h.GroupId) && g == Groups[0]))));
        }
        public bool Active(HotkeyBinding h) { return GroupActive(h) && h.Enabled; }
        public List<SmartRule> Rules { get; set; } = new List<SmartRule>();
        public bool RulesPaused { get; set; }
        public List<HotkeyBinding> Hotkeys { get; set; }

        public AppSettings()
        {
            Port = Protocol.DefaultPort;
            RequirePairing = true;
            PairCode = NewPairCode();
            ServerName = Environment.MachineName;
            AutoClipboardPush = false;
            AutoCheckUpdates = true;
            AutoClipboardSync = false;
            ReceiveFolder = AppPaths.DefaultReceiveFolder;
            BleEnabled = true;
            MinimizeToTray = true;
            ShowLinkPage = true;
            AcrylicBlur = false;
            DefaultConnectMode = "app";
            StartMinimized = false;
            RunAtStartup = false;
            LastSeenVersion = "";
            Apps = new List<AppEntry>();
            Hotkeys = new List<HotkeyBinding>();
        }

        public static string NewPairCode()
        {
            byte[] bytes = new byte[4];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            int value = (BitConverter.ToInt32(bytes, 0) & 0x7fffffff) % 1000000;
            return value.ToString("D6");
        }

        public static AppSettings Load()
        {
            try
            {
                string path = AppPaths.File("settings.json");
                if (File.Exists(path))
                {
                    var loaded = Json.ParseObject(File.ReadAllText(path, Encoding.UTF8));
                    if (loaded != null)
                    {
                        var s = new AppSettings();
                        s.Port = Json.Int(loaded, "Port", s.Port);
                        s.RequirePairing = Json.Bool(loaded, "RequirePairing", s.RequirePairing);
                        s.ServerName = Json.Str(loaded, "ServerName", s.ServerName);
                        // Automatic clipboard sync is intentionally disabled; text transfer is manual.
                        s.AutoClipboardSync = false;
                        s.AutoClipboardPush = false;
                        s.ReceiveFolder = Json.Str(loaded, "ReceiveFolder", s.ReceiveFolder);
                        s.BleEnabled = Json.Bool(loaded, "BleEnabled", s.BleEnabled);
                        s.MinimizeToTray = Json.Bool(loaded, "MinimizeToTray", s.MinimizeToTray);
                        s.ShowLinkPage = Json.Bool(loaded, "ShowLinkPage", true);
                        s.Language = Json.Str(loaded, "Language", "system");
                        UiText.Configure(s.Language);
                        s.AcrylicBlur = Json.Bool(loaded, "AcrylicBlur", false);
                        s.DefaultConnectMode = Json.Str(loaded, "DefaultConnectMode", "app");
                        s.RunAtStartup = Json.Bool(loaded, "RunAtStartup", s.RunAtStartup);
                        s.StartMinimized = Json.Bool(loaded, "StartMinimized", s.StartMinimized);
                        s.LastSeenVersion = Json.Str(loaded, "LastSeenVersion", "");
                        s.Apps = Json.List<AppEntry>(loaded, "Apps") ?? new List<AppEntry>();
                        s.Groups = Json.List<HotkeyGroup>(loaded, "Groups") ?? s.Groups;
                        s.Hotkeys = Json.List<HotkeyBinding>(loaded, "Hotkeys") ?? new List<HotkeyBinding>();
                        s.Rules = Json.List<SmartRule>(loaded,"Rules") ?? new List<SmartRule>();
                        s.RulesPaused = Json.Bool(loaded,"RulesPaused",false);
                        s.Normalize();
                        return s;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn(UiText.T("读取设置失败，使用默认值: ", "Settings unavailable. Using defaults: ") + ex.Message);
                AppPaths.Quarantine(AppPaths.File("settings.json"));
            }
            var fresh = new AppSettings();
            fresh.Normalize();
            fresh.Save();
            return fresh;
        }

        public bool EnsureReceiveFolder()
        {
            string previous = ReceiveFolder;
            string resolved = AppPaths.FindWritableReceiveFolder(ReceiveFolder);
            if (resolved == null)
            {
                Log.Warn(UiText.T("没有找到可写的接收文件夹，文件接收暂时不可用；连接和剪贴板不受影响", "No writable download folder. File reception unavailable."));
                return false;
            }
            ReceiveFolder = resolved;
            bool changed = false;
            try
            {
                changed = !string.IsNullOrEmpty(previous) &&
                          !string.Equals(Path.GetFullPath(previous), Path.GetFullPath(resolved), StringComparison.OrdinalIgnoreCase);
            }
            catch { changed = true; }
            if (changed) Log.Warn(UiText.T("原接收文件夹不可写，已改用 ", "Folder not writable. Using ") + ReceiveFolder);
            return true;
        }

        public void Normalize()
        {
            if (Port < 1024 || Port > 65500) Port = Protocol.DefaultPort;
            // Start-minimized is a one-shot command line flag (used by the startup
            // registry entry), never a persisted setting; clear stale values.
            StartMinimized = false;
            if (string.IsNullOrWhiteSpace(PairCode) || PairCode.Length != 6) PairCode = NewPairCode();
            if (string.IsNullOrWhiteSpace(ServerName)) ServerName = Environment.MachineName;
            if (string.IsNullOrWhiteSpace(ReceiveFolder)) ReceiveFolder = AppPaths.DefaultReceiveFolder;
            if (DefaultConnectMode != "web" && DefaultConnectMode != "app") DefaultConnectMode = "app";
            if (Apps == null) Apps = new List<AppEntry>();
            Apps.RemoveAll(a => a == null || string.IsNullOrWhiteSpace(a.Target));
            foreach (var app in Apps)
            {
                if (string.IsNullOrWhiteSpace(app.Id)) app.Id = Guid.NewGuid().ToString("N");
                if (string.IsNullOrWhiteSpace(app.Label)) app.Label = UiText.T("应用", "App");
            }
            if (Rules == null) Rules = new List<SmartRule>();
            Rules.RemoveAll(r=>r==null);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var r in Rules)
            {
                if (string.IsNullOrWhiteSpace(r.Id) || !ids.Add(r.Id)) {
                    r.Id=Guid.NewGuid().ToString("N"); r.Enabled=false; ids.Add(r.Id);
                }
                if(r.Actions==null || r.Conditions==null || r.Actions.Contains(null) || r.Conditions.Contains(null))
                {
                    r.Enabled=false;
                    r.Actions=(r.Actions ?? new List<HotkeyAction>()).Where(a=>a!=null).ToList();
                    r.Conditions=(r.Conditions ?? new List<RuleCondition>()).Where(c=>c!=null).ToList();
                }
            }
            if (Groups == null) Groups = new List<HotkeyGroup>();
            var seen = new HashSet<string>();
            Groups.RemoveAll(g => g == null || string.IsNullOrWhiteSpace(g.Id) || !seen.Add(g.Id));
            if (Groups.Count == 0) Groups.Add(new HotkeyGroup());
            if (Hotkeys == null) Hotkeys = new List<HotkeyBinding>();
            Hotkeys.RemoveAll(h => h == null);
            if (!Hotkeys.Any(h => string.Equals(h.Label, "防循环卡死", StringComparison.OrdinalIgnoreCase)))
            {
                var emergency = new HotkeyBinding
                {
                    Label = "防循环卡死",
                    Combo = "win+esc",
                    Enabled = true,
                    Protected = true,
                    Actions = new List<HotkeyAction> { new HotkeyAction("disable_hotkey", "__all__") }
                };
                Hotkeys.Add(emergency);
            }
            foreach (var hotkey in Hotkeys)
            {
                if (string.IsNullOrWhiteSpace(hotkey.Id)) hotkey.Id = Guid.NewGuid().ToString("N");
                if (hotkey.Protected || string.Equals(hotkey.Label, "防循环卡死", StringComparison.OrdinalIgnoreCase))
                {
                    hotkey.Protected = true;
                    hotkey.Label = "防循环卡死";
                    hotkey.Enabled = true;
                }
                if (hotkey.Protected) hotkey.GroupId = null;
                else if (!seen.Contains(hotkey.GroupId)) hotkey.GroupId = Groups[0].Id;
                if (string.IsNullOrWhiteSpace(hotkey.Label)) hotkey.Label = UiText.T("快捷键", "Shortcut");
                if (hotkey.Actions == null) hotkey.Actions = new List<HotkeyAction>();
                foreach (var action in hotkey.Actions)
                {
                    // Former exclusive-enable actions now only enable the named group.
                    if (action?.Type == "enable_hotkey" && action.Arg != null &&
                        action.Arg.StartsWith("onlyg:", StringComparison.Ordinal))
                        action.Arg = "group:" + action.Arg.Substring(6);
                    if (action != null && string.Equals(action.Type, "paste", StringComparison.OrdinalIgnoreCase))
                    {
                        action.Type = "key";
                        action.Arg = "ctrl+v";
                    }
                }
            }
            EnsureReceiveFolder();
        }

        public void Save() { TrySave(); }

        internal bool TrySave()
        {
            try
            {
                AppPaths.AtomicWrite(AppPaths.File("settings.json"), Json.Serialize(this));
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn(UiText.T("保存设置失败: ", "Save failed: ") + ex.Message);
                return false;
            }
        }
    }
}
