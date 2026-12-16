package com.desklink.app;

import android.content.Context;
import android.content.SharedPreferences;

final class Lang {
    static volatile boolean en;
    private static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences("appearance", Context.MODE_PRIVATE);
    }
    static int choice(Context c) {
        int i = prefs(c).getInt("language", 0);
        return i < 0 || i > 2 ? 0 : i;
    }
    static void init(Context c) {
        int i = choice(c);
        en = english(i,c.getResources().getConfiguration().getLocales().get(0).getLanguage());
    }
    static boolean english(int choice, String system) {
        return choice == 2 || (choice == 0 && !"zh".equals(system));
    }
    static void set(Context c, int i) {
        prefs(c).edit().putInt("language", i).apply();
        init(c);
    }
    static String t(String zh, String english) { return en ? english : zh; }
}
