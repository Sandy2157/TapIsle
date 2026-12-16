package com.desklink.app;

import org.json.JSONException;
import org.json.JSONObject;

import java.util.UUID;

public final class Shortcut {
    public static final String GET_CLIPBOARD = "get_clipboard";
    public static final String SEND_CLIPBOARD = "send_clipboard";
    public static final String PASTE_TO_PC = "paste_to_pc";
    public static final String OPEN_URL_PC = "open_url_pc";
    public static final String OPEN_APP_PC = "open_app_pc";
    public static final String OPEN_URL_PHONE = "open_url_phone";
    public static final String OPEN_APP_PHONE = "open_app_phone";
    public static final String PASTE_TEXT_PC = "paste_text_pc";
    public static final String OPEN_APP_LABEL = "open_app_label";
    public static final String PC_HOTKEY = "pc_hotkey";
    public static final String PC_SYSTEM = "pc_system";
    public static final String PC_WINDOW = "pc_window";
    public static final String ENABLE_HOTKEY = "enable_hotkey";
    public static final String DISABLE_HOTKEY = "disable_hotkey";
    public static final String TOGGLE_HOTKEY = "toggle_hotkey";
    public static final String PC_NOTIFY = "notify";

    public static final String[] TYPE_KEYS = {
            OPEN_URL_PC, OPEN_APP_PC, OPEN_APP_LABEL, PC_HOTKEY, PC_SYSTEM, PC_WINDOW,
            PASTE_TEXT_PC, GET_CLIPBOARD, SEND_CLIPBOARD, PASTE_TO_PC,
            ENABLE_HOTKEY, DISABLE_HOTKEY, TOGGLE_HOTKEY, PC_NOTIFY,
            OPEN_URL_PHONE, OPEN_APP_PHONE
    };
    private static final String[] ZH = {
        "在电脑打开网址", "打开电脑应用或预设", "打开电脑应用标签", "触发电脑按键", "电脑系统命令（中文选项）", "电脑窗口命令（中文选项）", "把固定文本粘贴到电脑", "拉取电脑剪贴板", "发送手机剪贴板", "发送并粘贴到电脑", "启用电脑快捷键", "停用电脑快捷键", "切换电脑快捷键", "电脑通知", "在手机打开网址", "打开手机应用"
    };
    private static final String[] EN = {
        "Open URL on PC", "Open PC app or preset", "Open saved PC app", "Send keys to PC", "System command", "Window command", "Paste text on PC", "Read PC clipboard", "Send clipboard", "Send and paste on PC", "Enable PC shortcut", "Disable PC shortcut", "Toggle PC shortcut", "PC notification", "Open URL on phone", "Open phone app"
    };
    public static String[] typeLabels() { return Lang.en ? EN : ZH; }

    public String id;
    public String label;
    public String type;
    public String arg;

    public Shortcut() {
        id = UUID.randomUUID().toString().replace("-", "").substring(0, 12);
        label = Lang.t("快捷按钮", "Shortcut");
        type = GET_CLIPBOARD;
        arg = "";
    }

    public Shortcut(String label, String type, String arg) {
        this();
        this.label = label;
        this.type = type;
        this.arg = arg == null ? "" : arg;
    }

    public boolean needsArg() {
        return !GET_CLIPBOARD.equals(type) && !SEND_CLIPBOARD.equals(type) && !PASTE_TO_PC.equals(type);
    }

    public static String typeLabel(String key) {
        for (int i = 0; i < TYPE_KEYS.length; i++) {
            if (TYPE_KEYS[i].equals(key)) return typeLabels()[i];
        }
        return Lang.t("未知动作", "Unknown action");
    }

    public static String hintFor(String type) {
        if (OPEN_URL_PC.equals(type)) return Lang.t("例如 https://www.bilibili.com", "e.g. https://www.bilibili.com");
        if (OPEN_APP_PC.equals(type)) return Lang.t("电脑已添加的应用，或 notepad、calc、ms-settings:", "Saved PC apps, notepad, calc, ms-settings:");
        if (OPEN_APP_LABEL.equals(type)) return Lang.t("选择电脑端添加的应用标签", "Select a saved app.");
        if (PC_HOTKEY.equals(type)) return Lang.t("例如 ctrl+c、ctrl+shift+s、alt+tab", "e.g. ctrl+c, ctrl+shift+s, alt+tab");
        if (PC_SYSTEM.equals(type)) return "lock / sleep / show_desktop / mute / volume_up / volume_down / close_window / task_manager";
        if (PC_WINDOW.equals(type)) return "left / right / maximize / minimize / center / next_monitor";
        if (OPEN_URL_PHONE.equals(type)) return Lang.t("例如 https://www.baidu.com", "e.g. https://example.com");
        if (OPEN_APP_PHONE.equals(type)) return Lang.t("已安装应用的包名，例如 com.android.settings", "Package name, e.g. com.android.settings");
        if (PASTE_TEXT_PC.equals(type)) return Lang.t("要粘贴到电脑的固定文本", "Text to paste on your PC");
        if (ENABLE_HOTKEY.equals(type)) return Lang.t("填 all 或电脑快捷键名称；留空表示全部", "Enter a shortcut name or all. Blank selects all.");
        if (DISABLE_HOTKEY.equals(type)) return Lang.t("填 all 或电脑快捷键名称；留空表示全部", "Enter a shortcut name or all. Blank selects all.");
        if (TOGGLE_HOTKEY.equals(type)) return Lang.t("填 all 或电脑快捷键名称；留空表示全部", "Enter a shortcut name or all. Blank selects all.");
        if (PC_NOTIFY.equals(type)) return Lang.t("电脑通知内容", "Notification text");
        return Lang.t("此动作不需要参数", "No value required");
    }

    public static boolean noArg(String type) {
        return GET_CLIPBOARD.equals(type) || SEND_CLIPBOARD.equals(type) || PASTE_TO_PC.equals(type)
                || OPEN_APP_LABEL.equals(type);
    }

    public static boolean hotkeyTarget(String type) {
        return ENABLE_HOTKEY.equals(type) || DISABLE_HOTKEY.equals(type) || TOGGLE_HOTKEY.equals(type);
    }

    public JSONObject toJson() throws JSONException {
        JSONObject obj = new JSONObject();
        obj.put("id", id);
        obj.put("label", label);
        obj.put("type", type);
        obj.put("arg", arg == null ? "" : arg);
        return obj;
    }

    public static Shortcut fromJson(JSONObject obj) {
        Shortcut s = new Shortcut();
        s.id = obj.optString("id", s.id);
        s.label = obj.optString("label", Lang.t("快捷按钮", "Shortcut"));
        s.type = obj.optString("type", GET_CLIPBOARD);
        s.arg = obj.optString("arg", "");
        return s;
    }
}
