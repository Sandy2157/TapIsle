package com.desklink.app;

import android.animation.Animator;
import android.animation.AnimatorListenerAdapter;
import android.animation.ValueAnimator;

import android.content.Context;
import android.graphics.*;
import android.graphics.drawable.GradientDrawable;
import android.hardware.*;
import android.net.wifi.WifiManager;
import android.view.*;
import android.view.animation.DecelerateInterpolator;
import android.widget.*;
import static com.desklink.app.Lang.t;
import com.desklink.app.PointerMotion.Target;

/** Base layer for future app controls, with two optional pointer overlays. */
final class ControlPage extends FrameLayout implements SensorEventListener {
    private static final int NONE=0, AIR=1, PAD=2;
    private static final int INK=0xff183634, SUB=0xff496965, JADE=0xff007868;
    private final float density=getResources().getDisplayMetrics().density;
    private final SensorManager sensors;
    private final Sensor gyro, gravity;
    private final FrameLayout base;
    private final SurfacePanel air, pad;
    private final TextView title, status, speed, center, stick;
    private final android.content.SharedPreferences prefs;
    private long ignoreGyroUntil;
    private boolean invertAirY;
    private WifiManager.WifiLock latencyLock;
    private final ImageButton mouse, trackpad;
    private final TextView leftKey, rightKey;
    private final LinearLayout tools;
    private final PointerMotion motion=new PointerMotion();
    private LinkService link;
    private boolean foreground, ready, sensing, failed;
    private int selected=AIR;
    private Animator reveal;
    private float gx=0,gy=0,gz=1;
    private int dp(float value){return Math.round(density*value);}
    private GradientDrawable rounded(int color,int radius) {
        GradientDrawable bg=new GradientDrawable();
        bg.setColor(color); bg.setCornerRadius(dp(radius)); return bg;
    }
    private TextView label(String text,int size,int color) {
        TextView v=new TextView(getContext());
        v.setGravity(Gravity.CENTER);v.setText(text);v.setTextColor(color);v.setTextSize(size);
        v.setIncludeFontPadding(false);
        return v;
    }
    private ImageButton button(boolean left) {
        ImageButton v=new ImageButton(getContext());
        v.setImageResource(left?R.drawable.control_mouse:R.drawable.control_pad);
        v.setContentDescription(left?t("遥控鼠标","Air mouse"):t("触控板","Touchpad"));
        v.setElevation(dp(3));
        LayoutParams lp=new LayoutParams(dp(48),dp(48),Gravity.TOP|(left?Gravity.LEFT:Gravity.RIGHT));
        lp.setMargins(dp(10),dp(10),dp(10),0);
        addView(v,lp);
        v.setOnClickListener(b->toggle(left?AIR:PAD));
        return v;
    }
    ControlPage(Context context) {
        super(context);
        prefs=context.getSharedPreferences("pointer",Context.MODE_PRIVATE);
        sensors=(SensorManager)context.getSystemService(Context.SENSOR_SERVICE);
        gyro=sensors==null?null:sensors.getDefaultSensor(Sensor.TYPE_GYROSCOPE);
        gravity=sensors==null?null:sensors.getDefaultSensor(Sensor.TYPE_ACCELEROMETER);
        setBackground(rounded(0xfffafdff,26));
        setClipToOutline(true);
        base=new FrameLayout(context);
        LayoutParams body=new LayoutParams(-1,-1);body.topMargin=dp(68);
        addView(base,body);
        setAppPanel(null);
        air=new SurfacePanel(true);pad=new SurfacePanel(false);
        addView(air,new LayoutParams(-1,-1));addView(pad,new LayoutParams(-1,-1));
        title=label("",16,INK);title.setTypeface(Typeface.DEFAULT_BOLD);
        status=label("",12,SUB);
        status.setAutoSizeTextTypeUniformWithConfiguration(9,12,1,android.util.TypedValue.COMPLEX_UNIT_SP);
        status.setMaxLines(2);
        LinearLayout head=new LinearLayout(context);
        head.setTranslationZ(2);
        head.setGravity(Gravity.CENTER);head.setOrientation(LinearLayout.VERTICAL);
        LinearLayout heading=new LinearLayout(context);
        heading.setGravity(Gravity.CENTER);
        title.setSingleLine();
        title.setAutoSizeTextTypeUniformWithConfiguration(11,16,1,android.util.TypedValue.COMPLEX_UNIT_SP);
        title.setMaxWidth(dp(126));
        TextView guide=label("?",14,JADE);
        guide.setBackground(rounded(0xffcff4e9,13));
        guide.setTypeface(Typeface.DEFAULT_BOLD);
        LinearLayout.LayoutParams badge=new LinearLayout.LayoutParams(dp(24),dp(24));
        badge.leftMargin=dp(7);
        heading.addView(title);
        heading.addView(guide,badge);
        head.addView(heading,new LinearLayout.LayoutParams(-1,dp(28)));
        head.setContentDescription(t("查看鼠标操作指南","Mouse gesture guide"));
        head.addView(status,new LinearLayout.LayoutParams(-1,dp(31)));
        head.setOnClickListener(v->help());
        LayoutParams hp=new LayoutParams(-1,dp(68));hp.setMargins(dp(61),0,dp(61),0);
        addView(head,hp);
        mouse=button(true);trackpad=button(false);
        tools=new LinearLayout(context){
            @Override protected void onMeasure(int w,int h){
                int width=Math.min(MeasureSpec.getSize(w),dp(400));
                super.onMeasure(MeasureSpec.makeMeasureSpec(width,MeasureSpec.EXACTLY),h);
            }
        };
        tools.setGravity(Gravity.CENTER);
        tools.setElevation(dp(2));
        LayoutParams row=new LayoutParams(-1,dp(48),Gravity.BOTTOM|Gravity.CENTER_HORIZONTAL);
        row.setMargins(dp(8),0,dp(8),dp(10));
        addView(tools,row);
        speed=tool(tools,110);
        stick=tool(tools,88);
        stick.setText(t("摇杆","Joystick"));
        stick.setOnClickListener(v->pad.toggleStick());
        center=tool(tools,110);
        center.setText(t("指针回中","Center"));
        speed.setOnClickListener(v->adjustSpeed());
        center.setOnClickListener(v->{
            if(!ready || link==null || !link.canPoint() || !link.smoothPointer()){
                Toast.makeText(getContext(),ready?t("请更新电脑端","Update the PC app"):status.getText(),Toast.LENGTH_SHORT).show();
                return;
            }
            air.cancelTouch();pad.cancelTouch();
            motion.reset();
            ignoreGyroUntil=android.os.SystemClock.uptimeMillis()+350;
            send("center",0,0);
            TouchFeedback.pulse(v, HapticFeedbackConstants.CLOCK_TICK);
        });
        leftKey=sideButton(true);
        rightKey=sideButton(false);
        restore(defaultMode());
    }
    @Override protected void onMeasure(int widthSpec,int heightSpec) {
        int width=MeasureSpec.getSize(widthSpec);
        boolean compact=width>=dp(460) && MeasureSpec.getSize(heightSpec)<dp(275);
        LayoutParams row=(LayoutParams)tools.getLayoutParams();
        row.leftMargin=row.rightMargin=dp(compact?76:8);
        // In landscape keep the two side buttons on the same line as the tools.
        int inset=compact?Math.max(dp(12),(width-dp(536))/2):Math.max(dp(12),(width-dp(400))/2);
        ((LayoutParams)leftKey.getLayoutParams()).setMargins(inset,0,0,dp(compact?10:82));
        ((LayoutParams)rightKey.getLayoutParams()).setMargins(0,0,inset,dp(compact?10:82));
        super.onMeasure(widthSpec,heightSpec);
    }

    private TextView sideButton(boolean left) {
        // Keep custom bindings in their original physical slots across the default swap.
        String slot=left?"sideBack":"sideForward";
        String original=left?"alt+right":"alt+left";
        String defaultName=left?t("前进","Forward"):t("后退","Back");
        TextView key=label("",13,JADE);
        key.setSingleLine();key.setElevation(dp(2));
        key.setAutoSizeTextTypeUniformWithConfiguration(10,14,1,android.util.TypedValue.COMPLEX_UNIT_SP);
        key.setEllipsize(android.text.TextUtils.TruncateAt.END);
        key.setPadding(dp(5),0,dp(5),0);
        GradientDrawable face=rounded(0xeaffffff,22);
        face.setStroke(dp(1),0x30208572);
        key.setBackground(new android.graphics.drawable.RippleDrawable(
                android.content.res.ColorStateList.valueOf(0x34008b74),face,null));
        LayoutParams pos=new LayoutParams(dp(56),dp(48),Gravity.BOTTOM|(left?Gravity.LEFT:Gravity.RIGHT));
        pos.setMargins(dp(12),0,dp(12),dp(82));
        addView(key,pos);
        Runnable update=()->{
            String chord=prefs.getString(slot,original);
            String name=prefs.getString(slot+"Label","");
            if(name.isEmpty()) name=original.equals(chord)?defaultName:chord;
            key.setText(name);
            key.setContentDescription(name+" · "+chord+t("，长按编辑"," · Hold to edit"));
        };
        update.run();
        key.setOnClickListener(v->{
            if(!ready || link==null || !link.canPoint()){
                Toast.makeText(getContext(),status.getText(),Toast.LENGTH_SHORT).show();
                return;
            }
            link.sendAction("hotkey",prefs.getString(slot,original));
            TouchFeedback.pulse(v,HapticFeedbackConstants.KEYBOARD_TAP);
        });
        key.setOnLongClickListener(v->{
            air.cancelTouch();pad.cancelTouch();
            ((MainActivity)getContext()).editSideKey(left,prefs.getString(slot,original),
                    prefs.getString(slot+"Label",""),(chord,name)->{
                        prefs.edit().putString(slot,chord).putString(slot+"Label",name).apply();
                        update.run();
                    });
            return true;
        });
        return key;
    }
    int defaultMode(){return gyro==null?PAD:AIR;}
    private void warnGyro(){
        Toast.makeText(getContext(),t("未检测到可用的陀螺仪，可能无法移动指针。建议使用触控板。",
                "Gyroscope unavailable. Pointing may not work. Try the touchpad."),Toast.LENGTH_LONG).show();
    }
    private TextView tool(LinearLayout row,int width){
        TextView v=label("",13,JADE);
        v.setBackground(rounded(0xedffffff,22));
        v.setElevation(dp(2));v.setSingleLine();
        v.setAutoSizeTextTypeUniformWithConfiguration(10,13,1,android.util.TypedValue.COMPLEX_UNIT_SP);
        v.setPadding(dp(6),0,dp(6),0);
        LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(dp(width),dp(44),1);
        lp.setMargins(dp(3),0,dp(3),0);
        row.addView(v,lp);
        return v;
    }
    private String speedKey(){return selected==AIR?"airSpeed":"padSpeed";}
    private void loadSpeed(){
        int percent=prefs.getInt(speedKey(),100);
        motion.sensitivity=percent/100f;
        invertAirY=prefs.getBoolean("invertAirY",false);
        speed.setText(t("灵敏度 ","Speed ")+percent+"%");
    }
    private void adjustSpeed(){
        String key=speedKey();
        LinearLayout box=new LinearLayout(getContext());
        box.setOrientation(LinearLayout.VERTICAL);
        box.setPadding(dp(20),dp(18),dp(20),dp(6));
        TextView value=label("",22,JADE);
        SeekBar slider=new SeekBar(getContext());
        slider.setMax(55);
        slider.setProgressTintList(android.content.res.ColorStateList.valueOf(JADE));
        slider.setThumbTintList(android.content.res.ColorStateList.valueOf(JADE));
        slider.setProgressBackgroundTintList(android.content.res.ColorStateList.valueOf(0xffd1e8e1));
        slider.setProgress((prefs.getInt(key,100)-25)/5);
        value.setText((25+5*slider.getProgress())+"%");
        slider.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener(){
            public void onProgressChanged(SeekBar bar,int n,boolean user){value.setText((25+5*n)+"%");}
            public void onStartTrackingTouch(SeekBar bar){}
            public void onStopTrackingTouch(SeekBar bar){}
        });
        box.addView(value);box.addView(slider,new LinearLayout.LayoutParams(-1,dp(56)));
        box.setBackground(rounded(0xffedf9f5,24));
        LinearLayout presets=new LinearLayout(getContext());
        for(int percent:new int[]{50,100,150}){
            TextView preset=label(percent==100?t("默认","Default"):percent+"%",14,JADE);
            preset.setBackground(rounded(Color.WHITE,20));
            preset.setOnClickListener(v->slider.setProgress((percent-25)/5));
            LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(0,dp(44),1);
            lp.setMargins(dp(3),0,dp(3),dp(12));presets.addView(preset,lp);
        }
        box.addView(presets);
        boolean airSettings=selected==AIR;
        CheckBox invert=new CheckBox(getContext());
        if(airSettings){
            invert.setText(t("反转上下方向","Invert vertical movement"));
            invert.setTextColor(INK);
            invert.setButtonTintList(android.content.res.ColorStateList.valueOf(JADE));
            invert.setChecked(invertAirY);
            box.addView(invert,new LinearLayout.LayoutParams(-1,dp(48)));
        }
        ((MainActivity)getContext()).pointerSheet(title.getText()+t(" · 灵敏度"," · Speed"),
            selected==PAD?t("摇杆与触控板共用此速度","Also applies to the joystick"):t("只调整转动手机时的速度","Only affects pointing by rotation"),
            box,t("保存","Save"),()->{
                android.content.SharedPreferences.Editor editor=prefs.edit().putInt(key,25+slider.getProgress()*5);
                if(airSettings)editor.putBoolean("invertAirY",invert.isChecked());
                editor.apply();
                loadSpeed();
                motion.reset();
            });
    }
    // Future application panels occupy the base layer and never receive pointer gestures.
    void setAppPanel(View panel) {
        boolean custom=panel!=null;
        base.removeAllViews();
        if(panel==null) panel=label(t("点击上方圆形按钮开始","Choose a control above to start"),15,SUB);
        base.addView(panel,new LayoutParams(-1,-1));
        if(air!=null)restore(custom?NONE:defaultMode());
    }
    private void guideRow(LinearLayout list,String name,String detail){
        LinearLayout row=new LinearLayout(getContext());
        row.setOrientation(LinearLayout.VERTICAL);
        row.setPadding(dp(17),dp(14),dp(17),dp(16));
        row.setBackground(rounded(0xffeef9f5,18));
        TextView heading=label(name,16,JADE),body=label(detail,14,INK);
        heading.setTypeface(Typeface.DEFAULT_BOLD);
        heading.setGravity(Gravity.START);body.setGravity(Gravity.START);
        body.setLineSpacing(dp(3),1);body.setPadding(0,dp(7),0,0);
        row.addView(heading);row.addView(body);
        LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(-1,-2);
        lp.bottomMargin=dp(10);list.addView(row,lp);
    }
    private void help() {
        LinearLayout list=new LinearLayout(getContext());list.setOrientation(LinearLayout.VERTICAL);
        guideRow(list,t("01   从这里开始","01   Getting started"),t(
            "电脑开启配对，手机通过局域网连接。左上角切到遥控鼠标，右上角打开触控板。再点同一按钮即可收起。第一次用，建议先试触控板。",
            "Enable pairing on the PC and connect over the local network. Top left opens Air mouse. Top right opens Touchpad. Tap again to close. Try the touchpad first."));
        guideRow(list,t("02   触控板","02   Touchpad"),t(
            "单指滑动移动指针，轻点是左键，连点两次是双击。轻点后马上再按住并移动可拖拽，抬手放下。双指轻点是右键，双指滑动滚动页面，三指轻点是中键。",
            "Slide to point. Tap to click or tap twice to double-click. Tap, then press again and move to drag. Lift to drop. Two fingers scroll or tap for right-click. Tap with three for middle-click."));
        guideRow(list,t("03   摇杆与翻页","03   Joystick and scrolling"),t(
            "点下方「摇杆」。推动小圆移动指针，靠近中心可微调。轻点小圆单击，轻点再按住推动可拖拽。直接按住小圆约 0.35 秒，震动或圆环变色后推动，上下左右都能滚动。松手退出翻页，横向滚动需目标软件支持。",
            "Open Joystick. Push gently for fine adjustments. Tap the knob to click or tap then hold to drag. Hold without tapping for 0.35 seconds until a vibration or color change. Push to scroll in four directions. Release to exit. Horizontal scroll depends on the app."));
        guideRow(list,t("04   遥控鼠标","04   Air mouse"),t(
            "转动手机瞄准。轻点左半区或右半区点击对应按键，快速连点左区两次可双击。轻点后再按住约 0.2 秒，转动即可拖拽。推下方小球滚动，按住圆心暂停感应。无陀螺仪请用触控板。",
            "Turn the phone to aim. Tap either side to click. Double-tap the left side to open. Tap, then hold for 0.2 s and turn to drag. Push the ball to scroll or hold the center to pause. No gyroscope? Use the touchpad."));
        guideRow(list,t("05   调整与停止","05   Adjust or stop"),t("点「灵敏度」调速，「指针回中」找回光标。切换页面或离开应用即停止控制。",
            "Tap Speed to adjust sensitivity or Center to find the cursor. Leave Tools to stop control."));
        guideRow(list,t("06   两枚侧键","06   Side buttons"),t(
            "下方左侧默认前进，右侧默认后退。长按任一侧键可修改名称和按键组合，两种控制方式共用。",
            "Left goes forward and right goes back. Hold either button to change its name and keys in both control modes."));
        ((MainActivity)getContext()).pointerSheet(t("手势指南","Gesture guide"),null,list,null,null);
    }
    int mode(){return selected;}
    void restore(int mode) {
        if(reveal!=null)reveal.end();
        stopInput();
        selected=mode==PAD?PAD:mode==NONE?NONE:AIR;
        finishMode();
    }
    private void toggle(int mode) {
        if(reveal!=null)reveal.end();
        stopInput();
        boolean opening=selected!=mode;
        selected=opening?mode:NONE;
        if(selected==AIR && gyro==null)warnGyro();
        refresh();
        ImageButton source=mode==AIR?mouse:trackpad;
        SurfacePanel target=mode==AIR?air:pad;
        if(!ValueAnimator.areAnimatorsEnabled() || target.getWidth()==0){finishMode();return;}
        if(!opening)base.setVisibility(VISIBLE);
        target.setVisibility(VISIBLE);
        target.setTranslationZ(1);
        int x=source.getLeft()+source.getWidth()/2,y=source.getTop()+source.getHeight()/2;
        float radius=(float)Math.hypot(Math.max(x,getWidth()-x),getHeight()-y);
        reveal=ViewAnimationUtils.createCircularReveal(target,x,y,opening?0:radius,opening?radius:0);
        reveal.setInterpolator(new DecelerateInterpolator(1.35f));
        reveal.setDuration(opening?350:260);
        reveal.addListener(new AnimatorListenerAdapter(){
            @Override public void onAnimationEnd(Animator a){reveal=null;finishMode();}
        });
        reveal.start();
    }
    private void finishMode(){
        air.setTranslationZ(0);pad.setTranslationZ(0);
        air.setVisibility(selected==AIR?VISIBLE:INVISIBLE);
        pad.setVisibility(selected==PAD?VISIBLE:INVISIBLE);
        base.setVisibility(selected==NONE?VISIBLE:INVISIBLE);
        updateInput();
    }
    private void style(ImageButton v,boolean on) {
        v.setSelected(on);v.setBackground(rounded(on?JADE:Color.WHITE,24));v.setColorFilter(on?Color.WHITE:JADE);
    }
    private void refresh(){
        speed.setVisibility(selected==NONE?GONE:VISIBLE);
        center.setVisibility(selected==NONE?GONE:VISIBLE);
        stick.setVisibility(selected==PAD?VISIBLE:GONE);
        leftKey.setVisibility(selected==NONE?GONE:VISIBLE);
        rightKey.setVisibility(selected==NONE?GONE:VISIBLE);
        loadSpeed();
        style(mouse,selected==AIR);style(trackpad,selected==PAD);
        title.setText(selected==AIR?t("遥控鼠标","Air mouse"):selected==PAD?t("触控板","Touchpad"):t("功能","Tools"));
        String note=selected==NONE?t("选择控制方式","Choose a mode"):
            link==null||!link.isConnected()?t("请先连接电脑","Connect to your PC"):
            !link.canPoint()?(link.needsPairing()?t("请在电脑开启配对并重连","Enable pairing and reconnect"):t("请更新电脑端","Update the PC app")):
            selected==AIR&&(gyro==null||failed)?t("陀螺仪不可用，可用触控板","No gyro · Try touchpad"):
            t("Beta  ·  点击查看手势","Beta  ·  Gesture guide");
        status.setText(note);
    }
    void bind(LinkService service,boolean visible) {
        boolean available=visible && service!=null && service.canPoint();
        if(link==service && foreground==visible && ready==available){refresh();return;}
        stopInput();
        link=service;foreground=visible;ready=available;
        updateInput();
    }
    private void updateInput(){
        failed=false;
        if(ready && selected!=NONE && reveal==null && latencyLock==null && android.os.Build.VERSION.SDK_INT>=29){
            try {
                WifiManager wifi=getContext().getApplicationContext().getSystemService(WifiManager.class);
                if(wifi!=null){
                    WifiManager.WifiLock lock=wifi.createWifiLock(WifiManager.WIFI_MODE_FULL_LOW_LATENCY,"TapIsle:pointer");
                    lock.acquire();
                    latencyLock=lock;
                }
            } catch(RuntimeException unsupported){ /* Keep the normal connection. */ }
        }
        if(ready && selected==AIR && reveal==null && gyro!=null && !sensing) {
            try { sensing=sensors.registerListener(this,gyro,8000,0); }
            catch(RuntimeException unavailable){sensing=false;}
            failed=!sensing;
            if(failed)warnGyro();
            if(sensing && gravity!=null){
                try { sensors.registerListener(this,gravity,60000); }
                catch(RuntimeException unavailable){gx=gy=0;gz=1;}
            }
        }
        refresh();
    }
    private void stopInput(){
        if(latencyLock!=null){
            try {latencyLock.release();}catch(RuntimeException ignored){}
            latencyLock=null;
        }
        if(sensing)sensors.unregisterListener(this);
        sensing=false;motion.reset();
        air.cancelTouch();pad.cancelTouch();
    }
    @Override protected void onDetachedFromWindow(){
        ready=foreground=false;
        if(reveal!=null)reveal.end();
        stopInput();
        super.onDetachedFromWindow();
    }
    private void send(String op,int x,int y){if(link!=null && link.canPoint())link.pointer(op,x,y);}
    private void sendMotion(long sampleMs){
        int dx=motion.dx(),dy=motion.dy();
        if((dx!=0 || dy!=0) && air.drag)air.moved=true;
        if((dx!=0 || dy!=0) && link!=null)
            link.pointer(link.smoothPointer()?"glide":"move",dx,dy,sampleMs);
    }
    @Override public void onAccuracyChanged(Sensor sensor,int accuracy){}
    @Override public void onSensorChanged(SensorEvent e){
        if(!sensing || !ready || selected!=AIR)return;
        float[] v=e.values;
        if(e.sensor==gravity){
            float length=(float)Math.sqrt(v[0]*v[0]+v[1]*v[1]+v[2]*v[2]);
            if(length>7 && length<13){
                gx+=.32f*(v[0]/length-gx);gy+=.32f*(v[1]/length-gy);gz+=.32f*(v[2]/length-gz);
            }
            return;
        }
        long now=android.os.SystemClock.uptimeMillis();
        if(air.wheel || air.taps.lockAirAim(now) || getDisplay()==null || now<ignoreGyroUntil)return;
        int rotation=getDisplay().getRotation();
        float pitch=PointerMotion.screenPitch(rotation,v[0],v[1]);
        motion.gyro(e.timestamp,-(gx*v[0]+gy*v[1]+gz*v[2]),invertAirY?pitch:-pitch);
        sendMotion(e.timestamp/1_000_000L);
    }
    private final class SurfacePanel extends View {
        final boolean remote;
        final Paint paint=new Paint(Paint.ANTI_ALIAS_FLAG);
        private final int slop=ViewConfiguration.get(getContext()).getScaledTouchSlop();
        private final float[] points=new float[6];
        private float[] dots;
        private float firstX,firstY,lastX,lastY,ballX,ballY;
        private final Choreographer frames=Choreographer.getInstance();
        private long lastTick, bootOffsetNs;
        private final PointerMotion.TapSequence taps=new PointerMotion.TapSequence(op->send(op,0,0));
        private final Runnable finishTap=()->taps.end(false,0);
        private final int doubleSlop=ViewConfiguration.get(getContext()).getScaledDoubleTapSlop();
        private final RadialGradient gloss=new RadialGradient(0,0,1,
            new int[]{0xffadffe5,0xff21bca2,0xff007f70},null,Shader.TileMode.CLAMP);
        private final Matrix matrix=new Matrix();
        private float initialSpan;
        private int count,peak;
        private boolean wheel,drag,moved,ending,stickOpen,knobTap;
        private Target tapZone;
        private boolean paging;
        private final Runnable enterPaging=()->{
            if(!ready || !wheel || !knobTap || drag || moved || count!=1)return;
            paging=true;
            motion.reset();
            TouchFeedback.pulse(this, HapticFeedbackConstants.LONG_PRESS);
            invalidate();
        };
        private float expansion;
        private ValueAnimator expand;
        private void toggleStick(){
            cancelTouch();
            motion.reset();
            stickOpen=!stickOpen;
            stick.setSelected(stickOpen);
            stick.setTextColor(stickOpen?Color.WHITE:JADE);
            stick.setBackground(rounded(stickOpen?JADE:0xedffffff,22));
            if(expand!=null)expand.cancel();
            float target=stickOpen?1:0;
            if(!ValueAnimator.areAnimatorsEnabled()){expansion=target;invalidate();return;}
            expand=ValueAnimator.ofFloat(expansion,target);
            expand.setDuration(stickOpen?290:200);
            expand.setInterpolator(new DecelerateInterpolator(1.5f));
            expand.addUpdateListener(a->{expansion=(float)a.getAnimatedValue();invalidate();});
            expand.start();
        }
        private ValueAnimator spring;
        private final Runnable renew=new Runnable(){
            public void run(){if(drag){send("hold",0,0);postDelayed(this,350);}}
        };
        // Use the display timestamp instead of time spent waiting for the UI thread.
        private final Choreographer.FrameCallback roll=new Choreographer.FrameCallback(){
            public void doFrame(long frameNs){
                if(!wheel || !ready)return;
                float dt=Math.min(40_000_000L,Math.max(0,frameNs-lastTick))*1e-9f;
                lastTick=Math.max(frameNs,lastTick);
                float amount=(float)Math.hypot(ballX,ballY);
                if(!remote && !paging){
                    if(amount<=.12f)return;
                    motion.steer(ballX,ballY,dt);
                    sendMotion((frameNs+bootOffsetNs)/1_000_000L);
                    frames.postFrameCallback(this);
                    return;
                }
                float velocity=PointerMotion.stickSpeed(amount);
                if(velocity==0)return;
                float step=velocity*dt/amount;
                float x=Math.abs(ballX)<amount*.22f?0:ballX;
                float y=Math.abs(ballY)<amount*.22f?0:ballY;
                scroll(x*step,-y*step);
                frames.postFrameCallback(this);
            }
        };
        private void push(float x,float y){
            float tx=x-(remote?getWidth()*.5f:firstX),ty=y-(remote?discY():firstY);
            float length=Math.max(travel(),(float)Math.hypot(tx,ty));
            boolean still=(float)Math.hypot(ballX,ballY)<=.12f;
            ballX=tx/length;ballY=ty/length;
            if(still && (float)Math.hypot(ballX,ballY)>.12f){
                frames.removeFrameCallback(roll);
                lastTick=System.nanoTime();
                bootOffsetNs=android.os.SystemClock.elapsedRealtimeNanos()-lastTick;
                frames.postFrameCallback(roll);
            }
        }
        SurfacePanel(boolean remote){
            super(ControlPage.this.getContext());
            this.remote=remote;
            setBackground(new GradientDrawable(GradientDrawable.Orientation.TL_BR,remote?
                new int[]{0xfffffcf6,0xffddf8f0,0xfff8fffd}:new int[]{0xfffcfffd,0xffedf9f5,0xffdcf3ed}));
            paint.setTextAlign(Paint.Align.CENTER);
            setContentDescription(remote?t("左键、滚轮、右键","Left click, wheel, right click"):t("多指触控板","Multi-touch pad"));
        }
        private float top(){return dp(68);}
        @Override protected void onSizeChanged(int w,int h,int oldW,int oldH){
            super.onSizeChanged(w,h,oldW,oldH);
            if(remote)return;
            int gap=dp(26);
            float[] grid=new float[2*(1+w/gap)*(1+h/gap)];
            int n=0;
            for(float x=w*.5f%gap+dp(13);x<w-dp(10);x+=gap)
                for(float y=top()+dp(16);y<h-dp(12);y+=gap){
                    grid[n++]=x; grid[n++]=y;
                }
            dots=java.util.Arrays.copyOf(grid,n);
        }
        private float mid(){return (getHeight()+top())*.5f;}
        private float discBottom(){
            return getHeight()-dp(71);
        }
        private float radius(){
            return Math.max(dp(20),Math.min(dp(82),Math.min(getWidth()*.5f-dp(74),(discBottom()-top())*.42f)));
        }
        private float discY(){
            return Math.max(top()+radius(),Math.min(top()+.72f*(getHeight()-top()),discBottom()-radius()));
        }
        private float travel(){return radius()*.62f;}
        private void caption(Canvas canvas,String text,float x,float y,int size,int color){
            paint.setTextSize(dp(size));paint.setColor(color);
            canvas.drawText(text,x,y-(paint.ascent()+paint.descent())*.5f,paint);
        }
        @Override protected void onDraw(Canvas canvas){
            float w=getWidth(),cx=w*.5f,cy=mid(),span=getHeight()-top();
            if(span<dp(40))return;
            paint.setColor(0x1c2268ae);paint.setStrokeWidth(dp(1));
            canvas.drawLine(dp(18),top(),w-dp(18),top(),paint);
            if(remote){
                float r=radius(),yc=discY(),knob=r*.32f;
                boolean stacked=yc-r-top()>dp(70);
                float labelY=stacked?(top()+yc-r)*.5f:(top()+discBottom())*.5f;
                if(count>0&&!wheel){
                    paint.setColor(0x1411af97);
                    float left=firstX<cx?dp(6):cx+dp(2);
                    canvas.drawRoundRect(left,top()+dp(5),left+cx-dp(8),getHeight()-dp(6),dp(18),dp(18),paint);
                }
                paint.setColor(0x265792e9);
                canvas.drawLine(cx,top()+dp(15),cx,yc-r-dp(6),paint);
                drawDisc(canvas,cx,yc,r,knob);
                for(int i=0;i<2;i++){
                    float x=stacked?cx*(i==0?.5f:1.5f):i==0?(cx-r)*.5f:w-(cx-r)*.5f;
                    caption(canvas,i==0?t("左键","Left"):t("右键","Right"),x,labelY,16,INK);
                    if(stacked && yc-r-top()>dp(112))caption(canvas,i==0?t("轻点再按住拖拽","Tap, hold to drag"):t("轻点","Tap"),x,labelY+dp(24),12,SUB);
                }
            }else{
                drawPad(canvas,cx,cy);
                if(expansion>0){
                    float r=radius(),yc=discY();
                    canvas.save();
                    canvas.scale(expansion,expansion,cx,yc);
                    drawDisc(canvas,cx,yc,r,r*.32f);
                    canvas.restore();
                }
            }
        }
        private void drawDisc(Canvas canvas,float cx,float yc,float r,float knob){
                paint.setStrokeWidth(density);
                paint.setColor(remote?(wheel?0x26ffffff:0x56ffffff):0xc4ffffff);
                canvas.drawCircle(cx,yc,r,paint);
                paint.setStyle(Paint.Style.STROKE);
                paint.setColor(paging?0xffbf661a:wheel?0x90019c83:0x4b45958b);
                canvas.drawCircle(cx,yc,r,paint);
                paint.setStrokeCap(Paint.Cap.ROUND);
                paint.setStrokeWidth(Math.max(1,r*.025f));
                canvas.save();
                canvas.translate(cx,yc);
                for(int i=0;i<4;i++){
                    paint.setColor(wheel && (i==0?-ballY:i==1?ballX:i==2?ballY:-ballX)>.2f?JADE:0x9975a99d);
                    canvas.drawLine(-r*.09f,-r*.72f,0,-r*.81f,paint);
                    canvas.drawLine(0,-r*.81f,r*.09f,-r*.72f,paint);
                    canvas.rotate(90);
                }
                canvas.restore();
                paint.setStyle(Paint.Style.FILL);
                float bx=cx+ballX*travel(),by=yc+ballY*travel();
                paint.setColor(0x204f86ce);
                canvas.drawCircle(bx,by+knob*.11f,knob*1.08f,paint);
                matrix.setScale(knob*1.45f,knob*1.45f);
                matrix.postTranslate(bx-knob*.32f,by-knob*.52f);
                gloss.setLocalMatrix(matrix);paint.setShader(gloss);paint.setAlpha(255);
                canvas.drawCircle(bx,by,knob,paint);
                paint.setShader(null);paint.setColor(0xbbffffff);
                canvas.drawCircle(bx,by,knob*.16f,paint);
                if(paging){
                    paint.setColor(0xffaf520c);
                    caption(canvas,t("滚动","Scroll"),cx,yc-r-dp(11),12,0xff99501a);
                    paint.setStrokeWidth(dp(3));paint.setStyle(Paint.Style.STROKE);
                    canvas.drawCircle(bx,by,knob+dp(2),paint);paint.setStyle(Paint.Style.FILL);
                }
                if(drag && wheel){
                    paint.setStyle(Paint.Style.STROKE);
                    canvas.drawCircle(bx,by,knob*.83f,paint);
                    paint.setStyle(Paint.Style.FILL);
                }
        }
        private void drawPad(Canvas canvas,float cx,float cy){
                paint.setColor(0x38538779);
                paint.setStrokeCap(Paint.Cap.ROUND);
                paint.setStrokeWidth(density*1.9f);
                if(dots!=null && dots.length>0)canvas.drawPoints(dots,paint);
                if(expansion>0){
                    if(count==0 && discY()-radius()-top()>dp(48))
                        caption(canvas,t("推球移动 · 按住翻页","Push to move · Hold to scroll"),cx,(top()+discY()-radius())/2,12,INK);
                }else if(count==0 && cy+dp(26)<discBottom()){
                    caption(canvas,t("单指移动 · 轻点再按住拖拽","Drag: tap, then hold and move"),cx,cy-dp(11),15,INK);
                    caption(canvas,t("双指滚动 · 双指轻点右键","Two fingers: scroll or tap for right-click"),cx,cy+dp(13),12,SUB);
                }
                if(wheel)return;
                for(int i=0;i<Math.min(count,3);i++){
                    float x=points[2*i],y=points[2*i+1];
                    paint.setColor(0x24069c82);canvas.drawCircle(x,y,dp(31),paint);
                    paint.setColor(drag?JADE:0x99019585);canvas.drawCircle(x,y,dp(12),paint);
                }
        }
        void cancelTouch(){
            frames.removeFrameCallback(roll);removeCallbacks(renew);removeCallbacks(finishTap);
            taps.end(false,0);
            clearTouch();
        }
        private void clearTouch(){
            removeCallbacks(enterPaging);paging=false;
            count=peak=0;drag=wheel=ending=moved=false;
            if(spring!=null)spring.cancel();
            ballX=ballY=0;invalidate();
        }
        private void release(){
            float fromX=ballX,fromY=ballY;
            boolean recenter=wheel;
            cancelTouch();
            if(!remote || recenter)motion.reset();
            if(recenter && (fromX!=0 || fromY!=0) && ValueAnimator.areAnimatorsEnabled()){
                spring=ValueAnimator.ofFloat(1,0);
                spring.setDuration(270);
                spring.setInterpolator(new android.view.animation.OvershootInterpolator(.8f));
                spring.addUpdateListener(a->{float f=(float)a.getAnimatedValue();ballX=f*fromX;ballY=f*fromY;invalidate();});
                spring.start();
            }
        }
        private void scroll(float dx,float dy){
            motion.wheel(dx,dy);
            boolean fine=link!=null && link.smoothPointer();
            int unit=fine?1:120;
            int x=motion.wheelX(unit),y=motion.wheelY(unit);
            if(x!=0 || y!=0)send(fine?"wheel":"scroll",x,y);
        }
        @Override public boolean onTouchEvent(MotionEvent e){
            int action=e.getActionMasked();
            if(action==MotionEvent.ACTION_DOWN){
                if(e.getY()<top())return false;
                getParent().requestDisallowInterceptTouchEvent(true);
                if(!ready || reveal!=null)return true;
                if(!remote)requestUnbufferedDispatch(e);
                removeCallbacks(finishTap);
                double distance=Math.hypot(e.getX()-getWidth()*.5f,e.getY()-discY());
                boolean onDisc=(remote || stickOpen) && distance<=radius()+dp(3);
                knobTap=onDisc && !remote && distance<=Math.max(dp(22),radius()*.38f);
                if(onDisc)tapZone=knobTap?Target.KNOB:Target.OTHER;
                else if(remote)tapZone=e.getX()<getWidth()/2f?Target.AIR_LEFT:Target.OTHER;
                else tapZone=Target.PAD;
                boolean second=taps.resume(tapZone,e.getEventTime(),e.getX(),e.getY(),
                        ViewConfiguration.getDoubleTapTimeout(),doubleSlop);
                if(second)clearTouch();else cancelTouch();
                firstX=lastX=e.getX();firstY=lastY=e.getY();
                count=peak=1;points[0]=firstX;points[1]=firstY;
                wheel=onDisc;
                if(!remote || wheel || second)motion.reset();
                if(tapZone==Target.AIR_LEFT && !second){
                    motion.reset();
                    ignoreGyroUntil=Math.max(ignoreGyroUntil,e.getEventTime()+100);
                }
                if(wheel && remote)push(firstX,firstY);
                if(knobTap && !second)postDelayed(enterPaging,350);
                if(second){
                    drag=true;postDelayed(renew,350);
                }
                invalidate();return true;
            }
            if(count==0)return true;
            if(action==MotionEvent.ACTION_CANCEL || !ready){release();return true;}
            int fingers=e.getPointerCount();
            if(action==MotionEvent.ACTION_POINTER_DOWN){
                if(remote || wheel || drag || ending || fingers>3){release();return true;}
                count=peak=fingers;
                initialSpan=span(e);
                lastX=firstX=(e.getX(0)+e.getX(1))*.5f;
                lastY=firstY=(e.getY(0)+e.getY(1))*.5f;
                motion.reset();
            }
            if(action==MotionEvent.ACTION_POINTER_UP){
                if(fingers==2 && Math.abs(span(e)-initialSpan)>slop)moved=true;
                ending=true;count=fingers-1;invalidate();return true;
            }
            if(action==MotionEvent.ACTION_UP){
                if(peak==1 && Math.hypot(e.getX()-firstX,e.getY()-firstY)>slop)moved=true;
                boolean tap=!drag && !paging && (!wheel || knobTap) && !moved && e.getEventTime()-e.getDownTime()<450;
                boolean arm=tap && peak==1 && tapZone!=Target.OTHER;
                if(drag){
                    long held=e.getEventTime()-e.getDownTime();
                    boolean quickAir=remote && held<PointerMotion.TapSequence.AIR_HOLD_MS &&
                        Math.hypot(e.getX()-firstX,e.getY()-firstY)<=slop*2;
                    taps.end(quickAir || !moved,held);
                    if(quickAir){
                        motion.reset();
                        ignoreGyroUntil=e.getEventTime()+65;
                    }
                }
                if(tap && !arm){
                    String op=remote?(firstX<getWidth()/2f?"left":"right"):PointerMotion.tap(peak);
                    if(op!=null)send(op,0,0);
                }
                release();
                if(arm){
                    taps.first(tapZone,e.getEventTime(),e.getX(),e.getY());
                    postDelayed(finishTap,ViewConfiguration.getDoubleTapTimeout());
                }
                return true;
            }
            if(ending || count!=fingers)return true;
            if(count==2 && Math.abs(span(e)-initialSpan)>slop)moved=true;
            for(int i=0;i<count;i++){points[2*i]=e.getX(i);points[2*i+1]=e.getY(i);}
            float x=count==1?e.getX():(e.getX(0)+e.getX(1))*.5f;
            float y=count==1?e.getY():(e.getY(0)+e.getY(1))*.5f;
            if(!moved && Math.hypot(x-firstX,y-firstY)>(remote?slop:slop*.55f))moved=true;
            if(action==MotionEvent.ACTION_MOVE && (moved || wheel)){
                float dx=x-lastX,dy=y-lastY;
                if(wheel){
                    if(remote || moved || paging)push(x,y);
                }else if(!remote && count==1){
                    motion.pad(dx/density,dy/density);
                    long sample=android.os.SystemClock.elapsedRealtime()-
                            Math.max(0,android.os.SystemClock.uptimeMillis()-e.getEventTime());
                    sendMotion(sample);
                }else if(!remote && count==2){
                    if(Math.abs(dx)>Math.abs(dy))scroll(-dx/density,0);else scroll(0,dy/density);
                }
                lastX=x;lastY=y;
            }
            invalidate();return true;
        }
        private float span(MotionEvent e){
            return (float)Math.hypot(e.getX(0)-e.getX(1),e.getY(0)-e.getY(1));
        }
    }
}



