package com.desklink.app;

public class KeyChordTest {
    private static void check(boolean ok) {if(!ok)throw new AssertionError();}
    public static void main(String[] args){
        for(String key:new String[]{"←","↑","→","↓","ctrl＋↑","ctrl+alt+6","NumPad6","F24","Win+D","Alt+Tab","Ctrl+Shift+Esc","browserback","browserforward"})
            check(KeyChord.valid(KeyChord.normalize(key)));
        for(String invalid:new String[]{"Ctrl+","alt++3","ctrl+alt","↑↓","key","u p d","f25","numpad10"})
            check(!KeyChord.valid(KeyChord.normalize(invalid)));
        check("alt+left".equals(KeyChord.pick("alt+right","left")));
        check("ctrl+up".equals(KeyChord.pick("ctrl+","up")));
        check("down".equals(KeyChord.pick("alt+down","alt")));
        check(!KeyChord.valid("ctrl+ctrl+c"));
        check("ctrl+alt+up".equals(KeyChord.pick("Ctrl+Alt+6","↑")));
        check("ctrl+alt+numpad6".equals(KeyChord.pick("Ctrl+Alt+↑","NumPad6")));
        check("alt+right".equals(KeyChord.pick("Alt+←","→")));
        check("ctrl+shift+esc".equals(KeyChord.pick("Ctrl+Shift+","Esc")));
        check("-40,40,800,600".equals(KeyChord.windowBounds("-40， 40，800，600")));
        for(String bad:new String[]{"1,2,100,600","1,2,800,0","1,2,3","left","a,1,1024,768","0,0,500,600,"})
            check(KeyChord.windowBounds(bad)==null);
        System.out.println("PASS side buttons, arrows, modifier toggles, incomplete and unsupported chords");
    }
}
