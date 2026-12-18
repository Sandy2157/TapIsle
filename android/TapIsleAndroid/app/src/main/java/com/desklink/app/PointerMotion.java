package com.desklink.app;

/** Relative motion in desktop pixels. Keep sub-pixel motion between samples. */
final class PointerMotion {
    private float x, y, sx, sy;
    private long stamp;
    private float pitch, yaw;
    float sensitivity=1f;

    void reset() { stamp=0; x=y=sx=sy=pitch=yaw=0; }
    private static float filter(float rate) {
        return Math.copySign(Math.max(0,Math.abs(rate)-.012f),rate);
    }
    // Surface rotations are quarter turns. Pitch is rotation around screen-right.
    static float screenPitch(int rotation,float x,float y) {
        switch(rotation) {
            case 1: return -y;
            case 2: return -x;
            case 3: return y;
            default: return x;
        }
    }
    void gyro(long now,float horizontal,float vertical) {
        float dt=(now-stamp)*1e-9f;
        stamp=now;
        if(dt<=0 || dt>.08f) { pitch=yaw=0; return; }
        float blend=dt/(dt+.012f);
        yaw+=blend*(filter(horizontal)-yaw);
        pitch+=blend*(filter(vertical)-pitch);
        float gain=sensitivity*dt*(1060+Math.min(700,Math.abs(yaw)*340+Math.abs(pitch)*340));
        x+=yaw*gain; y+=pitch*gain;
    }
    void pad(float dx,float dy) {
        // Linear gain keeps travel independent of Android input batching and display refresh rate.
        float gain=2.7f*sensitivity;
        x+=dx*gain; y+=dy*gain;
    }
    // Radial velocity in pixels per second. No axis snapping for diagonal moves.
    void steer(float ax,float ay,float seconds) {
        float length=(float)Math.hypot(ax,ay);
        if(length<=.12f || seconds<=0)return;
        float t=Math.min(1,(length-.12f)/.88f);
        // Smoothly blend into the original curve by 78% of the travel.
        // Leave the outer ring, pad gain and scroll wheel unchanged.
        float u=Math.min(1,t/.75f);
        float fine=.38f+.62f*u*u*(3-2*u);
        float step=t*(100+1450*t)*fine*sensitivity*Math.min(.04f,seconds)/length;
        x+=ax*step;y+=ay*step;
    }
    void wheel(float dx,float dy) { sx+=dx*5; sy+=dy*5; }
    static float stickSpeed(float radius) {
        float t=Math.min(1,Math.max(0,(radius-.12f)/.88f));
        return t*(65+420*t);
    }
    int dx(){int n=(int)x; x-=n; return n;}
    int dy(){int n=(int)y; y-=n; return n;}
    int wheelX(int quantum){int n=(int)(sx/quantum); sx-=quantum*n; return n;}
    int wheelY(int quantum){int n=(int)(sy/quantum); sy-=quantum*n; return n;}
    static String tap(int count) {
        return count==1?"left":count==2?"right":count==3?"middle":null;
    }
    static boolean secondPress(long lastTap,long now,float dx,float dy,int timeout,int slop){
        return lastTap>0 && now>=lastTap && now-lastTap<=timeout && dx*dx+dy*dy<=slop*slop;
    }
    // Windows recognizes a double click on the second DOWN. Keep the first
    // button press through a possible drag and decide only on the second UP.
    enum Target { PAD, AIR_LEFT, KNOB, OTHER }
    static final class TapSequence {
        private Target target;
        private final java.util.function.Consumer<String> emit;
        // A tap sends a small impulse through the gyro. Keep the pointer fixed until
        // the second tap is released or a deliberate hold starts the drag.
        static final int AIR_HOLD_MS=195;
        private long last, secondDown;
        private float x,y;
        private boolean held;
        TapSequence(java.util.function.Consumer<String> emit){this.emit=emit;}
        void first(Target zone,long now,float px,float py){
            target=zone;last=now;secondDown=0;x=px;y=py;held=true;emit.accept("down");
        }
        boolean waiting(){return held && last>0;}
        boolean lockAirAim(long uptime){
            return held && target==Target.AIR_LEFT && (waiting() || uptime-secondDown<AIR_HOLD_MS);
        }
        boolean resume(Target zone,long now,float px,float py,int timeout,int slop){
            // Only the pad is position-sensitive. The air button and knob have their own hit areas.
            boolean local=zone==Target.PAD;
            if(held && target==zone && secondPress(last,now,local?px-x:0,local?py-y:0,timeout,slop)){
                last=0;secondDown=now;return true;
            }
            end(false,0);
            return false;
        }
        void end(boolean stationarySecondTap,long duration){
            if(!held)return;
            held=false;last=0;
            emit.accept("up");
            if(stationarySecondTap && duration<(target==Target.AIR_LEFT?AIR_HOLD_MS:180))emit.accept("left");
        }
    }
}
