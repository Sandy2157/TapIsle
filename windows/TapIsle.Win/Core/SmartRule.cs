using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using static TapIsle.UiText;

namespace TapIsle.Core
{
    internal sealed class RuleCondition
    {
        public string Kind { get; set; } = "ac";
        public string Op { get; set; } = "yes";
        public string Value { get; set; } = "";
        public string End { get; set; } = "";
    }

    // Only user-authored fields are persisted. Event baselines and running jobs are session-local.
    internal sealed class SmartRule
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Label { get; set; } = "";
        public bool Enabled { get; set; }
        public string Trigger { get; set; } = "focus";
        public string Target { get; set; } = "";
        public int Days { get; set; } = 127;
        public int Cooldown { get; set; } = 10;
        public bool Any { get; set; }
        public List<RuleCondition> Conditions { get; set; } = new List<RuleCondition>();
        public List<HotkeyAction> Actions { get; set; } = new List<HotkeyAction>();
    }

    internal sealed class RuleOption
    {
        public readonly string Key, Name, Input;
        public readonly int Cost;
        public RuleOption(string key, string name, string input = "", int cost = 0)
        { Key = key; Name = name; Input = input; Cost = cost; }
        public override string ToString() => Name;
    }

    internal static class RuleCatalog
    {
        public static readonly RuleOption[] Triggers = {
            new RuleOption("focus", T("应用获得焦点","App gains focus"), "app", cost: 2),
            new RuleOption("blur", T("应用失去焦点","App loses focus"), "app", cost: 2),
            new RuleOption("start", T("应用启动","App starts"), "app", cost: 3),
            new RuleOption("exit", T("应用退出","App exits"), "app", cost: 3),
            new RuleOption("time", T("到达指定时间","Scheduled time"), "time", cost: 1),
            new RuleOption("lock", T("电脑锁屏","PC locks"), cost: 1),
            new RuleOption("unlock", T("电脑解锁","PC unlocks"), cost: 1),
            new RuleOption("resume", T("电脑从睡眠恢复","PC wakes up"), cost: 1),
            new RuleOption("ac", T("接入电源","Power connected"), cost: 1),
            new RuleOption("dc", T("断开电源","Power disconnected"), cost: 1),
            new RuleOption("low", T("电量降至或低于","Battery falls to or below"), "%", cost: 2),
            new RuleOption("high", T("电量升至或高于","Battery rises to or above"), "%", cost: 2),
            new RuleOption("network", T("网络地址变化","Network address changes"), cost: 2),
            new RuleOption("wifi", T("连接 Wi-Fi","Wi-Fi connects"), cost: 2),
            new RuleOption("noWifi", T("断开 Wi-Fi","Wi-Fi disconnects"), cost: 2),
            new RuleOption("display", T("显示器数量变化","Display count changes"), cost: 1),
            new RuleOption("connect", T("设备连接","Device connects"), cost: 1),
            new RuleOption("disconnect", T("设备断开","Device disconnects"), cost: 1),
            new RuleOption("groupOn", T("分组开启","Group enabled"), "group", cost: 1),
            new RuleOption("groupOff", T("分组停用","Group disabled"), "group", cost: 1),
            new RuleOption("launch", T("TapIsle 启动","TapIsle starts"), cost: 1)
        };
        public static readonly RuleOption[] Fields = {
            new RuleOption("ac", T("接入电源","Plugged in"), cost: 1),
            new RuleOption("charging", T("正在充电","Charging"), cost: 1),
            new RuleOption("battery", T("电池电量","Battery"), "%", cost: 1),
            new RuleOption("time", T("当前时间","Local time"), "time", cost: 1),
            new RuleOption("day", T("星期","Day of week"), "day", cost: 1),
            new RuleOption("running", T("应用正在运行","App is running"), "app", cost: 3),
            new RuleOption("front", T("应用处于前台","App in front"), "app", cost: 2),
            new RuleOption("group", T("分组已开启","Group is enabled"), "group", cost: 1),
            new RuleOption("enabled", T("快捷键自身开启","Shortcut switch on"), "key", cost: 1),
            new RuleOption("active", T("快捷键及分组开启","Shortcut + group on"), "key", cost: 1),
            new RuleOption("wifi", T("已连接 Wi-Fi","Wi-Fi connected"), cost: 2),
            new RuleOption("ethernet", T("已连接以太网","Ethernet connected"), cost: 2),
            new RuleOption("lan", T("有可用网络接口","Network available"), cost: 2),
            new RuleOption("web", T("有网页连接","Web client online"), cost: 2),
            new RuleOption("peers", T("已连接设备数","Connected devices"), "#", cost: 2),
            new RuleOption("displays", T("显示器数量","Display count"), "#", cost: 1),
            new RuleOption("memory", T("内存使用率","Memory usage"), "%", cost: 2),
            new RuleOption("free", T("可用内存","Free memory"), "MB", cost: 2),
            new RuleOption("uptime", T("开机时长","Uptime"), "min", cost: 1),
            new RuleOption("idle", T("电脑空闲时间","Idle time"), "min", cost: 1)
        };
        public static readonly RuleOption[] Compare = {
            new RuleOption("ge","≥"), new RuleOption("le","≤"), new RuleOption("gt",">"), new RuleOption("lt","<"),
            new RuleOption("eq","="), new RuleOption("ne","≠"), new RuleOption("in",T("介于","Between")), new RuleOption("out",T("不介于","Outside"))
        };
        public static readonly RuleOption[] YesNo = { new RuleOption("yes",T("是","Yes")), new RuleOption("no",T("否","No")) };
        public static readonly RuleOption[] Week = {
            new RuleOption("127",T("每天","Every day")), new RuleOption("62",T("周一至周五","Mon – Fri")), new RuleOption("65",T("周末","Weekend")),
            new RuleOption("2",T("周一","Monday")),new RuleOption("4",T("周二","Tuesday")),new RuleOption("8",T("周三","Wednesday")),
            new RuleOption("16",T("周四","Thursday")),new RuleOption("32",T("周五","Friday")),new RuleOption("64",T("周六","Saturday")),
            new RuleOption("1",T("周日","Sunday"))
        };
        public static bool Range(string op) => op == "in" || op == "out";
        public static bool Numeric(string input) => input == "%" || input == "#" || input == "MB" || input == "min" || input == "time";
        public static string ProcessKey(string text)
        {
            var name = (text ?? "").Trim().Trim('"');
            name = name.Substring(Math.Max(name.LastIndexOf('\\'), name.LastIndexOf('/')) + 1);
            return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
        }
        // One parser for the editor, stored rules and the scheduler. Never round a bad time.
        internal static int? TimeMinutes(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string s = new string(text.Trim().Replace('：', ':').Select(c =>
                c >= '０' && c <= '９' ? (char)('0' + c - '０') : c).ToArray());
            int split = s.IndexOf(':');
            if (split < 0 && (s.Length == 3 || s.Length == 4))
            {
                if (s.Any(c=>c<'0' || c>'9')) return null;
                split = s.Length - 2;
                s = s.Insert(split, ":");
            }
            string hour = split < 0 ? s : s.Substring(0, split).TrimEnd();
            string minute = split < 0 ? "00" : s.Substring(split + 1).TrimStart();
            if (hour.Length < 1 || hour.Length > 2 || minute.Length < 1 || minute.Length > 2 ||
                !int.TryParse(hour, NumberStyles.None, CultureInfo.InvariantCulture, out int h) || h > 23 ||
                !int.TryParse(minute, NumberStyles.None, CultureInfo.InvariantCulture, out int m) || m > 59) return null;
            return h * 60 + m;
        }
        internal static string FormatTime(string text)
        {
            int? minutes = TimeMinutes(text);
            return minutes.HasValue ? string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", minutes.Value / 60, minutes.Value % 60)
                : (text ?? "").Trim();
        }
        public static int? Number(string value, string input)
        {
            if (input == "time") return TimeMinutes(value);
            int n;
            return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out n) && (input != "%" || n <= 100) ? (int?)n : null;
        }

        public static RuleOption[] Targets(AppSettings settings, string input)
        {
            if (input == "group") return settings.Groups.Select(g => new RuleOption(g.Id,g.Name)).ToArray();
            if (input == "key") return settings.Hotkeys.Where(h => !h.Protected).Select(h => new RuleOption(h.Id,h.Label)).ToArray();
            return Week;
        }

        public static string Describe(SmartRule rule, AppSettings settings)
        {
            var trigger = Triggers.FirstOrDefault(x => x.Key == rule.Trigger);
            if (trigger == null) return T("未知事件","Unknown event");
            string target = rule.Target;
            if (trigger.Input == "group") target = settings.Groups.FirstOrDefault(g=>g.Id == target)?.Name ?? T("分组已删除","Deleted group");
            if (trigger.Input == "time") target = Week.FirstOrDefault(w=>w.Key == rule.Days.ToString())?.Name + " " + FormatTime(target);
            if (trigger.Input == "%") target += "%";
            return trigger.Name + (trigger.Input.Length == 0 ? "" : " · " + target);
        }

        public static string Validate(SmartRule rule, AppSettings settings)
        {
            if (string.IsNullOrWhiteSpace(rule.Label)) return T("请填写名称","Enter a name.");
            var trigger = Triggers.FirstOrDefault(x=>x.Key==rule.Trigger);
            if (trigger == null || rule.Cooldown < 1 || rule.Cooldown > 86400) return T("请检查事件和冷却时间","Check trigger and cooldown.");
            if (trigger.Input == "time" && !Week.Any(w=>w.Key==rule.Days.ToString())) return T("请选择重复日期","Select a schedule.");
            var issue = ValidateValue(trigger.Input,rule.Target,settings);
            if (issue != null) return issue;
            if (rule.Conditions == null || rule.Conditions.Count > 20) return T("条件最多 20 个","Up to 20 conditions.");
            int index = 0;
            foreach (var c in rule.Conditions)
            {
                index++;
                var field = Fields.FirstOrDefault(x=>x.Key == c?.Kind);
                if (field == null || !(Numeric(field.Input) ? Compare : YesNo).Any(o=>o.Key == c.Op)) return T("条件无效","Invalid condition.");
                issue = ValidateValue(field.Input,c.Value,settings);
                if (issue == null && Range(c.Op))
                {
                    issue = ValidateValue(field.Input,c.End,settings);
                    if (issue == null && field.Input != "time" && Number(c.Value,field.Input) > Number(c.End,field.Input))
                        issue = T("下限不能大于上限","Minimum exceeds maximum.");
                }
                if (issue != null) return index + " · " + issue;
            }
            if (rule.Actions == null || rule.Actions.Count == 0) return T("请添加动作","Add an action.");
            foreach (var a in rule.Actions)
            {
                if (a == null || !ActionCatalog.TypeKeys.Contains(a.Type) || string.IsNullOrWhiteSpace(a.Arg))
                    return T("请检查动作","Check actions.");
                if (a.Type.EndsWith("_hotkey"))
                {
                    if (a.Arg.StartsWith("group:",StringComparison.Ordinal))
                    {
                        if (!settings.Groups.Any(g=>"group:"+g.Id == a.Arg)) return T("目标分组已删除","Missing group.");
                    }
                    else if (!(a.Arg == "__all__" && a.Type != "toggle_hotkey") && !settings.Hotkeys.Any(h=>!h.Protected && h.Id==a.Arg))
                        return T("目标快捷键已删除","Missing shortcut.");
                }
                Guid id;
                if (a.Type == "open_app" && Guid.TryParseExact(a.Arg,"N",out id) && !settings.Apps.Any(app=>app.Id==a.Arg))
                    return T("目标应用已删除","Missing app.");
                int ms;
                if (a.Type=="delay" && (!int.TryParse(a.Arg,out ms) || ms<1 || ms>60000)) return T("等待时间无效","Invalid delay.");
                uint mod, key; string error;
                if (a.Type=="key" && !HotkeyParser.TryParse(a.Arg,out mod,out key,out error)) return error;
            }
            return null;
        }

        private static string ValidateValue(string input,string value,AppSettings settings)
        {
            if (input=="") return null;
            if (input=="app")
            {
                var key=ProcessKey(value);
                return string.IsNullOrWhiteSpace(key) || key.IndexOfAny(System.IO.Path.GetInvalidFileNameChars())>=0
                    ? T("请填写进程名，如 notepad.exe","Use a name like notepad.exe.") : null;
            }
            if (Numeric(input)) return Number(value,input).HasValue ? null : input=="time" ? T("时间格式为 09:30","Use HH:mm, e.g. 09:30.")
                : input=="%" ? T("请输入 0 至 100 的整数","Enter 0 to 100.") : T("请输入非负整数","Enter a whole number ≥ 0.");
            return Targets(settings,input).Any(x=>x.Key==value) ? null : T("请重新选择目标","Select a valid target.");
        }
    }
}
