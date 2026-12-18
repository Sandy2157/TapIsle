package com.desklink.app;

import java.util.Locale;

/** Shared by the shortcut and pointer button editors. Store PC key names, not glyphs. */
final class KeyChord {
    private KeyChord() {}

    static String normalize(String text) {
        return text.toLowerCase(Locale.ROOT).replace('＋','+').replace(" ","")
                .replace("←","left").replace("→","right").replace("↑","up").replace("↓","down")
                .replace("arrowleft","left").replace("arrowright","right").replace("arrowup","up")
                .replace("arrowdown","down").replace("control+","ctrl+").replace("windows+","win+");
    }

    static String windowBounds(String text) {
        String[] parts=text.replace('，',',').split(",",-1);
        if(parts.length!=4)return null;
        try {
            for(int i=0;i<4;i++){
                int n=Integer.parseInt(parts[i].trim());
                if(i>=2 && n<=100)return null;
                parts[i]=Integer.toString(n);
            }
            return String.join(",",parts);
        } catch(NumberFormatException invalid) { return null; }
    }

    static boolean valid(String chord) {
        if(chord.length()>64)return false;
        String[] keys=chord.split("\\+",-1);
        for(int i=0;i<keys.length;i++)
            for(int j=0;j<i;j++) if(keys[i].equals(keys[j]))return false;
        return chord.matches("(?:(?:ctrl|alt|shift|win)\\+){0,4}(?:[a-z0-9]|f(?:[1-9]|1[0-9]|2[0-4])|numpad[0-9]|"
                + "left|right|up|down|enter|return|tab|tap|space|esc|escape|win|backspace|delete|del|insert|ins|"
                + "home|end|pageup|pgup|pagedown|pgdn|printscreen|pause|plus|minus|comma|period|slash|semicolon|"
                + "quote|backtick|leftbracket|rightbracket|browserback|browserforward)");
    }

    static String pick(String text, String key) {
        key=normalize(key);
        String chord=normalize(text);
        String mods=chord.substring(0,chord.lastIndexOf('+')+1);
        String last=chord.substring(mods.length());
        if(last.matches("ctrl|alt|shift|win")) { mods+=last+"+"; last=""; }
        if(key.matches("ctrl|alt|shift|win")) {
            String token=key+"+";
            return (mods.contains(token)?mods.replace(token,""):mods+token)+last;
        }
        return mods+key;
    }
}

