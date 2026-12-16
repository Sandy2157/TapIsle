package com.desklink.app;

import android.app.Activity;
import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.Matrix;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Rect;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.content.res.ColorStateList;
import android.os.Bundle;

import com.google.zxing.BarcodeFormat;
import com.google.zxing.BinaryBitmap;
import com.google.zxing.DecodeHintType;
import com.google.zxing.MultiFormatReader;
import com.google.zxing.RGBLuminanceSource;
import com.google.zxing.Result;
import com.google.zxing.common.HybridBinarizer;

import java.util.Arrays;
import java.util.EnumMap;
import java.util.Map;

import android.hardware.camera2.*;
import android.view.*;
import android.widget.*;
import android.graphics.SurfaceTexture;
import android.util.Size;
import android.content.pm.PackageManager;
import java.util.concurrent.*;


public class QrScanActivity extends Activity {
    public static final String EXTRA_RESULT = "scan_result";
    private static final int INK = 0xff10213a;
    private static final int WHITE = 0xfff7fbff;
    private String aim() { return Lang.t("对准电脑上的手机连接二维码", "Point at the app QR code on your PC"); }
    private final TextView[] presets = new TextView[3];
    private TextView retry, scaleText;
    private float zoom = 1f, cameraLimit = 1f, previewScale = 1f;
    private CaptureRequest.Builder request;
    private Rect sensor;
    private boolean zoomQueued;

    private int dp(int n) { return Math.round(getResources().getDisplayMetrics().density*n); }

    private GradientDrawable pill(int color) {
        GradientDrawable shape = new GradientDrawable();
        shape.setCornerRadius(dp(40));
        shape.setColor(color);
        return shape;
    }

    private TextView label(String text, int sp, int color) {
        TextView v = new TextView(this);
        v.setText(text);
        v.setTextSize(sp);
        v.setTextColor(color);
        v.setGravity(Gravity.CENTER);
        return v;
    }

    private TextView button(String text) {
        TextView v = label(text, 15, WHITE);
        v.setMinHeight(dp(48));
        v.setMinWidth(dp(52));
        v.setFocusable(true);
        v.setBackground(pill(0xff223953));
        v.setForeground(new RippleDrawable(ColorStateList.valueOf(0x453db9ff), null, pill(WHITE)));
        return v;
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        Lang.init(this);
        if (state != null) zoom = state.getFloat("zoom", 1f);
        getWindow().setStatusBarColor(INK);
        getWindow().setNavigationBarColor(INK);
        getWindow().getDecorView().setSystemUiVisibility(0);
        boolean compact = getResources().getConfiguration().screenHeightDp < 500;
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setGravity(Gravity.CENTER_HORIZONTAL);
        box.setBackgroundColor(INK);

        TextView title = label(Lang.t("扫码连接", "Scan QR"), 18, WHITE);
        title.setTypeface(android.graphics.Typeface.DEFAULT_BOLD);
        title.setPadding(0,dp(16),0,dp(14));
        if (!compact) box.addView(title);
        FrameLayout finder = new FrameLayout(this);
        preview = new TextureView(this);
        finder.addView(preview,new FrameLayout.LayoutParams(-1,-1));
        finder.addView(new View(this) {
            private final Paint line = new Paint(Paint.ANTI_ALIAS_FLAG);
            @Override protected void onDraw(Canvas canvas) {
                float half = Math.min(getWidth(),getHeight()) * .34f;
                line.setStyle(Paint.Style.STROKE);
                line.setStrokeWidth(dp(3));
                line.setStrokeCap(Paint.Cap.ROUND);
                line.setColor(0xff97dfff);
                canvas.save();
                canvas.translate(getWidth()/2f,getHeight()/2f);
                for (int i=0;i<4;i++) {
                    canvas.drawLine(-half,-half,-half*.80f,-half,line);
                    canvas.drawLine(-half,-half,-half,-half*.80f,line);
                    canvas.rotate(90);
                }
                canvas.restore();
            }
        },new FrameLayout.LayoutParams(-1,-1));
        scaleText=label("",13,WHITE);
        scaleText.setBackground(pill(0xa3142337));
        scaleText.setPadding(dp(14),dp(6),dp(14),dp(6));
        FrameLayout.LayoutParams scalePos=new FrameLayout.LayoutParams(-2,-2,Gravity.CENTER_HORIZONTAL|Gravity.BOTTOM);
        scalePos.bottomMargin=dp(12);
        finder.addView(scaleText,scalePos);
        retry=button(Lang.t("重试相机", "Retry"));
        retry.setPadding(dp(24),0,dp(24),0);
        retry.setVisibility(View.GONE);
        retry.setOnClickListener(v -> {
            if(permitted())startCamera();
            else if(shouldShowRequestPermissionRationale(android.Manifest.permission.CAMERA))ask();
            else startActivity(new Intent(android.provider.Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                    android.net.Uri.parse("package:"+getPackageName())));
        });
        finder.addView(retry,new FrameLayout.LayoutParams(-2,-2,Gravity.CENTER));
        box.addView(finder,new LinearLayout.LayoutParams(-1,0,1));

        hint=label(aim(),15,WHITE);
        hint.setPadding(dp(16),dp(16),dp(16),dp(4));
        box.addView(hint);
        if (!compact) box.addView(label(Lang.t("双指缩放或点按倍率", "Pinch or tap a zoom level"), 13, 0xffa9c2de));
        LinearLayout actions=new LinearLayout(this);
        actions.setGravity(Gravity.CENTER_VERTICAL);
        actions.setPadding(dp(16),dp(compact?4:16),dp(16),dp(compact?6:22));
        TextView back=button(Lang.t("返回", "Back"));
        back.setOnClickListener(v -> finish());
        actions.addView(back,new LinearLayout.LayoutParams(0,-2,1));
        LinearLayout lens=new LinearLayout(this);
        lens.setBackground(pill(0xff223953));
        lens.setPadding(dp(4),dp(4),dp(4),dp(4));
        for (int i=0;i<presets.length;i++) {
            int level=i+1;
            TextView option=presets[i]=button(level+"×");
            option.setContentDescription(Lang.t("缩放到 ", "Zoom to ")+level+Lang.t(" 倍", "×"));
            option.setOnClickListener(v -> setZoom(level));
            lens.addView(option,new LinearLayout.LayoutParams(0,-2,1));
        }
        LinearLayout.LayoutParams lensParams=new LinearLayout.LayoutParams(0,-2,2.25f);
        lensParams.leftMargin=dp(14);
        actions.addView(lens,lensParams);
        box.addView(actions,new LinearLayout.LayoutParams(getResources().getConfiguration().screenWidthDp>560?dp(560):-1,-2));
        setContentView(box);
        showZoom();
        ScaleGestureDetector pinch = new ScaleGestureDetector(this,
                new ScaleGestureDetector.SimpleOnScaleGestureListener(){
            @Override public boolean onScale(ScaleGestureDetector detector){
                setZoom(zoom * detector.getScaleFactor());
                return true;
            }
        });
        preview.setOnTouchListener((v,e)->{pinch.onTouchEvent(e);return true;});
        preview.setSurfaceTextureListener(new TextureView.SurfaceTextureListener(){
            public void onSurfaceTextureAvailable(SurfaceTexture t,int w,int h){ startCamera(); }
            public void onSurfaceTextureSizeChanged(SurfaceTexture t,int w,int h){ fit(); }
            public boolean onSurfaceTextureDestroyed(SurfaceTexture t){ stopCamera(); return true; }
            public void onSurfaceTextureUpdated(SurfaceTexture t){ sample(); }
        });
        if (!permitted() && state == null) ask();
    }

    private TextureView preview;
    private TextView hint;
    private CameraDevice camera;
    private CameraCaptureSession session;
    private Surface surface;
    private Size size;
    private boolean resumed, opening, busy, rotated;
    private int generation;
    private long nextFrame;
    // The preview has a single in-flight decode. Reuse its readback buffers.
    private Bitmap sampleBuffer;
    private int[] samplePixels;
    private final ExecutorService decoder = Executors.newSingleThreadExecutor();

    private boolean permitted(){
        return checkSelfPermission(android.Manifest.permission.CAMERA)==PackageManager.PERMISSION_GRANTED;
    }
    private void ask(){ requestPermissions(new String[]{android.Manifest.permission.CAMERA}, 12); }
    @Override public void onRequestPermissionsResult(int code,String[] names,int[] results){
        super.onRequestPermissionsResult(code,names,results);
        if (permitted()) startCamera();
        else showRetry(Lang.t("需要相机权限，也可返回手动配对", "Allow camera access or pair manually."));
    }
    @Override protected void onSaveInstanceState(Bundle b){
        super.onSaveInstanceState(b);
        b.putFloat("zoom",zoom);
    }
    @Override protected void onResume(){super.onResume(); resumed=true; if(permitted())startCamera(); else showRetry(Lang.t("需要相机权限，也可返回手动配对", "Allow camera access or pair manually."));}
    @Override protected void onPause(){resumed=false; stopCamera(); super.onPause();}
    @Override protected void onDestroy(){decoder.shutdownNow(); super.onDestroy();}

    private void stopCamera(){
        generation++;
        opening=false;
        request=null;
        if(session!=null){session.close();session=null;}
        if(camera!=null){camera.close();camera=null;}
        if(surface!=null){surface.release();surface=null;}
    }
    private void failed(int id){
        if(id!=generation)return;
        stopCamera();
        showRetry(Lang.t("相机暂不可用，可重试或返回手动配对", "Camera unavailable. Retry or pair manually."));
    }
    private void showRetry(String message) {
        hint.setText(message);
        retry.setText(permitted() ? Lang.t("重试相机", "Retry") : Lang.t("允许相机访问", "Allow camera"));
        retry.setVisibility(View.VISIBLE);
    }
    private void showZoom(){
        scaleText.setText(String.format(java.util.Locale.ROOT,"%.1f×",zoom));
        for(int i=0;i<presets.length;i++){
            boolean active=Math.abs(zoom-(i+1))<.06f;
            TextView v=presets[i];
            if(v.getTag()!=null && v.isSelected()==active)continue;
            v.setTag(Boolean.TRUE);
            v.setSelected(active);
            v.setTextColor(active ? INK : WHITE);
            v.setBackground(pill(active ? 0xff99dfff : 0));
        }
    }
    private void setZoom(float value) {
        float target=Math.max(1f,Math.min(3f,value));
        if(target==zoom)return;
        zoom=target;
        if(zoomQueued)return;
        zoomQueued=true;
        preview.postOnAnimation(()->{
            zoomQueued=false;
            showZoom();
            applyZoom();
        });
    }

    private void applyZoom() {
        if(session==null || request==null)return;
        float cameraZoom = Math.min(zoom,cameraLimit);
        try {
            if(sensor!=null && cameraLimit>1f) {
                int dx = (int)((sensor.width()-sensor.width()/cameraZoom)*.5f);
                int dy = (int)((sensor.height()-sensor.height()/cameraZoom)*.5f);
                Rect crop = new Rect(sensor);
                crop.inset(dx,dy);
                request.set(CaptureRequest.SCALER_CROP_REGION, crop);
            }
            session.setRepeatingRequest(request.build(),null,null);
        } catch (Exception unsupported) {
            // Some camera drivers reject a crop even when they report zoom support.
            try {
                cameraLimit=cameraZoom=1f;
                request.set(CaptureRequest.SCALER_CROP_REGION,null);
                session.setRepeatingRequest(request.build(),null,null);
            } catch (Exception e) { failed(generation); return; }
        }
        previewScale=zoom/cameraZoom;
        fit();
    }
    private void fit(){
        if(size==null || preview.getWidth()==0 || preview.getHeight()==0)return;
        float ratio=(float)size.getWidth()/size.getHeight();
        int rotation=getWindowManager().getDefaultDisplay().getRotation();
        boolean quarter = rotation==Surface.ROTATION_90 || rotation==Surface.ROTATION_270;
        float aspect=(float)preview.getWidth()/preview.getHeight();
        float scale=((rotated != quarter)?1/ratio:ratio)/aspect;
        Matrix m=new Matrix();
        m.setScale(previewScale*Math.max(1,scale), previewScale*Math.max(1,1/scale),preview.getWidth()/2f,preview.getHeight()/2f);
        if (quarter) m.preScale(aspect,1/aspect,preview.getWidth()/2f,preview.getHeight()/2f);
        m.preRotate(-90*rotation,preview.getWidth()/2f,preview.getHeight()/2f);
        preview.setTransform(m);
    }
    private void startCamera(){
        if(!resumed || opening || camera!=null || !preview.isAvailable() || !permitted())return;
        int id=++generation;
        opening=true;
        hint.setText(aim());
        retry.setVisibility(View.GONE);
        previewScale=1f;
        try {
            CameraManager manager=getSystemService(CameraManager.class);
            for(String key:manager.getCameraIdList()){
                CameraCharacteristics c=manager.getCameraCharacteristics(key);
                if(!Integer.valueOf(CameraCharacteristics.LENS_FACING_BACK).equals(c.get(CameraCharacteristics.LENS_FACING)))continue;
                Size[] sizes=c.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP).getOutputSizes(SurfaceTexture.class);
                size=java.util.Collections.min(Arrays.asList(sizes),java.util.Comparator.comparingInt(v ->
                    Math.abs(v.getWidth()-1280)+Math.abs(v.getHeight()-720)));
                rotated=c.get(CameraCharacteristics.SENSOR_ORIENTATION)%180!=0;
                sensor=c.get(CameraCharacteristics.SENSOR_INFO_ACTIVE_ARRAY_SIZE);
                Float limit=c.get(CameraCharacteristics.SCALER_AVAILABLE_MAX_DIGITAL_ZOOM);
                cameraLimit=sensor!=null && limit!=null && limit>1 ? Math.min(3f,limit) : 1f;
                fit();
                preview.getSurfaceTexture().setDefaultBufferSize(size.getWidth(),size.getHeight());
                surface=new Surface(preview.getSurfaceTexture());
                manager.openCamera(key,new CameraDevice.StateCallback(){
                    public void onDisconnected(CameraDevice d){ d.close(); failed(id); }
                    public void onError(CameraDevice d,int error){ d.close(); failed(id); }
                    public void onOpened(CameraDevice d){
                        if(id!=generation){d.close();return;}
                        camera=d;
                        try{
                            CaptureRequest.Builder req=d.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW);
                            req.addTarget(surface);
                            for(int mode:c.get(CameraCharacteristics.CONTROL_AF_AVAILABLE_MODES))
                                if(mode==CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_PICTURE)
                                    req.set(CaptureRequest.CONTROL_AF_MODE,mode);
                            d.createCaptureSession(Arrays.asList(surface),new CameraCaptureSession.StateCallback(){
                                public void onConfigureFailed(CameraCaptureSession s){failed(id);}
                                public void onConfigured(CameraCaptureSession s){
                                    if(id!=generation){s.close();return;}
                                    session=s;
                                    request=req;
                                    applyZoom();
                                }
                            },null);
                        }catch(Exception e){failed(id);}
                    }
                },null);
                return;
            }
        }catch(Exception ignored){}
        failed(id);
    }

    private void sample(){
        long now=android.os.SystemClock.elapsedRealtime();
        if(session==null || busy || now<nextFrame || isFinishing())return;
        nextFrame=now+200;
        int id=generation;
        try{
            float ratio=(float)preview.getWidth()/Math.max(1,preview.getHeight());
            int h=Math.max(1,(int)Math.min(800,1000/ratio)), w=Math.max(1,(int)(h*ratio));
            if(sampleBuffer==null || sampleBuffer.getWidth()!=w || sampleBuffer.getHeight()!=h) {
                sampleBuffer=Bitmap.createBitmap(w,h,Bitmap.Config.ARGB_8888);
                samplePixels=new int[w*h];
            }
            Bitmap frame=preview.getBitmap(sampleBuffer);
            if(frame==null)return;
            busy=true;
            decoder.execute(()->{
                String result=null;
                try{result=readCode(frame,samplePixels);}catch(Exception ignored){}
                String text=result;
                runOnUiThread(()->{
                    busy=false;
                    if(text==null || text.isEmpty() || id!=generation || !resumed)return;
                    if(!text.startsWith("tapisle://pair?") && !text.startsWith("keydeck://pair?")){
                        hint.setText(Lang.t("请对准电脑上的手机 App 配对码", "Use the app pairing code on your PC."));
                        return;
                    }
                    stopCamera();
                    setResult(RESULT_OK,new Intent().putExtra(EXTRA_RESULT,text));
                    finish();
                });
            });
        }catch(RuntimeException e){failed(id);}
    }

    private String readCode(Bitmap bitmap, int[] pixels) throws Exception {
            int width = bitmap.getWidth();
            int height = bitmap.getHeight();
            bitmap.getPixels(pixels, 0, width, 0, 0, width, height);

            RGBLuminanceSource source = new RGBLuminanceSource(width, height, pixels);
            BinaryBitmap binary = new BinaryBitmap(new HybridBinarizer(source));
            MultiFormatReader reader = new MultiFormatReader();
            Map<DecodeHintType, Object> hints = new EnumMap<>(DecodeHintType.class);
            hints.put(DecodeHintType.POSSIBLE_FORMATS, Arrays.asList(BarcodeFormat.QR_CODE));
            hints.put(DecodeHintType.TRY_HARDER, Boolean.TRUE);
            reader.setHints(hints);
            Result result = reader.decodeWithState(binary);
            return result == null ? null : result.getText();
    }

}
