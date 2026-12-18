package com.desklink.app;

public final class PointerMotionTest {
    static void check(boolean ok){ if(!ok)throw new AssertionError(); }
    public static void main(String[] args){
        PointerMotion p=new PointerMotion();
        float[][] right={{1,0},{0,-1},{-1,0},{0,1}};
        for(int i=0;i<4;i++){
            float x=right[i][0],y=right[i][1];
            check(PointerMotion.screenPitch(i,x,y)==1);
            check(PointerMotion.screenPitch(i,-x,-y)==-1);
            check(PointerMotion.screenPitch(i,-y,x)==0);
        }
        System.out.println("PASS vertical movement and orthogonal axes in all four orientations");
        for(int i=0;i<200;i++)p.gyro(1_000_000_000L+i*16_000_000L,.01f,-.01f);
        check(p.dx()==0 && p.dy()==0);
        for(int i=0;i<20;i++)p.gyro(5_000_000_000L+i*16_000_000L,1f,-1f);
        check(p.dx()>200 && p.dy() < -200);
        p.gyro(8_000_000_000L,100f,-100f);
        check(p.dx()==0 && p.dy()==0);
        p.reset();
        for(int i=0;i<10;i++)p.pad(.1f,-.1f);
        check(p.dx()==2 && p.dy()==-2);
        p.reset();p.sensitivity=2;
        p.pad(10,-10);check(p.dx()==54 && p.dy()==-54);
        p.wheel(48,-25); check(p.wheelX(120)==2 && p.wheelY(120)==-1);
        p.wheel(0,-23); check(p.wheelY(120)==-1);
        p.wheel(2,-1);check(p.wheelX(1)==10 && p.wheelY(1)==-5);
        check(PointerMotion.stickSpeed(.11f)==0 && PointerMotion.stickSpeed(.5f)>0 &&
                PointerMotion.stickSpeed(.5f)<PointerMotion.stickSpeed(1f));
        p.reset();p.sensitivity=1;
        p.steer(.08f,-.08f,.02f);check(p.dx()==0 && p.dy()==0);
        for(int hz:new int[]{60,90,120}){
            p.reset();
            for(int i=0;i<hz;i++)p.steer(-.6f,.8f,1f/hz);
            check(Math.abs(p.dx()+930)<=1 && Math.abs(p.dy()-1240)<=1);
        }
        p.reset();p.steer(1,0,2);check(p.dx()<=62 && p.dy()==0);
        int previous=0;
        for(int radius=12;radius<=100;radius++){
            p.reset();
            for(int i=0;i<120;i++)p.steer(radius*.01f,0,1f/120);
            int speed=p.dx();
            check(speed>=previous);
            if(radius==20)check(speed>=8 && speed<=10);
            if(radius==30)check(speed>=39 && speed<=41);
            if(radius==80)check(speed>=942 && speed<=945);
            previous=speed;
        }
        check(previous>=1549 && previous<=1550);
        System.out.println("PASS joystick dead zone, direction, speed, 60/90/120 Hz and stalled frame");
        check(PointerMotion.secondPress(1000,1150,8,-3,300,40));
        check(!PointerMotion.secondPress(0,150,0,0,300,40));
        check(!PointerMotion.secondPress(1000,1350,0,0,300,40));
        check(!PointerMotion.secondPress(1000,1100,45,0,300,40));
        java.util.List<String> events=new java.util.ArrayList<>();
        PointerMotion.TapSequence seq=new PointerMotion.TapSequence(events::add);
        seq.first(PointerMotion.Target.AIR_LEFT,1000,0,0);
        check(seq.lockAirAim(1050));
        check(seq.resume(PointerMotion.Target.AIR_LEFT,1110,80,20,300,40));
        for(int t=1110;t<1305;t+=5)check(seq.lockAirAim(t));
        seq.end(true,194);
        check(!seq.lockAirAim(1305) && events.toString().equals("[down, up, left]"));
        events.clear();
        seq.first(PointerMotion.Target.AIR_LEFT,2000,0,0);
        check(seq.resume(PointerMotion.Target.AIR_LEFT,2110,80,20,300,40));
        check(!seq.lockAirAim(2305));
        seq.end(true,195);
        check(events.toString().equals("[down, up]"));
        System.out.println("PASS air mouse double-tap aim lock and hold-to-drag boundary");
        for(PointerMotion.Target zone:new PointerMotion.Target[]{
                PointerMotion.Target.PAD,PointerMotion.Target.KNOB,PointerMotion.Target.AIR_LEFT}){
            events.clear();
            seq.first(zone,1000,20,30);
            check(seq.waiting() && seq.resume(zone,1150,22,30,300,40) && !seq.waiting());
            check(events.toString().equals("[down]"));
            seq.end(false,80);seq.end(false,0);
            check(events.toString().equals("[down, up]"));
            events.clear();
            seq.first(zone,2000,20,30);check(seq.resume(zone,2100,20,30,300,40));
            seq.end(true,560);
            check(events.toString().equals("[down, up]"));
            events.clear();
            seq.first(zone,3000,20,30);check(seq.resume(zone,3100,20,30,300,40));
            seq.end(true,65);
            check(events.toString().equals("[down, up, left]"));
            events.clear();
            seq.first(zone,4000,20,30);seq.end(false,0);
            check(events.toString().equals("[down, up]"));
            System.out.println("PASS single, double, immediate drag, held drag and cancel");
            events.clear();
            seq.first(zone,5000,20,30);
            check(!seq.resume(zone==PointerMotion.Target.PAD?PointerMotion.Target.KNOB:PointerMotion.Target.PAD,
                    5100,20,30,300,40));
            check(events.toString().equals("[down, up]"));
        }
        check("left".equals(PointerMotion.tap(1)) && "right".equals(PointerMotion.tap(2)) &&
                "middle".equals(PointerMotion.tap(3)) && PointerMotion.tap(4)==null);
        for(int x=-40;x<=540;x++)check(SheetMotion.section(x,500,5)==Math.max(0,Math.min(4,x/100)));
        System.out.println("PASS gyro, quiet zone, resume, pad, wheel, fingers and 5 tabs");
    }
}
