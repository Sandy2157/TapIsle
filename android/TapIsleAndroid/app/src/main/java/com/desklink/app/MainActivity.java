package com.desklink.app;

import android.Manifest;
import android.animation.Animator;
import android.animation.AnimatorListenerAdapter;
import android.animation.ValueAnimator;
import android.app.Activity;
import android.app.Dialog;
import android.app.DownloadManager;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.ServiceConnection;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.graphics.Rect;
import android.graphics.Typeface;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.net.ConnectivityManager;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.os.Build;
import android.os.Bundle;
import android.os.IBinder;
import android.provider.Settings;
import android.text.InputType;
import android.text.method.ScrollingMovementMethod;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.FrameLayout;
import android.widget.CheckBox;
import android.view.MotionEvent;
import android.view.ViewTreeObserver;
import android.view.Window;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.widget.EditText;
import android.widget.GridLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.view.animation.AccelerateInterpolator;
import android.view.animation.DecelerateInterpolator;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import java.net.HttpURLConnection;
import java.net.URL;
import android.os.Environment;
import org.json.JSONArray;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.List;

public final class MainActivity extends Activity implements LinkService.Listener {
    private static final int REQUEST_FILE = 1001;
    private static final int REQUEST_SCAN = 1002;
    private ScrollView mainScroll;
    private int savedScrollY = -1;
    private int focusScrollY = -1;
    private ConnectivityManager.NetworkCallback networkCallback;
    private boolean glass;
    private static final int C_BG = 0xFFF0F7F4;
    private static final int C_CARD = 0xFFFFFFFF;
    private static final int C_TEXT = 0xFF162F30;
    private static final int C_MUTED = 0xFF506867;
    private static final int C_ACCENT = 0xFF00796A;
    private static final int C_ACCENT_SOFT = 0xFFE3F7F0;
    private static final int C_GREEN = 0xFF16A34A;
    private static final int C_RED = 0xFFDC2626;
    private static final int C_LINE = 0xFFD6E9E2;

    private LinkService service;
    private boolean bound;
    private TextView statusDot;
    private TextView statusTitle;
    private TextView statusDetail;
    private TextView networkBanner;
    private TextView connectButton;
    private TextView lastLabel;
    private static final java.util.List<String> SYSTEM_PRESETS = java.util.Arrays.asList(
            "lock", "sleep", "show_desktop", "mute", "volume_up", "volume_down", "close_window", "task_manager");
    private GridLayout shortcutGrid;
    private final TextView[] tabs = new TextView[5];
    private ControlPage controls;
    private void syncControls() {
        if (controls != null) controls.bind(service, section == 1 && appVisible && hasWindowFocus());
    }
    private ScrollView[] sections;
    private ValueAnimator pageMotion;
    private int section = -1;
    private TextView connectionCaption;
    private EditText filter;
    private volatile long lastProgressTime;
    private TextView shortcutEmpty;
    private ProgressBar fileProgress;
    private TextView fileText;
    private EditText textTransferInput;
    private List<Shortcut> shortcuts;
    private DiscoveryClient discovery;
    private Dialog pairingSheet;
    private Dialog networkWarningDialog;
    private boolean pairingAwaitingResult;
    private boolean autoStopNoticeShown;
    private final Runnable networkPoll = new Runnable() {
        @Override public void run() {
            refreshNetworkBanner();
            if (networkBanner != null) networkBanner.postDelayed(this, 3000);
        }
    };

    private boolean appVisible;
    private final ServiceConnection connection = new ServiceConnection() {
        @Override
        public void onServiceConnected(ComponentName name, IBinder binder) {
            service = ((LinkService.LocalBinder) binder).service();
            bound = true;
            service.setListener(MainActivity.this);
            service.setAppVisible(appVisible);
            syncControls();
            updateLastLabel();
        }

        @Override
        public void onServiceDisconnected(ComponentName name) {
            bound = false;
            service = null;
            syncControls();
        }
    };

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        Lang.init(this);
        Window window = getWindow();
        glass=getSharedPreferences("appearance",MODE_PRIVATE).getBoolean("glass",false);
        window.setStatusBarColor(C_BG);
        window.setNavigationBarColor(C_CARD);
        if (Build.VERSION.SDK_INT >= 23) {
            window.getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR);
        }
        buildUi();
        if (savedInstanceState != null) controls.restore(savedInstanceState.getInt("controlMode",controls.defaultMode()));
        selectSection(savedInstanceState == null ? 0 : savedInstanceState.getInt("section", 0));
        registerNetworkWatcher();
        requestRuntimePermissions();
        shortcuts = ShortcutStore.load(this);
        rebuildShortcuts();
        if (savedInstanceState != null) {
            filter.setText(savedInstanceState.getCharSequence("filter",""));
            Object draft = getLastNonConfigurationInstance();
            if (draft instanceof String) textTransferInput.setText((String)draft);
            int[] offsets = savedInstanceState.getIntArray("offsets");
            if (offsets != null && offsets.length == sections.length) {
                for (int i = 0; i < sections.length; i++) {
                    ScrollView view = sections[i];
                    int y = offsets[i];
                    if (y > 0) view.getViewTreeObserver().addOnGlobalLayoutListener(new android.view.ViewTreeObserver.OnGlobalLayoutListener() {
                        public void onGlobalLayout() {
                            if (!view.isShown() || view.getHeight() == 0) return;
                            view.getViewTreeObserver().removeOnGlobalLayoutListener(this);
                            view.scrollTo(0, y);
                        }
                    });
                }
            }
        }
        if(section==0) cascade(0);
        startAndBind();
        mainScroll.postDelayed(() -> {
            if (!launchUpdateChecked) {
                launchUpdateChecked = true;
                if (Prefs.autoCheckUpdates(this)) checkForUpdates(true);
            }
        }, 1500);
    }

    @Override
    protected void onResume() {
        super.onResume();
        appVisible = true;
        syncControls();
        refreshNetworkBanner();
        if (networkBanner != null && networkCallback == null) networkBanner.postDelayed(networkPoll, 5000);
        if (savedScrollY >= 0 && mainScroll != null) {
            final int y = savedScrollY;
            final int page = section;
            mainScroll.post(() -> { if (section == page) mainScroll.scrollTo(0, y); });
        }
        if (bound && service != null) {
            service.setListener(this);
            service.setAppVisible(true);
        }
    }

    @Override
    protected void onPause() {
        appVisible = false;
        syncControls();
        if (bound && service != null) service.setAppVisible(false);
        if (networkBanner != null) networkBanner.removeCallbacks(networkPoll);
        if (mainScroll != null) {
            savedScrollY = focusScrollY >= 0 ? focusScrollY : mainScroll.getScrollY();
            focusScrollY = -1;
        }
        View focused = getCurrentFocus();
        if (focused != null) focused.clearFocus();
        if (textTransferInput != null) textTransferInput.clearFocus();
        super.onPause();
    }

    @Override
    public void onWindowFocusChanged(boolean hasFocus) {
        super.onWindowFocusChanged(hasFocus);
        syncControls();
        if (!hasFocus) {
            View focused = getCurrentFocus();
            if (focused != null) focused.clearFocus();
        }
    }

    @Override
    protected void onDestroy() {
        if (pageMotion != null) pageMotion.cancel();
        for (Dialog sheet : new java.util.ArrayList<>(sheets))
            if (sheet != null && sheet.isShowing()) sheet.dismiss();
        if (networkCallback != null) {
            try { ((ConnectivityManager) getSystemService(Context.CONNECTIVITY_SERVICE))
                    .unregisterNetworkCallback(networkCallback); } catch (Exception ignored) { }
            networkCallback = null;
        }
        if (bound) {
            try {
                if (service != null) service.setListener(null);
                unbindService(connection);
            } catch (Exception ignored) {
            }
            bound = false;
        }
        if (discovery != null) discovery.stop();
        super.onDestroy();
    }

    private void startAndBind() {
        Intent intent = new Intent(this, LinkService.class).setAction(LinkService.ACTION_START);
        if (Build.VERSION.SDK_INT >= 26) startForegroundService(intent);
        else startService(intent);
        bindService(new Intent(this, LinkService.class), connection, Context.BIND_AUTO_CREATE);
    }

    private void buildUi() {
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackground(new GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM,
                new int[]{0xFFD8F4E9, 0xFFFFFAF4}));
        root.setClipToPadding(false);
        setContentView(root);

        LinearLayout header = new LinearLayout(this);
        header.setOrientation(LinearLayout.HORIZONTAL);
        header.setGravity(Gravity.CENTER_VERTICAL);
        int edge = dp(Math.max(0, (getResources().getConfiguration().screenWidthDp - 1120)/2));
        boolean shortScreen = getResources().getConfiguration().screenHeightDp < 480;
        header.setPadding(edge + dp(18), dp(shortScreen?3:14), edge + dp(14), dp(shortScreen?3:10));
        header.setBackgroundColor(Color.TRANSPARENT);
        root.addView(header, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        LinearLayout titles = new LinearLayout(this);
        titles.setOrientation(LinearLayout.VERTICAL);
        header.addView(titles, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

        TextView title = new TextView(this);
        title.setText(Lang.t("TapIsle · 键屿", "TapIsle"));
        title.setSingleLine();
        title.setAutoSizeTextTypeUniformWithConfiguration(13,22,1,android.util.TypedValue.COMPLEX_UNIT_SP);
        title.setTextColor(C_TEXT);
        title.setTextSize(23);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        titles.addView(title);

        TextView subtitle = connectionCaption = new TextView(this);
        subtitle.setText(Lang.t("未连接 · 查看设备", "Offline · Devices"));
        subtitle.setOnClickListener(v -> selectSection(4));
        subtitle.setTextColor(C_MUTED);
        subtitle.setTextSize(12);
        subtitle.setPadding(0, dp(2), 0, 0);
        titles.addView(subtitle);

        TextView scanHeader = new TextView(this);
        scanHeader.setText(Lang.t("扫码连接", "Scan QR"));
        scanHeader.setMinHeight(dp(48));
        scanHeader.setTextSize(13);
        scanHeader.setTextColor(C_ACCENT);
        scanHeader.setGravity(Gravity.CENTER);
        scanHeader.setPadding(dp(10), dp(6), dp(8), dp(6));
        scanHeader.setOnClickListener(v -> openQrScanner());
        scanHeader.setBackground(rounded(0xCCFFFFFF,dp(24),Color.WHITE,dp(1)));
        header.addView(scanHeader);

        ImageView settings = new ImageView(this);
        settings.setImageResource(R.drawable.ic_settings_gear);
        settings.setColorFilter(C_TEXT);
        settings.setColorFilter(C_MUTED);
        settings.setContentDescription(Lang.t("设置", "Settings"));
        settings.setPadding(dp(12), dp(6), dp(12), dp(6));
        settings.setOnClickListener(v -> showSettings());
        header.addView(settings, new LinearLayout.LayoutParams(dp(48), dp(48)));

        networkBanner = new TextView(this);
        networkBanner.setTextColor(0xFF8A4B00);
        networkBanner.setBackgroundColor(0xFFFFF1D6);
        networkBanner.setTextSize(12);
        networkBanner.setPadding(dp(16), dp(9), dp(16), dp(9));
        networkBanner.setVisibility(View.GONE);
        networkBanner.setOnClickListener(v -> showInfoSheet(Lang.t("网络提醒", "Network"),
                networkBanner.getText().toString() + Lang.t("\n\n电脑可以连接本机热点，或与手机连接同一 Wi-Fi。返回应用时会尝试恢复连接。", "\n\nUse your phone’s hotspot or connect both devices to the same Wi-Fi. We’ll retry when you return.")));
        root.addView(networkBanner, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        FrameLayout viewport = new FrameLayout(this);
        root.addView(viewport, new LinearLayout.LayoutParams(-1, 0, 1f));
        PageDeck deck = new PageDeck();
        viewport.addView(deck, new FrameLayout.LayoutParams(-1, -1));
        controls = new ControlPage(this);
        View[] cards = {buildShortcutCard(), controls, buildTextCard(), buildFileCard(), buildConnectionCard()};
        sections = new ScrollView[cards.length];
        for (int i = 0; i < cards.length; i++) {
            ScrollView scroll = sections[i] = new ScrollView(this);
            scroll.setVisibility(View.GONE);
            scroll.setFillViewport(true);
            scroll.setClipToPadding(false);
            LinearLayout content = new LinearLayout(this);
            content.setOrientation(LinearLayout.VERTICAL);
            content.setPadding(dp(16), dp(4), dp(16), dp(16));
            content.setFocusableInTouchMode(true);
            if (cards[i] == controls) {
                content.setPadding(dp(12),0,dp(12),dp(10));
                content.addView(controls,new LinearLayout.LayoutParams(-1,0,1f));
            } else content.addView(cards[i]);
            scroll.addView(content, new FrameLayout.LayoutParams(-1, -2));
            deck.addView(scroll, new FrameLayout.LayoutParams(boundedWidth(i==0 ? 1120 : 820), -1, Gravity.CENTER_HORIZONTAL));
        }
        nav = new SectionBar();
        nav.setPadding(dp(6), dp(5), dp(6), dp(5));
        nav.setBackground(rounded(0xEDFFFFFF, dp(64), Color.WHITE, dp(1)));
        nav.setElevation(dp(7));
        nav.setClipToOutline(true);
        nav.setClickable(true);
        nav.setClipChildren(false);
        int[] symbols = { R.drawable.nav_keys, R.drawable.nav_control, R.drawable.nav_text, R.drawable.nav_files, R.drawable.nav_device };
        String[] names = {Lang.t("快捷", "Keys"), Lang.t("功能", "Tools"), Lang.t("文本", "Text"), Lang.t("文件", "Files"), Lang.t("设备", "Device")};
        for (int i = 0; i < tabs.length; i++) {
            int index = i;
            TextView tab = actionButton(names[i], false);
            tab.setTextSize(12);
            tab.setMinHeight(dp(shortScreen ? 50 : 56));
            tab.setIncludeFontPadding(false);
            tab.setCompoundDrawablePadding(dp(3));
            nav.icons[i] = getDrawable(symbols[i]).mutate();
            tab.setCompoundDrawablesWithIntrinsicBounds(null, nav.icons[i], null, null);
            tab.setForeground(null);
            tab.setSingleLine(true);
            tab.setAutoSizeTextTypeUniformWithConfiguration(10,12,1,android.util.TypedValue.COMPLEX_UNIT_SP);
            tab.setBackgroundColor(Color.TRANSPARENT);
            tab.setPadding(dp(4), dp(5), dp(4), dp(5));
            tab.setOnClickListener(v -> selectSection(index));
            tabs[i] = tab;
            nav.addView(tab, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        }
        FrameLayout.LayoutParams params = new FrameLayout.LayoutParams(boundedWidth(532), -2, Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL);
        int gap = params.width > 0 ? 0 : dp(14);
        params.setMargins(gap, 0, gap, dp(shortScreen?6:14));
        viewport.addView(nav, params);
        nav.addOnLayoutChangeListener((v,l,t,r,b,ol,ot,or,ob) -> {
            int inset = b - t + params.bottomMargin;
            for (ScrollView page : sections)
                if (page.getPaddingBottom() != inset) page.setPadding(0,0,0,inset);
            if (ol == l && t < ot && textTransferInput.hasFocus()) nav.post(this::ensureTextInputVisible);
        });
    }

    // Drafts can exceed Android's saved-state transaction limit.
    @Override public Object onRetainNonConfigurationInstance() {
        return textTransferInput.getText().toString();
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        state.putInt("section", section);
        state.putInt("controlMode",controls.mode());
        state.putCharSequence("filter",filter.getText().toString());

        int[] offsets = new int[sections.length];
        for (int i=0;i<sections.length;i++) offsets[i] = sections[i].getScrollY();
        state.putIntArray("offsets", offsets);
    }

    private final java.util.Set<Dialog> sheets = java.util.Collections.newSetFromMap(new java.util.WeakHashMap<Dialog,Boolean>());
    private SectionBar nav;
    private int boundedWidth(int maxDp) {
        return getResources().getConfiguration().screenWidthDp > maxDp ? dp(maxDp) : ViewGroup.LayoutParams.MATCH_PARENT;
    }

    private final class SectionBar extends LinearLayout {
        private final android.graphics.Paint fill = new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);
        private final int slop = android.view.ViewConfiguration.get(MainActivity.this).getScaledTouchSlop();
        private final android.graphics.Paint rim = new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);
        private final android.graphics.drawable.Drawable[] icons = new android.graphics.drawable.Drawable[tabs.length];
        private final android.graphics.Path lens = new android.graphics.Path();
        private final android.graphics.Paint glint = new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);
        private final android.graphics.Matrix shineMatrix = new android.graphics.Matrix();
        private final android.graphics.RadialGradient shine = new android.graphics.RadialGradient(0,0,1,
                new int[]{0xFFFFFFFF,0x94FFFFFF,0x00FFFFFF},new float[]{0,.42f,1},
                android.graphics.Shader.TileMode.CLAMP);
        private int lastIcon;
        private long lastTick;
        private float finger, start, tail, light, edge;
        private long lastFrame;
        private boolean sliding;
        private int hover = -1;
        private android.animation.ValueAnimator settle;
        SectionBar() {
            super(MainActivity.this);
            setWillNotDraw(false);
            rim.setStyle(android.graphics.Paint.Style.STROKE);
            rim.setStrokeWidth(dp(1));
            rim.setColor(0x806E9FCB);
        }
        private int innerWidth() { return Math.max(1, getWidth() - getPaddingLeft() - getPaddingRight()); }
        private int tabAt(float x) { return SheetMotion.section(x - getPaddingLeft(), innerWidth(), tabs.length); }
        private void highlight(int i) {
            if (hover == i) return;
            hover = i;
            for (int n = 0; n < tabs.length; n++) {
                int ink = n == i ? 0xFF004F47 : C_MUTED;
                tabs[n].setTextColor(ink);
                icons[n].setTint(ink);
            }
        }
        void align(int i, boolean animate) {
            highlight(i);
            if (settle != null) settle.cancel();
            if (getWidth() == 0) return;
            float center = getPaddingLeft() + (i + .5f) * innerWidth() / tabs.length;
            if (!animate || !ValueAnimator.areAnimatorsEnabled()) {
                finger = tail = center;
                light = edge = 0;
                invalidate();
                return;
            }
            final float from = finger, behind = tail, initial = light, pressure = edge;
            settle = ValueAnimator.ofFloat(0,1);
            settle.setDuration(330);
            settle.setInterpolator(new DecelerateInterpolator(1.5f));
            settle.addUpdateListener(a -> {
                float f = (float)a.getAnimatedValue();
                finger = from + (center - from)*f;
                tail = behind + (center - behind)*f*(.22f+.78f*f);
                edge = pressure*(1-f)*(1-1.4f*f);
                light = Math.min(1f, (1-f)*(initial + 3*f));
                invalidate();
            });
            settle.start();
        }
        @Override protected void onSizeChanged(int w, int h, int ow, int oh) {
            super.onSizeChanged(w,h,ow,oh);
            if (w <= 0 || h <= 0) return;
            fill.setShader(new android.graphics.LinearGradient(0,0,0,h,
                    new int[]{0xFFEEFFF9,0xE6B4F3DE,0xE091E5CD,0xF5DBF9EE},
                    new float[]{0,.30f,.81f,1},android.graphics.Shader.TileMode.CLAMP));
            glint.setShader(shine);
            if (section >= 0) align(section, false);
        }
        private float clampCenter(float x) {
            float left = getPaddingLeft() + innerWidth() / (2f*tabs.length);
            return Math.max(left, Math.min(getWidth()-left,x));
        }
        @Override protected void onDraw(android.graphics.Canvas canvas) {
            super.onDraw(canvas);
            if (sliding) {
                long now = android.os.SystemClock.uptimeMillis();
                float dt = Math.max(1, Math.min(34, now-lastFrame));
                lastFrame = now;
                tail += (finger-tail)*(1f-(float)Math.exp(-dt/83f));
                if (Math.abs(finger-tail) > .5f) postInvalidateOnAnimation();
            }
            float half = innerWidth() / (2f*tabs.length);
            float lag = (float)Math.tanh((tail-finger)/Math.max(1f,half));
            // The rear of the lens follows more slowly. Pressure flattens the outer edge.
            float squeeze = Math.abs(edge);
            float bend = Math.abs(lag)*(1-squeeze);
            float w = half*(.96f + .29f*bend - .16f*squeeze);
            float h = (getHeight()/2f-getPaddingTop())*(1-.125f*bend+.085f*squeeze+.022f*light);
            float cx = finger + half*(lag*.23f + edge*.14f);
            cx = Math.max(w+dp(2),Math.min(getWidth()-w-dp(2),cx));
            float cy = getHeight()/2f;
            float left = cx-w, right = cx+w;
            float rl = Math.min(w,h*(1+.23f*lag+.48f*Math.min(edge,0)));
            float rr = Math.min(w,h*(1-.23f*lag-.48f*Math.max(edge,0)));
            lens.rewind();
            lens.moveTo(left+rl,cy-h);
            lens.lineTo(right-rr,cy-h);
            lens.cubicTo(right+.3f*rr,cy-h, right+.3f*rr,cy+h, right-rr,cy+h);
            lens.lineTo(left+rl,cy+h);
            lens.cubicTo(left-.3f*rl,cy+h, left-.3f*rl,cy-h, left+rl,cy-h);
            lens.close();
            canvas.drawPath(lens,fill);
            // Move the reflection towards the leading edge without allocating a new shader per frame.
            shineMatrix.setScale(w*(.84f+.25f*bend),h*.89f);
            shineMatrix.postTranslate(cx+w*(-.14f-.48f*lag+.26f*edge),cy-.81f*h);
            shine.setLocalMatrix(shineMatrix);
            glint.setAlpha((int)(105+112*light+35*bend));
            canvas.drawPath(lens,glint);
            canvas.drawPath(lens,rim);
            for (int n=0; n<tabs.length; n++) {
                float center = getPaddingLeft()+(2*n+1)*half;
                float scale = SheetMotion.lensScale(center-finger, half, light);
                tabs[n].setScaleX(scale);
                tabs[n].setScaleY(scale);
            }
        }
        @Override public boolean onInterceptTouchEvent(MotionEvent e) {
            if (e.getActionMasked() == MotionEvent.ACTION_DOWN) {
                start = e.getX();
                sliding = false;
            } else if (e.getActionMasked() == MotionEvent.ACTION_MOVE && Math.abs(e.getX() - start) > slop) {
                if (settle != null) settle.cancel();
                sliding = true;
                lastIcon = section;
                lastFrame = android.os.SystemClock.uptimeMillis()-16;
                track(e.getX());
                return true;
            }
            return false;
        }
        private void track(float x) {
            finger = clampCenter(x);
            edge = SheetMotion.pressure(x-finger, innerWidth()/(2f*tabs.length));
            light = 1f;
            int next = tabAt(x);
            highlight(next);
            float half = innerWidth()/(2f*tabs.length);
            float center = getPaddingLeft()+(2*next+1)*half;
            // Only an actual drag entering the icon zone can tick, never align() or a tap.
            if (sliding && next != lastIcon && Math.abs(finger-center) <= half*.55f) {
                lastIcon = next;
                long now = android.os.SystemClock.uptimeMillis();
                if (now-lastTick >= 55) {
                    lastTick = now;
                    TouchFeedback.pulse(this, android.view.HapticFeedbackConstants.CLOCK_TICK);
                }
            }
            invalidate();
        }
        @Override public boolean onTouchEvent(MotionEvent e) {
            if (!sliding) return super.onTouchEvent(e);
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_MOVE: track(e.getX()); break;
                case MotionEvent.ACTION_UP:
                    sliding = false;
                    int next = tabAt(e.getX());
                    if (section == next) align(section, true); else selectSection(next);
                    break;
                case MotionEvent.ACTION_CANCEL:
                case MotionEvent.ACTION_POINTER_DOWN:
                    sliding = false;
                    align(section, true);
                    break;
            }
            return true;
        }
    }

    private final class PageDeck extends FrameLayout {
        private final int slop = android.view.ViewConfiguration.get(MainActivity.this).getScaledTouchSlop();
        private float x, y;
        private boolean ignore;
        PageDeck() { super(MainActivity.this); }

        private final Rect bounds = new Rect();
        private boolean editingAt(EditText input, MotionEvent event) {
            return input != null && input.isShown() && input.getGlobalVisibleRect(bounds)
                    && bounds.contains((int)event.getRawX(),(int)event.getRawY());
        }
        @Override public boolean onInterceptTouchEvent(MotionEvent e) {
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                    x = e.getX();
                    y = e.getY();
                    ignore = editingAt(filter,e) || editingAt(textTransferInput,e);
                    break;
                case MotionEvent.ACTION_POINTER_DOWN: ignore = true; break;
                case MotionEvent.ACTION_MOVE:
                    if (ignore) break;
                    float dx = e.getX()-x, dy = Math.abs(e.getY()-y);
                    if (Math.abs(dx) > slop && Math.abs(dx) > dy*1.5f) {
                        if (pageMotion != null) pageMotion.end();
                        mainScroll.animate().cancel();
                        follow(dx);
                        return true;
                    }
                    if (dy > slop) ignore = true;
                    break;
            }
            return false;
        }
        private void follow(float dx) {
            boolean edge = (dx > 0 && section == 0) || (dx < 0 && section == tabs.length-1);
            mainScroll.setTranslationX(dx * (edge ? .08f : .32f));
        }
        @Override public boolean onTouchEvent(MotionEvent e) {
            float dx = e.getX()-x;
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_MOVE:
                    if (!ignore) follow(dx);
                    break;
                case MotionEvent.ACTION_UP:
                    if (ignore) break;
                    int next = SheetMotion.swipe(section,tabs.length,dx,getWidth(),
                            e.getEventTime()-e.getDownTime(),slop,getResources().getDisplayMetrics().density);
                    if (next != section) { selectSection(next); break; }
                    rebound();
                    break;
                case MotionEvent.ACTION_CANCEL:
                case MotionEvent.ACTION_POINTER_DOWN:
                    ignore = true;
                    rebound();
                    break;
            }
            return true;
        }
        private void rebound() {
            mainScroll.animate().translationX(0).setDuration(175).setInterpolator(new DecelerateInterpolator()).start();
        }
    }

    private void selectSection(int next) {
        if (section == next) { mainScroll.smoothScrollTo(0, 0); return; }
        int old = section;
        if (old >= 0) {
            if (pageMotion != null) pageMotion.end();
            View focus = getCurrentFocus();
            if (focus != null) {
                android.view.inputmethod.InputMethodManager ime = (android.view.inputmethod.InputMethodManager)
                        getSystemService(INPUT_METHOD_SERVICE);
                ime.hideSoftInputFromWindow(focus.getWindowToken(), 0);
                focus.clearFocus();
            }
            sections[old].animate().cancel();
            sections[old].setTranslationX(0);
            sections[old].setVisibility(View.GONE);
            if (old == 0) for (int i=0; i<shortcutGrid.getChildCount(); i++)
                shortcutGrid.getChildAt(i).clearAnimation();
        }
        section = next;
        syncControls();
        focusScrollY = -1;
        ScrollView page = mainScroll = sections[next];
        page.setVisibility(View.VISIBLE);
        for (int i = 0; i < tabs.length; i++) tabs[i].setSelected(i == next);
        nav.align(next, old >= 0);
        if (old < 0 || !ValueAnimator.areAnimatorsEnabled()) return;

        // The lower edge arrives a little earlier than the top. Both finish at rest.
        float distance = Math.min(dp(116), nav.getWidth()*.30f) * Integer.signum(next-old);
        page.setPivotY(0);
        page.setPivotX((page.getLayoutParams().width > 0 ? page.getLayoutParams().width : ((View)page.getParent()).getWidth())/2f);
        pageMotion = ValueAnimator.ofFloat(0,1);
        pageMotion.setDuration(310);
        pageMotion.setInterpolator(new android.view.animation.LinearInterpolator());
        pageMotion.addUpdateListener(a -> {
            float t = (float)a.getAnimatedValue();
            float offset = distance * SheetMotion.remaining(t);
            float angle = (float)Math.toDegrees(Math.atan2(offset*t,Math.max(dp(220),page.getHeight())));
            page.setTranslationX(offset);
            page.setRotation(angle);
            page.setAlpha(Math.min(1,.48f+2.1f*t));
        });
        pageMotion.addListener(new AnimatorListenerAdapter() {
            @Override public void onAnimationEnd(Animator ended) {
                if (ended == pageMotion) pageMotion = null;
            }
        });
        pageMotion.start();
        if (next == 0) cascade(110);
    }

    private View buildConnectionCard() {
        LinearLayout card = card();
        card.setPadding(dp(18), dp(16), dp(18), dp(16));

        LinearLayout row = new LinearLayout(this);
        row.setGravity(Gravity.CENTER_VERTICAL);
        card.addView(row);

        statusDot = new TextView(this);
        statusDot.setText("●");
        statusDot.setTextSize(14);
        statusDot.setTextColor(C_MUTED);
        statusDot.setPadding(0, 0, dp(6), 0);
        row.addView(statusDot);

        statusTitle = new TextView(this);
        statusTitle.setText(Lang.t("未连接", "Offline"));
        statusTitle.setTextColor(C_TEXT);
        statusTitle.setTextSize(19);
        statusTitle.setTypeface(Typeface.DEFAULT_BOLD);
        row.addView(statusTitle);

        statusDetail = new TextView(this);
        statusDetail.setText(Lang.t("点击下方按钮连接电脑", "Tap Connect to get started."));
        statusDetail.setTextColor(C_MUTED);
        statusDetail.setTextSize(13);
        statusDetail.setPadding(0, dp(8), 0, dp(12));
        card.addView(statusDetail);

        TextView syncClip = new TextView(this);
        syncClip.setText(Lang.t("立即同步手机剪贴板到电脑", "Send phone clipboard to PC"));
        syncClip.setTextColor(C_ACCENT);
        syncClip.setTextSize(13);
        syncClip.setPadding(0, 0, 0, dp(10));
        syncClip.setOnClickListener(v -> {
            if (!requireService()) return;
            service.syncClipboardNow();
            toast(Lang.t("正在同步手机剪贴板…", "Sending clipboard…"));
        });
        card.addView(syncClip);

        TextView manage = new TextView(this);
        manage.setText(Lang.t("连接设置管理  ›", "Settings  ›"));
        manage.setTextColor(C_ACCENT);
        manage.setTextSize(13);
        manage.setPadding(0, 0, 0, dp(10));
        manage.setOnClickListener(v -> showSettings());
        card.addView(manage);

        connectButton = actionButton(Lang.t("连接电脑", "Connect"), true);
        connectButton.setOnClickListener(v -> {
            if (service == null) {
                toast(Lang.t("服务正在启动，请稍候", "Service starting. Try again shortly."));
                return;
            }
            String state = service.state();
            if (LinkService.STATE_CONNECTED.equals(state) || LinkService.STATE_CONNECTING.equals(state)
                    || LinkService.STATE_RECONNECTING.equals(state)) {
                service.disconnect();
            } else {
                showConnectDialog();
            }
        });
        card.addView(connectButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        TextView scan = actionButton(Lang.t("扫码连接（电脑二维码）", "Scan PC code"), false);
        LinearLayout.LayoutParams scanLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        scanLp.topMargin = dp(8);
        scan.setOnClickListener(v -> openQrScanner());
        card.addView(scan, scanLp);

        lastLabel = new TextView(this);
        lastLabel.setTextColor(C_MUTED);
        lastLabel.setTextSize(12);
        lastLabel.setPadding(0, dp(10), 0, 0);
        card.addView(lastLabel);
        return withMargins(card);
    }

    private View buildClipboardCard() {
        LinearLayout card = card();
        card.setPadding(dp(18), dp(16), dp(18), dp(14));
        card.addView(cardTitle(Lang.t("剪贴板", "Clipboard")));

        TextView tip = new TextView(this);
        tip.setText(Lang.t("手动同步，避免在后台偷偷读写。手机剪贴板超过 2 MiB 会拒绝发送。", "Manual only. Phone text is limited to 2 MiB."));
        tip.setTextColor(C_MUTED);
        tip.setTextSize(12);
        tip.setPadding(0, dp(6), 0, dp(12));
        card.addView(tip);

        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        card.addView(row);

        TextView pull = actionButton(Lang.t("拉取电脑剪贴板", "Read PC clipboard"), true);
        pull.setOnClickListener(v -> {
            if (!requireService()) return;
            service.requestClipboard();
        });
        LinearLayout.LayoutParams p1 = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        p1.setMargins(0, 0, dp(5), 0);
        row.addView(pull, p1);

        TextView push = actionButton(Lang.t("发送手机剪贴板", "Send clipboard"), false);
        push.setOnClickListener(v -> {
            if (!requireService()) return;
            String text = readClipboard();
            if (text == null || text.isEmpty()) {
                toast(Lang.t("手机剪贴板没有文本", "Phone clipboard is empty."));
                return;
            }
            service.sendClipboard(text, false);
        });
        LinearLayout.LayoutParams p2 = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        p2.setMargins(dp(5), 0, 0, 0);
        row.addView(push, p2);

        TextView paste = actionButton(Lang.t("发送并粘贴到电脑", "Send and paste on PC"), false);
        paste.setOnClickListener(v -> {
            if (!requireService()) return;
            String text = readClipboard();
            if (text == null || text.isEmpty()) {
                toast(Lang.t("手机剪贴板没有文本", "Phone clipboard is empty."));
                return;
            }
            service.sendClipboard(text, true);
        });
        LinearLayout.LayoutParams p3 = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        p3.topMargin = dp(9);
        card.addView(paste, p3);
        return withMargins(card);
    }

    private View buildShortcutCard() {
        LinearLayout card = card();
        card.setPadding(dp(18), dp(16), dp(18), dp(16));

        LinearLayout header = new LinearLayout(this);
        header.setGravity(Gravity.CENTER_VERTICAL);
        card.addView(header);

        TextView title = cardTitle(Lang.t("快捷键", "Shortcuts"));
        LinearLayout.LayoutParams titleParams = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        header.addView(title, titleParams);

        TextView add = new TextView(this);
        add.setText(Lang.t("＋ 添加", "+ Add"));
        add.setTextColor(C_ACCENT);
        add.setTextSize(13);
        add.setTypeface(Typeface.DEFAULT_BOLD);
        add.setPadding(dp(15), dp(10), dp(15), dp(10));
        add.setBackground(surface(C_ACCENT_SOFT,24));
        pressFeedback(add);
        add.setOnClickListener(v -> showShortcutDialog(null));
        header.addView(add);

        TextView tip = new TextView(this);
        tip.setText(Lang.t("轻触执行，长按编辑或删除", "Tap to run. Hold to edit or delete."));
        tip.setTextColor(C_MUTED);
        tip.setTextSize(12);
        tip.setPadding(0, dp(5), 0, dp(8));
        card.addView(tip);
        pcKeysButton=actionButton(Lang.t("电脑快捷键", "PC keys"),false);
        pcKeysButton.setVisibility(View.GONE);
        pcKeysButton.setOnClickListener(v->{
            pcKeysBody=new LinearLayout(this);
            pcKeysBody.setOrientation(LinearLayout.VERTICAL);
            refreshPcKeys();
            Dialog d=buildSheet(Lang.t("电脑快捷键", "PC keys"),Lang.t("分组和开关跟随电脑", "Groups and switches sync with your PC"),pcKeysBody,78,null,null,null);
            d.setOnDismissListener(dialog->pcKeysBody=null);
        });
        card.addView(pcKeysButton);

        filter = new EditText(this);
        styleField(filter);
        filter.setHint(Lang.t("搜索名称或动作类型", "Search by name or action"));
        filter.setSingleLine(true);
        filter.setTextSize(14);
        filter.addTextChangedListener(new android.text.TextWatcher() {
            public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            public void onTextChanged(CharSequence s, int start, int before, int count) {}
            public void afterTextChanged(android.text.Editable value) { filterShortcuts(); }
        });
        card.addView(filter);
        shortcutEmpty = new TextView(this);
        shortcutEmpty.setText(Lang.t("还没有快捷键，点右上角添加。", "Tap Add to create a shortcut."));
        shortcutEmpty.setTextColor(C_MUTED);
        shortcutEmpty.setTextSize(13);
        shortcutEmpty.setPadding(0, dp(12), 0, dp(12));
        shortcutEmpty.setVisibility(View.GONE);
        card.addView(shortcutEmpty);

        shortcutGrid = new GridLayout(this);
        android.content.res.Configuration config = getResources().getConfiguration();
        int columns = (int) ((Math.min(1120,config.screenWidthDp) - 68) / ((config.screenWidthDp>=600 ? 148 : 118) * Math.max(1f, config.fontScale)));
        shortcutGrid.setColumnCount(Math.max(1, Math.min(7, columns)));
        shortcutGrid.setAlignmentMode(GridLayout.ALIGN_BOUNDS);
        card.addView(shortcutGrid, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        return withMargins(card);
    }

    private View buildFileCard() {
        LinearLayout card = card();
        card.setPadding(dp(18), dp(16), dp(18), dp(14));
        card.addView(cardTitle(Lang.t("WiFi 文件互传", "Wi-Fi files")));

        TextView tip = new TextView(this);
        tip.setText(Lang.t("手机 → 电脑：选择文件发送。电脑 → 手机：在 Windows 端发送，自动保存到“下载/TapIsle”。", "Choose files to send. Files from your PC go to Downloads/TapIsle."));
        tip.setTextColor(C_MUTED);
        tip.setTextSize(12);
        tip.setPadding(0, dp(6), 0, dp(10));
        card.addView(tip);

        TextView choose = actionButton(Lang.t("选择文件发送到电脑", "Send files to PC"), false);
        choose.setOnClickListener(v -> {
            if (!requireService()) return;
            Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
            intent.addCategory(Intent.CATEGORY_OPENABLE);
            intent.setType("*/*");
            intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION);
            startActivityForResult(intent, REQUEST_FILE);
        });
        card.addView(choose, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        fileProgress = new ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal);
        fileProgress.setMax(100);
        fileProgress.setProgress(0);
        LinearLayout.LayoutParams progressParams = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(8));
        progressParams.topMargin = dp(12);
        card.addView(fileProgress, progressParams);

        fileText = new TextView(this);
        fileText.setText(Lang.t("等待文件传输", "Ready to transfer"));
        fileText.setTextColor(C_MUTED);
        fileText.setTextSize(12);
        fileText.setPadding(0, dp(8), 0, dp(10));
        card.addView(fileText);

        TextView downloads = new TextView(this);
        downloads.setText(Lang.t("打开手机下载目录", "Open downloads"));
        downloads.setTextColor(C_ACCENT);
        downloads.setTextSize(13);
        downloads.setPadding(0, dp(4), 0, 0);
        downloads.setOnClickListener(v -> {
            try {
                startActivity(new Intent(DownloadManager.ACTION_VIEW_DOWNLOADS));
            } catch (Exception e) {
                toast(Lang.t("无法打开下载目录", "Cannot open downloads"));
            }
        });
        card.addView(downloads);
        return withMargins(card);
    }

    private View buildTextCard() {
        LinearLayout card = card();
        card.setPadding(dp(18), dp(16), dp(18), dp(14));
        TextView textTitle = new TextView(this);
        textTitle.setText(Lang.t("文本互传", "Text transfer"));
        textTitle.setTextColor(C_TEXT);
        textTitle.setTextSize(17);
        textTitle.setTypeface(Typeface.DEFAULT_BOLD);
        textTitle.setPadding(0, 0, 0, dp(12));
        card.addView(textTitle);

        textTransferInput = new EditText(this);
        textTransferInput.setHint(Lang.t("输入要发送到电脑的文本", "Enter text for your PC"));
        styleField(textTransferInput);
        textTransferInput.setSingleLine(false);
        textTransferInput.setInputType(InputType.TYPE_CLASS_TEXT
                | InputType.TYPE_TEXT_FLAG_MULTI_LINE
                | InputType.TYPE_TEXT_FLAG_CAP_SENTENCES);
        textTransferInput.setMinLines(3);
        textTransferInput.setMaxLines(6);
        textTransferInput.setVerticalScrollBarEnabled(true);
        textTransferInput.setHorizontalScrollBarEnabled(false);
        textTransferInput.setMovementMethod(new ScrollingMovementMethod());
        textTransferInput.setOnFocusChangeListener((v, hasFocus) -> {
            if (hasFocus && mainScroll != null) focusScrollY = mainScroll.getScrollY();
        });
        // Do not auto-scroll on focus: returning from another app would otherwise
        // jump the page back to the text box.  adjustResize keeps it visible while
        // the keyboard is open.
        // The page itself is scrollable; while the user drags inside the text
        // box, keep the gesture for the EditText so a long / multi-line text
        // can actually be scrolled instead of scrolling the whole page.
        textTransferInput.setOnTouchListener((v, event) -> {
            if (event.getAction() == MotionEvent.ACTION_DOWN) {
                v.getParent().requestDisallowInterceptTouchEvent(true);
            } else if (event.getAction() == MotionEvent.ACTION_UP
                    || event.getAction() == MotionEvent.ACTION_CANCEL) {
                v.getParent().requestDisallowInterceptTouchEvent(false);
            }
            return false;
        });
        card.addView(textTransferInput);

        LinearLayout textRow = new LinearLayout(this);
        textRow.setOrientation(LinearLayout.HORIZONTAL);
        textRow.setPadding(0, dp(4), 0, dp(8));
        card.addView(textRow);

        TextView sendText = actionButton(Lang.t("发送", "Send"), true);
        sendText.setOnClickListener(v -> {
            if (!requireService()) return;
            String value = textTransferInput.getText().toString();
            if (value.isEmpty()) {
                toast(Lang.t("请先输入文本", "Enter some text first."));
                return;
            }
            service.sendAction("set_text", value);
            toast(Lang.t("已发送文本到电脑剪贴板", "Sent to PC clipboard"));
        });
        sendText.setTextSize(12f);
        sendText.setPadding(dp(5), dp(12), dp(5), dp(12));
        textRow.addView(sendText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

        TextView readText = actionButton(Lang.t("读取", "Read"), false);
        readText.setOnClickListener(v -> {
            if (!requireService()) return;
            service.requestClipboard();
            toast(Lang.t("正在读取电脑文本…", "Reading PC text…"));
        });
        LinearLayout.LayoutParams readParams = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        readParams.setMargins(dp(8), 0, 0, 0);
        readText.setTextSize(12f);
        readText.setPadding(dp(5), dp(12), dp(5), dp(12));
        textRow.addView(readText, readParams);

        TextView clearText = actionButton(Lang.t("清空", "Clear"), false);
        clearText.setOnClickListener(v -> {
            textTransferInput.setText("");
            toast(Lang.t("已清空输入框", "Text cleared"));
        });
        LinearLayout.LayoutParams clearParams = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 0.62f);
        clearParams.setMargins(dp(8), 0, 0, 0);
        textRow.addView(clearText, clearParams);

        return withMargins(card);
    }

    private View buildFooterCard() {
        LinearLayout card = card();
        card.setPadding(dp(18), dp(14), dp(18), dp(14));
        TextView text = new TextView(this);
        text.setText(Lang.t("前台服务保持连接 · 断网自动重连\n主通道：局域网 WiFi TCP   备用：BLE（仅小消息，不传文件）", "Auto-reconnect via Wi-Fi\nBluetooth LE supports small messages only."));
        text.setTextColor(C_MUTED);
        text.setTextSize(12);
        text.setLineSpacing(dp(3), 1f);
        card.addView(text);
        return withMargins(card);
    }

    private void updateLastLabel() {
        if (lastLabel == null) return;
        String host = Prefs.lastHost(this);
        String name = Prefs.lastServerName(this);
        if (host == null || host.isEmpty()) {
            lastLabel.setText(Lang.t("还没有连接记录", "No recent devices"));
        } else {
            lastLabel.setText(Lang.t("上次连接：", "Last: ") + (name == null || name.isEmpty() ? host : name) + "  ·  " + host + ":" + Prefs.lastPort(this));
        }
    }

    private TextView pcKeysButton;
    private LinearLayout pcKeysBody;
    private void refreshPcKeys(){
        if(pcKeysButton==null)return;
        boolean online=service!=null && service.isConnected();
        pcKeysButton.setVisibility(online ? View.VISIBLE : View.GONE);
        if(pcKeysBody==null)return;
        pcKeysBody.removeAllViews();
        if(!online) {pcKeysBody.addView(sheetRow(Lang.t("正在等待连接", "Waiting for PC"),Lang.t("恢复连接后自动刷新", "Updates after reconnecting"),()->{}));return;}
        try{
            JSONArray keys=new JSONArray(service.pcKeys());
            View protection = null;
            for(int i=0;i<keys.length();i++){
                JSONObject h=keys.getJSONObject(i);
                boolean active=h.optBoolean("enabled");
                String label=h.optString("label");
                String group=h.isNull("group")?Lang.t("独立", "Independent"):h.optString("group");
                String status=active?h.optString("combo"):h.optBoolean("groupEnabled",true)?Lang.t("已停用", "Off"):Lang.t("组已停用", "Group off");
                View row=sheetRow(h.optBoolean("protected") ? Lang.t("防循环卡死", "Loop guard") : label,group+" · "+status,()->{
                    if(service!=null && service.isConnected())service.runPcKey(h.optString("id"));
                });
                row.setEnabled(active);
                row.setAlpha(active?1f:.55f);
                if (h.optBoolean("protected") || (h.isNull("groupId") && "防循环卡死".equals(label))) protection = row;
                else pcKeysBody.addView(row);
            }
            if (protection != null) {
                TextView title = new TextView(this);
                title.setText(Lang.t("独立保护", "Protection"));
                title.setTextColor(C_MUTED);
                title.setPadding(dp(6),dp(20),0,0);
                pcKeysBody.addView(title);
                pcKeysBody.addView(protection);
            }
        }catch(Exception ignored){}
    }

    private void rebuildShortcuts() {
        if (shortcutGrid == null) return;
        shortcutGrid.removeAllViews();
        shortcutEmpty.setVisibility(shortcuts.isEmpty() ? View.VISIBLE : View.GONE);
        for (Shortcut shortcut : shortcuts) {
            LinearLayout tile = new LinearLayout(this);
            tile.setOrientation(LinearLayout.VERTICAL);
            tile.setPadding(dp(12), dp(10), dp(12), dp(10));
            tile.setBackground(surface(0xFFF1F9F6,20));
            pressFeedback(tile);
            GridLayout.LayoutParams params = new GridLayout.LayoutParams();
            params.width = 0;
            params.height = ViewGroup.LayoutParams.WRAP_CONTENT;
            params.rowSpec = GridLayout.spec(GridLayout.UNDEFINED, GridLayout.FILL);
            tile.setMinimumHeight(dp(106));
            tile.setFocusable(true);
            tile.setForeground(new android.graphics.drawable.RippleDrawable(
                    android.content.res.ColorStateList.valueOf(0x2600796A), null,
                    rounded(Color.WHITE, dp(12), 0, 0)));
            params.columnSpec = GridLayout.spec(GridLayout.UNDEFINED, 1f);
            params.setMargins(dp(4), dp(4), dp(4), dp(4));
            tile.setLayoutParams(params);

            TextView icon = new TextView(this);
            icon.setText(iconFor(shortcut.type));
            icon.setTextSize(16);
            icon.setGravity(Gravity.CENTER);
            icon.setBackground(rounded(0xFFFFFFFF,dp(12),C_LINE,1));
            icon.setMinWidth(dp(35));icon.setMinHeight(dp(35));
            icon.setTextColor(C_ACCENT);
            tile.addView(icon);

            TextView label = new TextView(this);
            label.setText(shortcut.label);
            label.setTextColor(C_TEXT);
            label.setTextSize(15);
            label.setTypeface(Typeface.DEFAULT_BOLD);
            label.setMaxLines(3);
            label.setEllipsize(android.text.TextUtils.TruncateAt.END);
            label.setPadding(0, dp(3), 0, 0);
            tile.addView(label);

            TextView type = new TextView(this);
            type.setText(Shortcut.typeLabel(shortcut.type));
            type.setTextColor(C_MUTED);
            
            type.setTextSize(12);
            type.setPadding(0, dp(2), 0, 0);
            tile.addView(type);

            tile.setOnClickListener(v -> {
                TouchFeedback.pulse(v, android.view.HapticFeedbackConstants.KEYBOARD_TAP);
                executeShortcut(shortcut);
            });
            tile.setOnLongClickListener(v -> {
                showShortcutDialog(shortcut);
                return true;
            });
            tile.setTag((shortcut.label + " " + Shortcut.typeLabel(shortcut.type)).toLowerCase(java.util.Locale.ROOT));
            shortcutGrid.addView(tile);
        }
        filterShortcuts();
    }

    private void cascade(long delay) {
        if (shortcutGrid == null || !android.animation.ValueAnimator.areAnimatorsEnabled()) return;
        int n=0;
        for(int i=0;i<shortcutGrid.getChildCount() && n<16;i++){
            View v=shortcutGrid.getChildAt(i);
            if(v.getVisibility()!=View.VISIBLE)continue;
            v.clearAnimation();
            android.view.animation.TranslateAnimation rise =
                    new android.view.animation.TranslateAnimation(0,0,dp(15),0);
            rise.setInterpolator(new android.view.animation.OvershootInterpolator(1.45f));
            rise.setDuration(320);
            rise.setStartOffset(delay + n++ * 24L);
            rise.setFillBefore(true);
            v.startAnimation(rise);
        }
    }

    private void filterShortcuts() {
        if (shortcutGrid == null) return;
        String query = filter.getText().toString().trim().toLowerCase(java.util.Locale.ROOT);
        int shown = 0;
        for (int i = 0; i < shortcutGrid.getChildCount(); i++) {
            View tile = shortcutGrid.getChildAt(i);
            boolean match = tile.getTag().toString().contains(query);
            tile.setVisibility(match ? View.VISIBLE : View.GONE);
            if (match) {
                GridLayout.LayoutParams lp = (GridLayout.LayoutParams) tile.getLayoutParams();
                lp.columnSpec = GridLayout.spec(shown % shortcutGrid.getColumnCount(), 1f);
                lp.rowSpec = GridLayout.spec(shown / shortcutGrid.getColumnCount(), GridLayout.FILL);
                tile.setLayoutParams(lp);
                shown++;
            }
        }
        shortcutEmpty.setText(query.isEmpty() ? Lang.t("点右上角添加第一个快捷键", "Tap Add to create your first shortcut") : Lang.t("未找到匹配的快捷键", "No matching shortcuts"));
        shortcutEmpty.setVisibility(shown == 0 ? View.VISIBLE : View.GONE);
    }

    private String iconFor(String type) {
        switch (type) {
            case Shortcut.GET_CLIPBOARD: return "⇣";
            case Shortcut.SEND_CLIPBOARD: return "⇡";
            case Shortcut.PASTE_TO_PC: return "⌘";
            case Shortcut.OPEN_URL_PC:
            case Shortcut.OPEN_URL_PHONE: return "↗";
            case Shortcut.OPEN_APP_PC:
            case Shortcut.OPEN_APP_LABEL:
            case Shortcut.OPEN_APP_PHONE: return "▣";
            case Shortcut.PC_HOTKEY: return "⌨";
            case Shortcut.PC_SYSTEM:
            case Shortcut.PC_WINDOW: return "⚙";
            default: return "◆";
        }
    }

    private void executeShortcut(Shortcut shortcut) {
        if (!requireService()) return;
        switch (shortcut.type) {
            case Shortcut.GET_CLIPBOARD:
                service.requestClipboard();
                break;
            case Shortcut.SEND_CLIPBOARD: {
                String text = readClipboard();
                if (text.isEmpty()) {
                    toast(Lang.t("手机剪贴板没有文本", "Phone clipboard is empty."));
                    return;
                }
                service.sendClipboard(text, false);
                break;
            }
            case Shortcut.PASTE_TO_PC: {
                String text = readClipboard();
                if (text.isEmpty()) {
                    toast(Lang.t("手机剪贴板没有文本", "Phone clipboard is empty."));
                    return;
                }
                service.sendClipboard(text, true);
                break;
            }
            case Shortcut.OPEN_URL_PC:
                if (!service.isConnected()) {
                    toast(Lang.t("请先连接电脑", "Connect to your PC first"));
                    return;
                }
                service.sendAction("open_url", shortcut.arg);
                toast(Lang.t("已让电脑打开网址", "Sent URL to PC"));
                break;
            case Shortcut.OPEN_APP_PC:
                if (!service.isConnected()) {
                    toast(Lang.t("请先连接电脑", "Connect to your PC first"));
                    return;
                }
                service.sendAction("open_app", shortcut.arg);
                toast(Lang.t("已让电脑打开应用", "Sent app request"));
                break;
            case Shortcut.OPEN_APP_LABEL:
                if (!service.isConnected()) {
                    toast(Lang.t("请先连接电脑", "Connect to your PC first"));
                    return;
                }
                service.sendAction("open_app_label", shortcut.arg);
                toast(Lang.t("已让电脑打开应用", "Sent app request"));
                break;
            case Shortcut.PC_HOTKEY:
                if (!service.isConnected()) {
                    toast(Lang.t("请先连接电脑", "Connect to your PC first"));
                    return;
                }
                service.sendAction("hotkey", shortcut.arg);
                toast(Lang.t("已发送按键", "Keys sent"));
                break;
            case Shortcut.PC_SYSTEM:
                if (!service.isConnected()) {
                    toast(Lang.t("请先连接电脑", "Connect to your PC first"));
                    return;
                }
                if (!SYSTEM_PRESETS.contains(shortcut.arg)) {
                    toast(Lang.t("手机仅能发送预设系统命令，请长按修改", "Hold to select a system preset"));
                    return;
                }
                service.sendAction("system", shortcut.arg);
                toast(Lang.t("已发送系统命令", "System command sent"));
                break;
            case Shortcut.PC_WINDOW:
                if (!service.isConnected()) {
                    toast(Lang.t("请先连接电脑", "Connect to your PC first"));
                    return;
                }
                service.sendAction("window", shortcut.arg);
                toast(Lang.t("已发送窗口命令", "Window command sent"));
                break;
            case Shortcut.ENABLE_HOTKEY:
            case Shortcut.DISABLE_HOTKEY:
            case Shortcut.TOGGLE_HOTKEY:
                if (!service.isConnected()) {
                    toast(Lang.t("请先连接电脑", "Connect to your PC first"));
                    return;
                }
                String target = shortcut.arg == null ? "" : shortcut.arg.trim();
                if (target.isEmpty() || "all".equalsIgnoreCase(target) || "全部".equals(target)) target = "__all__";
                if (Shortcut.ENABLE_HOTKEY.equals(shortcut.type)) service.sendAction("enable_hotkey", target);
                else if (Shortcut.DISABLE_HOTKEY.equals(shortcut.type)) service.sendAction("disable_hotkey", target);
                else service.sendAction("toggle_hotkey", target);
                toast(Lang.t("已发送快捷键开关", "Shortcut switch sent"));
                break;
            case Shortcut.PC_NOTIFY:
                if (!service.isConnected()) {
                    toast(Lang.t("请先连接电脑", "Connect to your PC first"));
                    return;
                }
                service.sendAction("notify", shortcut.arg);
                toast(Lang.t("已发送电脑通知", "Notification sent"));
                break;
            case Shortcut.OPEN_URL_PHONE:
                try {
                    Intent url = new Intent(Intent.ACTION_VIEW, Uri.parse(shortcut.arg));
                    startActivity(url);
                } catch (Exception e) {
                    toast(Lang.t("无法打开网址", "Cannot open URL"));
                }
                break;
            case Shortcut.OPEN_APP_PHONE:
                try {
                    Intent app = getPackageManager().getLaunchIntentForPackage(shortcut.arg);
                    if (app == null) {
                        toast(Lang.t("未安装该应用，或包名不正确", "Check the app or package name"));
                        return;
                    }
                    startActivity(app);
                } catch (Exception e) {
                    toast(Lang.t("无法打开应用", "Cannot open app"));
                }
                break;
            case Shortcut.PASTE_TEXT_PC:
                if (!service.isConnected()) {
                    toast(Lang.t("请先连接电脑", "Connect to your PC first"));
                    return;
                }
                service.sendClipboard(shortcut.arg, true);
                break;
        }
    }

    private void showConnectDialog() {
        LinearLayout body = new LinearLayout(this);
        body.setOrientation(LinearLayout.VERTICAL);

        body.addView(sheetLabel(Lang.t("发现的电脑", "Nearby PCs")));
        final LinearLayout discoveredBox = new LinearLayout(this);
        discoveredBox.setOrientation(LinearLayout.VERTICAL);
        body.addView(discoveredBox);

        final TextView discoverInfo = new TextView(this);
        discoverInfo.setText(Lang.t("正在搜索同一 Wi-Fi 下的电脑…", "Finding PCs on this Wi-Fi…"));
        discoverInfo.setTextColor(C_MUTED);
        discoverInfo.setTextSize(12);
        discoverInfo.setPadding(0, dp(4), 0, dp(6));
        body.addView(discoverInfo);

        TextView rescan = new TextView(this);
        rescan.setText(Lang.t("重新搜索", "Rescan"));
        rescan.setTextColor(C_ACCENT);
        rescan.setTextSize(13);
        rescan.setTypeface(Typeface.DEFAULT_BOLD);
        rescan.setPadding(dp(12), dp(8), dp(12), dp(8));
        rescan.setBackground(rounded(C_ACCENT_SOFT, dp(10), 0xFFC6E9DB, 1));
        LinearLayout.LayoutParams rescanParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        rescanParams.topMargin = dp(2);
        body.addView(rescan, rescanParams);

        body.addView(sheetLabel(Lang.t("手动输入", "Manual entry")));
        final EditText hostInput = new EditText(this);
        hostInput.setHint(Lang.t("电脑 IP，例如 192.168.1.20", "PC IP, e.g. 192.168.1.20"));
        hostInput.setInputType(InputType.TYPE_CLASS_TEXT);
        hostInput.setText(Prefs.lastHost(this));
        styleField(hostInput);
        body.addView(hostInput);

        final EditText portInput = new EditText(this);
        portInput.setHint(Lang.t("端口", "Port"));
        portInput.setInputType(InputType.TYPE_CLASS_NUMBER);
        portInput.setText(String.valueOf(Prefs.lastPort(this)));
        styleField(portInput);
        body.addView(portInput);

        TextView help = new TextView(this);
        help.setText(Lang.t("电脑端打开 TapIsle，允许防火墙访问，并确保手机与电脑在同一 Wi-Fi。首次连接会单独弹出一次配对码。", "Start TapIsle on the PC, allow it through the firewall and join the same Wi-Fi. First use requires a pairing code."));
        help.setTextColor(C_MUTED);
        help.setTextSize(12);
        help.setPadding(0, dp(4), 0, dp(8));
        body.addView(help);

        final Dialog[] holder = new Dialog[1];
        Runnable search = () -> {
            if (discovery != null) discovery.stop();
            discoveredBox.removeAllViews();
            discoverInfo.setText(Lang.t("正在搜索同一 Wi-Fi 下的电脑…", "Finding PCs on this Wi-Fi…"));
            discovery = new DiscoveryClient(this);
            discovery.start(new DiscoveryClient.Callback() {
                @Override
                public void onFound(String name, String host, int port, boolean pairing) {
                    runOnUiThread(() -> {
                        TextView device = new TextView(MainActivity.this);
                        device.setText(name + "\n" + host + ":" + port + (pairing ? Lang.t("  · 需配对", " · Pairing required") : ""));
                        device.setTextColor(C_TEXT);
                        device.setTextSize(14);
                        device.setTypeface(Typeface.DEFAULT_BOLD);
                        device.setPadding(dp(14), dp(12), dp(14), dp(12));
                        device.setBackground(rounded(C_CARD, dp(12), C_LINE, 1));
                        LinearLayout.LayoutParams deviceParams = new LinearLayout.LayoutParams(
                                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
                        deviceParams.topMargin = dp(6);
                        device.setLayoutParams(deviceParams);
                        device.setOnClickListener(v -> {
                            hostInput.setText(host);
                            portInput.setText(String.valueOf(port));
                        });
                        discoveredBox.addView(device);
                        discoverInfo.setText(Lang.t("发现 ", "Found ") + discoveredBox.getChildCount() + Lang.t(" 台电脑，点一下填入地址", " PCs. Tap to fill in the address."));
                    });
                }

                @Override
                public void onFinished() {
                    runOnUiThread(() -> {
                        if (discoveredBox.getChildCount() == 0)
                            discoverInfo.setText(Lang.t("没有发现电脑。请检查 Wi-Fi，或手动输入电脑 IP。", "No PCs found. Check Wi-Fi or enter the IP address."));
                    });
                }
            });
        };
        rescan.setOnClickListener(v -> search.run());

        Runnable connectAction = () -> {
            String host = hostInput.getText().toString().trim();
            if (host.isEmpty()) {
                toast(Lang.t("请输入电脑 IP 地址", "Enter the PC IP address."));
                return;
            }
            int parsedPort;
            try {
                parsedPort = Integer.parseInt(portInput.getText().toString().trim());
            } catch (Exception e) {
                parsedPort = Protocol.PORT;
            }
            if (service == null) {
                toast(Lang.t("服务尚未就绪，请稍后重试", "Service not ready. Try again."));
                return;
            }
            final String targetHost = host;
            final int targetPort = parsedPort;
            Runnable doConnect = () -> {
                if (holder[0] != null) holder[0].dismiss();
                // Pairing is asked exactly once, by the pairing sheet, if needed.
                service.connect(targetHost, targetPort, "");
            };
            if (!hasWifiTransport()) {
                showMobileDataWarning(doConnect);
            } else {
                doConnect.run();
            }
        };

        holder[0] = buildSheet(Lang.t("连接电脑", "Connect"), Lang.t("自动发现或手动输入电脑地址", "Find a PC or enter its address"), body, 88, Lang.t("连接", "Connect"), connectAction, null);
        holder[0].setOnDismissListener(d -> {
            if (discovery != null) {
                discovery.stop();
                discovery = null;
            }
        });
        search.run();
    }

    private void showPairingDialog(final String host, final int port, String message) {
        // A retry can report pairing_required again while the previous sheet is
        // still open. Keep exactly one pairing UI on screen.
        if (pairingAwaitingResult) return;
        if (pairingSheet != null && pairingSheet.isShowing()) {
            // A reconnect can report pairing_required again while the user is
            // still typing. Keep the same sheet; otherwise a second box appears.
            return;
        }
        LinearLayout body = new LinearLayout(this);
        body.setOrientation(LinearLayout.VERTICAL);
        TextView info = new TextView(this);
        info.setText(message == null || message.isEmpty() ? Lang.t("请输入电脑 TapIsle 上显示的 6 位配对码。", "Enter the six-digit code shown on your PC.") : message);
        info.setTextColor(C_MUTED);
        info.setTextSize(13);
        info.setPadding(0, dp(4), 0, dp(12));
        body.addView(info);
        final EditText input = new EditText(this);
        input.setHint(Lang.t("6 位配对码", "6-digit code"));
        input.setInputType(InputType.TYPE_CLASS_NUMBER);
        styleField(input);
        body.addView(input);
        final Dialog[] holder = new Dialog[1];
        Runnable connect = () -> {
            String code = input.getText().toString().trim();
            if (code.isEmpty()) {
                toast(Lang.t("配对码不能为空", "Enter the pairing code."));
                return;
            }
            if (holder[0] != null) holder[0].dismiss();
            pairingAwaitingResult = true;
            if (service != null) service.connect(host, port, code);
        };
        holder[0] = buildSheet(Lang.t("需要配对", "Pairing required"), Lang.t("首次连接需要输入电脑上的配对码", "Use the code on your PC to pair."), body, 52, Lang.t("连接", "Connect"), connect, null);
        pairingSheet = holder[0];
        holder[0].setOnDismissListener(d -> {
            if (pairingSheet == d) pairingSheet = null;
        });
        input.requestFocus();
    }

    private void registerNetworkWatcher() {
        try {
            ConnectivityManager cm = (ConnectivityManager) getSystemService(Context.CONNECTIVITY_SERVICE);
            networkCallback = new ConnectivityManager.NetworkCallback() {
                @Override public void onAvailable(Network network) {
                    runOnUiThread(MainActivity.this::refreshNetworkBanner);
                }
                @Override public void onLost(Network network) {
                    runOnUiThread(MainActivity.this::refreshNetworkBanner);
                }
                @Override public void onCapabilitiesChanged(Network network, NetworkCapabilities caps) {
                    runOnUiThread(MainActivity.this::refreshNetworkBanner);
                }
            };
            cm.registerDefaultNetworkCallback(networkCallback);
        } catch (Exception ignored) {
            networkCallback = null;
        }
    }

    private void ensureTextInputVisible() {
        if (textTransferInput == null || !textTransferInput.hasFocus() || mainScroll == null) return;
        Rect frame = new Rect();
        mainScroll.getWindowVisibleDisplayFrame(frame);
        int[] location = new int[2];
        textTransferInput.getLocationOnScreen(location);
        int inputBottom = location[1] + textTransferInput.getHeight();
        nav.getLocationOnScreen(location);
        int limit = Math.min(frame.bottom,location[1]) - dp(12);
        if (inputBottom > limit) {
            mainScroll.smoothScrollBy(0, inputBottom - limit);
        }
    }

    private boolean isMobileDataOnly() {
        try {
            ConnectivityManager cm = (ConnectivityManager) getSystemService(Context.CONNECTIVITY_SERVICE);
            Network active = cm.getActiveNetwork();
            NetworkCapabilities activeCaps = active == null ? null : cm.getNetworkCapabilities(active);
            if (activeCaps != null) {
                if (activeCaps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)
                        || activeCaps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)) return false;
                if (activeCaps.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR)) return true;
            }
            // Some ROMs hide the transport from the active network.  Fall back to
            // the legacy active-network type and then to the full network list.
            android.net.NetworkInfo legacy = cm.getActiveNetworkInfo();
            if (legacy != null && legacy.isConnected()
                    && legacy.getType() == ConnectivityManager.TYPE_MOBILE) return true;
            boolean wifi = false;
            boolean cellular = false;
            for (Network network : cm.getAllNetworks()) {
                NetworkCapabilities caps = cm.getNetworkCapabilities(network);
                if (caps == null) continue;
                if (caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)
                        || caps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)) wifi = true;
                if (caps.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR)) cellular = true;
            }
            return cellular && !wifi;
        } catch (Exception e) {
            return false;
        }
    }

    private boolean hasWifiTransport() {
        try {
            ConnectivityManager cm = (ConnectivityManager) getSystemService(Context.CONNECTIVITY_SERVICE);
            for (Network network : cm.getAllNetworks()) {
                NetworkCapabilities caps = cm.getNetworkCapabilities(network);
                if (caps != null && (caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)
                        || caps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET))) return true;
            }
        } catch (Exception ignored) {
        }
        return false;
    }

    private void refreshNetworkBanner() {
        if (networkBanner == null) return;
        boolean wifi = hasWifiTransport();
        boolean mobile = isMobileDataOnly();
        if (wifi || (service != null && service.isConnected())) {
            networkBanner.setVisibility(View.GONE);
            if (networkWarningDialog != null && networkWarningDialog.isShowing()) {
                networkWarningDialog.dismiss();
            }
        } else if (mobile) {
            networkBanner.setText(Lang.t("电脑可连接本机热点，也可与手机连接同一 Wi-Fi", "Use this hotspot or the same Wi-Fi."));
            networkBanner.setVisibility(View.VISIBLE);
        } else {
            networkBanner.setText(Lang.t("请让电脑连接本机热点或同一 Wi-Fi", "Connect your PC to this hotspot or Wi-Fi."));
            networkBanner.setVisibility(View.VISIBLE);
        }
    }

    private void showMobileDataWarning(final Runnable connectAction) {
        LinearLayout body = new LinearLayout(this);
        body.setOrientation(LinearLayout.VERTICAL);
        TextView text = new TextView(this);
        text.setText(Lang.t("手机当前没有连接 Wi-Fi", "Wi-Fi is off") + (isMobileDataOnly() ? Lang.t("，正在使用移动流量", ". Using mobile data.") : "") + "。\n\n"
                + Lang.t("如果电脑已连接本机热点，可以直接继续。也可以让两台设备连接同一 Wi-Fi。", "Continue if your PC uses this hotspot, or join the same Wi-Fi."));
        text.setTextColor(C_MUTED);
        text.setTextSize(13);
        text.setPadding(0, dp(6), 0, dp(10));
        body.addView(text);
        final Dialog[] holder = new Dialog[1];
        holder[0] = buildSheet(Lang.t("网络提醒", "Network"), null, body, 0, Lang.t("继续连接", "Continue"), () -> {
            if (holder[0] != null) holder[0].dismiss();
            connectAction.run();
        }, null);
        networkWarningDialog = holder[0];
        holder[0].setOnDismissListener(d -> {
            if (networkWarningDialog == d) networkWarningDialog = null;
        });
    }

    private void showConfirmSheet(String title, String message, String primaryText, final Runnable action) {        LinearLayout body = new LinearLayout(this);
        TextView text = new TextView(this);
        text.setText(message);
        text.setTextColor(C_MUTED);
        text.setTextSize(13);
        text.setPadding(0, dp(6), 0, dp(10));
        body.addView(text);
        final Dialog[] holder = new Dialog[1];
        holder[0] = buildSheet(title, null, body, 0, primaryText, () -> {
            if (holder[0] != null) holder[0].dismiss();
            action.run();
        }, null);
    }

    private void showInfoSheet(String title, String text) {
        LinearLayout body = new LinearLayout(this);
        TextView content = new TextView(this);
        content.setText(text);
        content.setTextColor(C_TEXT);
        content.setTextSize(13);
        content.setLineSpacing(dp(3), 1f);
        content.setPadding(0, dp(4), 0, dp(8));
        body.addView(content);
        final Dialog[] holder = new Dialog[1];
        holder[0] = buildSheet(title, null, body, 78, Lang.t("知道了", "Got it"), () -> {
            if (holder[0] != null) holder[0].dismiss();
        }, null);
    }

    private String nextShortcutLabel() {
        int n = 1;
        while (true) {
            String candidate = Lang.t("快捷键", "Shortcuts") + n;
            boolean used = false;
            for (Shortcut shortcut : shortcuts) {
                if (candidate.equals(shortcut.label)) {
                    used = true;
                    break;
                }
            }
            if (!used) return candidate;
            n++;
        }
    }

    private View keyPalette(EditText field) {
        LinearLayout box=new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        String[][] rows={{"←","↑","↓","→","Ctrl","Alt","Shift","Win"},
                {"Esc","Tab","Enter","Space","Backspace","Delete","Insert","Home","End","PageUp","PageDown",
                 "PrintScreen","Pause","BrowserBack","BrowserForward","Plus","Minus","Comma","Period","Slash",
                 "Semicolon","Quote","Backtick","LeftBracket","RightBracket"}};
        for(int i=0;i<rows.length;i++){
            android.widget.HorizontalScrollView scroll=new android.widget.HorizontalScrollView(this);
            scroll.setHorizontalScrollBarEnabled(false);
            LinearLayout strip=new LinearLayout(this);
            scroll.addView(strip);
            List<String> names=new ArrayList<>(java.util.Arrays.asList(rows[i]));
            if(i==1){
                for(int n=1;n<=24;n++) names.add(5+n,"F"+n);
                for(int n=0;n<10;n++) names.add("NumPad"+n);
            }
            for(String name:names){
                TextView chip=new TextView(this);
                chip.setText(name);
                chip.setContentDescription(KeyChord.normalize(name));
                chip.setTextSize(name.length()==1?18:13);
                chip.setGravity(Gravity.CENTER);
                chip.setTextColor(C_ACCENT);
                chip.setBackground(rounded(C_ACCENT_SOFT,dp(13),C_LINE,1));
                chip.setMinWidth(dp(39));chip.setPadding(dp(9),0,dp(9),0);
                chip.setOnClickListener(v->{
                    field.setText(KeyChord.pick(field.getText().toString(),KeyChord.normalize(name)));
                    field.setSelection(field.length());
                    field.setError(null);
                });
                LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(-2,dp(40));
                lp.setMargins(0,dp(7),dp(5),0);
                strip.addView(chip,lp);
            }
            box.addView(scroll,new LinearLayout.LayoutParams(-1,-2));
        }
        return box;
    }

    void editSideKey(boolean left,String current,String label,java.util.function.BiConsumer<String,String> save) {
        LinearLayout box=new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        EditText name=new EditText(this);
        name.setSingleLine();styleField(name);name.setText(label);
        name.setHint(Lang.t("短名称（选填）","Short label (optional)"));
        name.setFilters(new android.text.InputFilter[]{new android.text.InputFilter.LengthFilter(10)});
        box.addView(name);
        box.addView(sheetLabel(Lang.t("按键组合","Key combination")));
        EditText key=new EditText(this);
        key.setSingleLine();styleField(key);key.setText(current);
        key.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        box.addView(key);
        box.addView(keyPalette(key));
        String original=left?"alt+right":"alt+left";
        box.addView(sheetRow(Lang.t("恢复默认","Reset to default"),original,()->{
            key.setText(original);name.setText("");
        }));
        Dialog[] dialog=new Dialog[1];
        dialog[0]=buildSheet(left?Lang.t("左侧键","Left side button"):Lang.t("右侧键","Right side button"),
                Lang.t("左右滑动选键，也可以直接输入","Swipe for more keys or type a shortcut"),box,78,
                Lang.t("保存","Save"),()->{
                    String chord=KeyChord.normalize(key.getText().toString());
                    if(!KeyChord.valid(chord)){
                        key.setError(Lang.t("请补全按键组合，例如 Alt+←","Enter a combination such as Alt+←"));
                        return;
                    }
                    save.accept(chord,name.getText().toString().trim());
                    dialog[0].dismiss();
                },null);
    }

    private void showShortcutDialog(final Shortcut existing) {
        final Shortcut target = existing == null ? new Shortcut() : existing;
        if (existing == null) target.label = nextShortcutLabel();
        LinearLayout body = new LinearLayout(this);
        body.setOrientation(LinearLayout.VERTICAL);
        body.setPadding(0, 0, 0, dp(4));

        body.addView(sheetLabel(Lang.t("按钮名称", "Name")));
        final EditText label = new EditText(this);
        label.setHint(Lang.t("例如：复制、打开主页、锁屏", "e.g. Copy, Home or Lock"));
        label.setText(target.label);
        label.setInputType(InputType.TYPE_CLASS_TEXT);
        styleField(label);
        body.addView(label);

        final String[] typeKeys = Shortcut.TYPE_KEYS;
        final String[] typeLabels = Shortcut.typeLabels();
        final int[] typeIndex = {0};
        for (int i = 0; i < typeKeys.length; i++) {
            if (typeKeys[i].equals(target.type)) typeIndex[0] = i;
        }
        final ChoiceState[] typeChoice = new ChoiceState[1];
        typeChoice[0] = choiceBlock(body, Lang.t("动作类型", "Action"), typeLabels[typeIndex[0]], null);

        final EditText arg = new EditText(this);
        arg.setText(target.arg);
        arg.setInputType(InputType.TYPE_CLASS_TEXT);
        arg.setHint(Shortcut.hintFor(target.type));
        styleField(arg);

        final TextView argLabel = sheetLabel(Lang.t("参数 / 指令", "Value or command"));
        final LinearLayout argBlock = new LinearLayout(this);
        argBlock.setOrientation(LinearLayout.VERTICAL);
        argBlock.addView(arg);
        android.widget.FrameLayout palette=new android.widget.FrameLayout(this);
        argBlock.addView(palette);
        body.addView(argLabel);
        body.addView(argBlock);

        final List<String> appIds = new ArrayList<>();
        final List<String> appLabels = new ArrayList<>();
        try {
            JSONArray array = new JSONArray(Prefs.appsJson(this));
            for (int i = 0; i < array.length(); i++) {
                JSONObject obj = array.optJSONObject(i);
                if (obj == null) continue;
                appIds.add(obj.optString("id"));
                appLabels.add(obj.optString("label", Lang.t("应用", "App")));
            }
        } catch (Exception ignored) {
        }
        if (appLabels.isEmpty()) {
            appIds.add("");
            appLabels.add(Lang.t("（电脑端还没有添加应用标签）", "No PC apps added"));
        }
        final ChoiceState[] appChoice = new ChoiceState[1];
        appChoice[0] = choiceBlock(body, Lang.t("电脑应用标签", "Saved PC app"), appLabels.get(0), null);
        appChoice[0].labels = appLabels.toArray(new String[0]);
        appChoice[0].values = appIds.toArray(new String[0]);
        appChoice[0].index = Math.max(0, appIds.indexOf(target.arg));
        appChoice[0].value.setText(appLabels.get(appChoice[0].index));

        final String[] systemLabels = {
                Lang.t("锁定电脑", "Lock PC"), Lang.t("睡眠", "Sleep"), Lang.t("显示桌面", "Show desktop"), Lang.t("静音", "Mute"), Lang.t("音量 +", "Volume +"), Lang.t("音量 -", "Volume −"),
                Lang.t("关闭当前窗口", "Close window"), Lang.t("任务管理器", "Task Manager")
        };
        final String[] systemValues = SYSTEM_PRESETS.toArray(new String[0]);
        final String[] windowLabels = {
                Lang.t("左半屏", "Left half"), Lang.t("右半屏", "Right half"), Lang.t("最大化", "Maximize"), Lang.t("最小化", "Minimize"), Lang.t("居中", "Center"), Lang.t("移到下一个显示器", "Next display"), Lang.t("其他（输入窗口坐标和宽高）", "Other (enter window bounds)")
        };
        final String[] windowValues = {
                "left", "right", "maximize", "minimize", "center", "next_monitor", "__custom__"
        };
        final ChoiceState[] commandChoice = new ChoiceState[1];
        commandChoice[0] = choiceBlock(body, Lang.t("电脑命令", "PC command"), systemLabels[0], null);
        commandChoice[0].labels = systemLabels;
        commandChoice[0].values = systemValues;
        commandChoice[0].index = 0;

        final String[] hotkeyLabels = {
                Lang.t("复制 Ctrl+C", "Copy Ctrl+C"), Lang.t("粘贴 Ctrl+V", "Paste Ctrl+V"), Lang.t("剪切 Ctrl+X", "Cut Ctrl+X"), Lang.t("撤销 Ctrl+Z", "Undo Ctrl+Z"), Lang.t("全选 Ctrl+A", "Select all Ctrl+A"), Lang.t("保存 Ctrl+S", "Save Ctrl+S"),
                Lang.t("关闭当前窗口 Alt+F4", "Close Alt+F4"), Lang.t("切换窗口 Alt+Tab", "Switch Alt+Tab"), Lang.t("显示桌面 Win+D", "Desktop Win+D"), Lang.t("打开资源管理器 Win+E", "Explorer Win+E"),
                Lang.t("运行 Win+R", "Run Win+R"), Lang.t("锁屏 Win+L", "Lock Win+L"), Lang.t("任务管理器 Ctrl+Shift+Esc", "Task Manager Ctrl+Shift+Esc"),
                "←   Left", "↑   Up", "↓   Down", "→   Right",
                Lang.t("后退 Alt+←", "Back Alt+←"), Lang.t("前进 Alt+→", "Forward Alt+→"),
                Lang.t("其他（自定义按键）", "Other (custom)")
        };
        final String[] hotkeyValues = {
                "ctrl+c", "ctrl+v", "ctrl+x", "ctrl+z", "ctrl+a", "ctrl+s",
                "alt+f4", "alt+tab", "win+d", "win+e", "win+r", "win+l", "ctrl+shift+esc",
                "left", "up", "down", "right", "alt+left", "alt+right", "__custom__"
        };
        final ChoiceState[] hotkeyChoice = new ChoiceState[1];
        hotkeyChoice[0] = choiceBlock(body, Lang.t("电脑按键", "PC keys"), hotkeyLabels[0], null);
        hotkeyChoice[0].labels = hotkeyLabels;
        hotkeyChoice[0].values = hotkeyValues;
        hotkeyChoice[0].index = 0;

        final TextView hint = new TextView(this);
        hint.setText(Shortcut.hintFor(target.type));
        hint.setTextColor(C_MUTED);
        hint.setTextSize(12);
        hint.setPadding(0, dp(8), 0, dp(8));
        body.addView(hint);

        final Runnable refresh = () -> {
            String key = typeKeys[typeIndex[0]];
            typeChoice[0].value.setText(typeLabels[typeIndex[0]]);
            boolean noArg = Shortcut.noArg(key);
            boolean appLabel = Shortcut.OPEN_APP_LABEL.equals(key);
            boolean system = Shortcut.PC_SYSTEM.equals(key);
            boolean window = Shortcut.PC_WINDOW.equals(key);
            boolean command = system || window;
            boolean hotkey = Shortcut.PC_HOTKEY.equals(key);
            if (command) {
                commandChoice[0].labels = system ? systemLabels : windowLabels;
                commandChoice[0].values = system ? systemValues : windowValues;
                commandChoice[0].value.setText(commandChoice[0].index < 0 ? Lang.t("原命令不可用，请重新选择","Unavailable. Choose a new command.") : commandChoice[0].labels[
                        Math.max(0, Math.min(commandChoice[0].index, commandChoice[0].labels.length - 1))]);
            }
            if (hotkey) {
                hotkeyChoice[0].value.setText(hotkeyLabels[
                        Math.max(0, Math.min(hotkeyChoice[0].index, hotkeyLabels.length - 1))]);
            }
            if (appLabel) {
                appChoice[0].value.setText(appLabels.get(
                        Math.max(0, Math.min(appChoice[0].index, appLabels.size() - 1))));
            }
            boolean customCommand = window && "__custom__".equals(
                    commandChoice[0].values[Math.max(0, Math.min(commandChoice[0].index,
                            commandChoice[0].values.length - 1))]);
            boolean customHotkey = hotkey && "__custom__".equals(
                    hotkeyValues[Math.max(0, Math.min(hotkeyChoice[0].index, hotkeyValues.length - 1))]);
            argLabel.setVisibility(!noArg && !appLabel && (!command || customCommand)
                    && (!hotkey || customHotkey) ? View.VISIBLE : View.GONE);
            argBlock.setVisibility(argLabel.getVisibility());
            if (customHotkey && palette.getChildCount()==0) palette.addView(keyPalette(arg));
            palette.setVisibility(customHotkey?View.VISIBLE:View.GONE);
            argLabel.setText(customCommand ? Lang.t("左边距、上边距、宽、高（像素）","X, Y, width, height (pixels)") : Lang.t("参数 / 指令","Value or command"));
            arg.setHint(customCommand ? "40,40,800,600" : Shortcut.hintFor(key));
            appChoice[0].label.setVisibility(appLabel ? View.VISIBLE : View.GONE);
            appChoice[0].block.setVisibility(appLabel ? View.VISIBLE : View.GONE);
            commandChoice[0].label.setVisibility(command ? View.VISIBLE : View.GONE);
            commandChoice[0].block.setVisibility(command ? View.VISIBLE : View.GONE);
            hotkeyChoice[0].label.setVisibility(hotkey ? View.VISIBLE : View.GONE);
            hotkeyChoice[0].block.setVisibility(hotkey ? View.VISIBLE : View.GONE);
            hint.setText(customCommand ? Lang.t("例如 40,40,800,600。宽和高需大于 100，副屏坐标可为负数。",
                    "Example 40,40,800,600. Width and height must exceed 100. Coordinates may be negative.") : Shortcut.hintFor(key));
            hint.setVisibility(noArg && !appLabel ? View.GONE : View.VISIBLE);
        };

        typeChoice[0].row.setOnClickListener(v -> showChoiceSheet(Lang.t("动作类型", "Action"), typeLabels, typeIndex[0], idx -> {
            if (idx == typeIndex[0]) return;
            typeIndex[0] = idx;
            String key = typeKeys[idx];
            arg.setText("");
            // Keep the saved shortcut untouched until the user confirms.
            commandChoice[0].index = 0;
            hotkeyChoice[0].index = 0;
            if (Shortcut.PC_SYSTEM.equals(key) || Shortcut.PC_WINDOW.equals(key)) {
                commandChoice[0].index = 0;
            }
            refresh.run();
        }));
        appChoice[0].row.setOnClickListener(v -> showChoiceSheet(Lang.t("电脑应用标签", "Saved PC app"), appChoice[0].labels,
                appChoice[0].index, idx -> {
                    appChoice[0].index = idx;
                    refresh.run();
                }));
        commandChoice[0].row.setOnClickListener(v -> showChoiceSheet(Lang.t("电脑命令", "PC command"), commandChoice[0].labels,
                commandChoice[0].index, idx -> {
                    if ("__custom__".equals(commandChoice[0].values[idx]) &&
                            KeyChord.windowBounds(arg.getText().toString())==null) arg.setText("");
                    commandChoice[0].index = idx;
                    refresh.run();
                }));
        hotkeyChoice[0].row.setOnClickListener(v -> showChoiceSheet(Lang.t("电脑按键", "PC keys"), hotkeyLabels,
                hotkeyChoice[0].index, idx -> {
                    hotkeyChoice[0].index = idx;
                    refresh.run();
                }));

        // 初始化已有值的下拉状态。
        String initialKey = typeKeys[typeIndex[0]];
        if (Shortcut.PC_SYSTEM.equals(initialKey) || Shortcut.PC_WINDOW.equals(initialKey)) {
            boolean system = Shortcut.PC_SYSTEM.equals(initialKey);
            commandChoice[0].labels = system ? systemLabels : windowLabels;
            commandChoice[0].values = system ? systemValues : windowValues;
            int index = system ? -1 : commandChoice[0].values.length - 1;
            for (int i = 0; i < commandChoice[0].values.length; i++) {
                if (commandChoice[0].values[i].equals(target.arg)) { index = i; break; }
            }
            commandChoice[0].index = index;
        }
        if (Shortcut.PC_HOTKEY.equals(initialKey)) {
            int index = hotkeyValues.length - 1;
            for (int i = 0; i < hotkeyValues.length; i++) {
                if (hotkeyValues[i].equals(target.arg)) { index = i; break; }
            }
            hotkeyChoice[0].index = index;
        }
        refresh.run();

        final Dialog[] dialogHolder = new Dialog[1];
        Runnable saveAction = () -> {
            String name = label.getText().toString().trim();
            if (name.isEmpty()) {
                toast(Lang.t("请输入按钮名称", "Enter a name."));
                return;
            }
            String key = typeKeys[typeIndex[0]];
            String argument;
            if (Shortcut.OPEN_APP_LABEL.equals(key)) {
                if (appChoice[0].index < 0 || appIds.get(appChoice[0].index).isEmpty()) {
                    toast(Lang.t("请先在电脑端添加应用标签，并保持连接刷新", "Add apps on the PC and stay connected."));
                    return;
                }
                argument = appIds.get(appChoice[0].index);
            } else if (Shortcut.PC_HOTKEY.equals(key)) {
                argument = hotkeyValues[hotkeyChoice[0].index];
                if ("__custom__".equals(argument)) {
                    argument = KeyChord.normalize(arg.getText().toString());
                    if (!KeyChord.valid(argument)) {
                        arg.setError(Lang.t("请补全按键组合，例如 Ctrl+↑", "Enter a combination such as Ctrl+↑"));
                        return;
                    }
                }
            } else if (Shortcut.PC_SYSTEM.equals(key) || Shortcut.PC_WINDOW.equals(key)) {
                if (commandChoice[0].index < 0) {
                    toast(Lang.t("请重新选择电脑命令","Choose a new PC command"));
                    return;
                }
                argument = commandChoice[0].values[commandChoice[0].index];
                if (Shortcut.PC_SYSTEM.equals(key) && !SYSTEM_PRESETS.contains(argument)) {
                    toast(Lang.t("请选择预设系统命令", "Select a system preset."));
                    return;
                }
                if ("__custom__".equals(argument)) {
                    argument = KeyChord.windowBounds(arg.getText().toString());
                    if (argument == null) {
                        arg.setError(Lang.t("请输入四个整数，宽高须大于 100，例如 40,40,800,600", "Enter x,y,width,height with both dimensions above 100."));
                        return;
                    }
                }
            } else if (Shortcut.noArg(key)) {
                argument = "";
            } else if (Shortcut.hotkeyTarget(key)) {
                argument = arg.getText().toString().trim();
                if (argument.isEmpty()) argument = "__all__";
                else if ("all".equalsIgnoreCase(argument) || "全部".equals(argument)) argument = "__all__";
            } else {
                argument = arg.getText().toString().trim();
                if (argument.isEmpty()) {
                    toast(Lang.t("请填写参数", "Enter a value."));
                    return;
                }
            }
            target.label = name;
            target.type = key;
            target.arg = argument;
            boolean exists = false;
            for (Shortcut shortcut : shortcuts) {
                if (shortcut.id.equals(target.id)) {
                    exists = true;
                    break;
                }
            }
            if (!exists) shortcuts.add(target);
            ShortcutStore.save(this, shortcuts);
            rebuildShortcuts();
            if (dialogHolder[0] != null) dialogHolder[0].dismiss();
        };

        Runnable deleteAction = existing == null ? null : () -> {
            shortcuts.remove(target);
            ShortcutStore.save(this, shortcuts);
            rebuildShortcuts();
            toast(Lang.t("已删除", "Deleted"));
        };

        dialogHolder[0] = buildSheet(
                existing == null ? Lang.t("添加快捷键", "Add shortcut") : Lang.t("编辑快捷键", "Edit shortcut"),
                Lang.t("手机 App 上显示的一键动作", "One-tap action on this device"),
                body, 67, Lang.t("保存", "Save"), saveAction, deleteAction);
    }

    private void testVibration(View source) {
        int mode = TouchFeedback.mode(this);
        if (mode == TouchFeedback.OFF) {
            toast(Lang.t("应用震动已关闭，请先选择震动模式", "Choose a vibration mode first"));
            return;
        }
        TouchFeedback.Result result = TouchFeedback.pulse(source, android.view.HapticFeedbackConstants.LONG_PRESS);
        if (result == TouchFeedback.Result.NO_MOTOR) {
            showInfoSheet(Lang.t("未检测到振动马达", "No vibration motor detected"),
                    Lang.t("系统没有提供可用的振动马达。摇杆进入翻页模式时仍会变色。",
                            "Android did not report a usable motor. The joystick still changes color in scroll mode."));
            return;
        }
        String title;
        switch (result) {
            case DISABLED: title = Lang.t("触感反馈已关闭", "Touch feedback is off"); break;
            case FAILED: title = Lang.t("系统未接受震动请求", "Vibration unavailable"); break;
            case SYSTEM_FEEDBACK: title = Lang.t("已请求系统触感反馈", "System feedback requested"); break;
            default: title = Lang.t("已发送测试震动", "Vibration requested");
        }
        String tip = mode == TouchFeedback.INDEPENDENT
                ? Lang.t("如果没有震感，请检查系统的媒体振动强度、省电和勿扰设置。部分设备会限制应用震动。",
                        "If you felt nothing, check media vibration, battery saver and Do Not Disturb. Some devices restrict vibration.")
                : Lang.t("如果没有震感，可在应用中选「独立震动」，或打开系统触感反馈。",
                        "If you felt nothing, try Independent vibration or enable system touch feedback.");
        showConfirmSheet(title, tip,
                Lang.t("打开声音设置", "Sound settings"), () -> {
                    try { startActivity(new Intent(android.provider.Settings.ACTION_SOUND_SETTINGS)); }
                    catch (Exception ignored) { toast(Lang.t("请手动打开系统设置", "Open system settings manually")); }
                });
    }

    private void showSettings() {
        LinearLayout body = new LinearLayout(this);
        body.setOrientation(LinearLayout.VERTICAL);

        boolean connected = service != null && LinkService.STATE_CONNECTED.equals(service.state());
        LinearLayout statusBox = new LinearLayout(this);
        statusBox.setOrientation(LinearLayout.VERTICAL);
        statusBox.setPadding(dp(16), dp(13), dp(16), dp(13));
        statusBox.setBackground(rounded(C_ACCENT_SOFT, dp(14), 0xFFC6E9DB, 1));
        TextView stateTitle = new TextView(this);
        stateTitle.setText(connected ? Lang.t("已连接电脑", "Connected") : Lang.t("当前未连接", "Offline"));
        stateTitle.setTextColor(connected ? C_GREEN : C_MUTED);
        stateTitle.setTextSize(15);
        stateTitle.setTypeface(Typeface.DEFAULT_BOLD);
        statusBox.addView(stateTitle);
        TextView stateDetail = new TextView(this);
        stateDetail.setText(connected
                ? Lang.t("连接稳定后可随时断开；断开后不会自动重连。", "Disconnecting pauses auto-reconnect.")
                : Lang.t("点击连接电脑，或检查手机和电脑是否在同一 Wi-Fi。", "Tap Connect or check Wi-Fi."));
        stateDetail.setTextColor(C_MUTED);
        stateDetail.setTextSize(12);
        stateDetail.setPadding(0, dp(4), 0, 0);
        statusBox.addView(stateDetail);
        body.addView(statusBox);
        body.addView(sheetRow(Lang.t("增强玻璃质感","Enhanced glass"),
                glass?Lang.t("已开启 · 点击切回轻量模式","On · Tap for light mode"):
                Lang.t("点击开启高光和按压回弹，稍增绘制开销","Tap for highlights and spring feedback. Uses more resources."),
                ()->{getSharedPreferences("appearance",MODE_PRIVATE).edit().putBoolean("glass",!glass).apply();recreate();}));
        String vibrationTitle = Lang.t("震动模式", "Vibration mode");
        String[] modes = { Lang.t("跟随系统触感", "System touch feedback"),
                Lang.t("独立震动", "Independent vibration"), Lang.t("关闭", "Off") };
        ChoiceState vibration = choiceBlock(body, vibrationTitle, modes[TouchFeedback.mode(this)], null);
        vibration.row.setOnClickListener(v -> showChoiceSheet(vibrationTitle, modes, TouchFeedback.mode(this), index -> {
            TouchFeedback.setMode(this, index);
            vibration.value.setText(modes[index]);
            if (index != TouchFeedback.OFF) TouchFeedback.pulse(body, android.view.HapticFeedbackConstants.LONG_PRESS);
        }));
        body.addView(sheetRow(Lang.t("测试震动", "Test vibration"),
                Lang.t("模拟摇杆长按。独立震动受系统媒体振动设置影响。", "Test the joystick hold. Independent mode respects media vibration settings."),
                () -> testVibration(body)));
        String[] languages = {Lang.t("跟随系统", "System default"), "中文", "English"};
        int current = Lang.choice(this);
        body.addView(sheetRow(Lang.t("界面语言", "Language"), languages[current], () ->
                showChoiceSheet(Lang.t("界面语言", "Language"), languages, current, index -> {
                    if (index == current) return;
                    Lang.set(this,index);
                    if (service != null) service.refreshLanguage();
                    recreate();
                })));

        body.addView(sheetRow(Lang.t("断开连接", "Disconnect"), Lang.t("断开后，下次需要手动点击“连接电脑”", "Reconnect manually next time."), () -> {
            if (service != null) service.disconnect();
            toast(Lang.t("已断开，下次连接需手动点击", "Disconnected. Tap Connect to reconnect."));
        }));

        body.addView(sheetRow(Lang.t("删除配对", "Forget PC"), Lang.t("删除后，下次连接需要重新输入电脑配对码", "A code will be required next time."), () ->
                showConfirmSheet(Lang.t("删除配对", "Forget PC"), Lang.t("删除后，下次连接需要重新输入电脑上的配对码。", "You’ll need the pairing code next time."), Lang.t("删除", "Delete"), () -> {
                    Prefs.setToken(this, "");
                    if (service != null) service.disconnect();
                    toast(Lang.t("配对信息已删除", "Pairing removed"));
                })));

        body.addView(sheetRow(Lang.t("后台保活设置", "Background activity"), Lang.t("允许电池优化白名单，减少锁屏后被系统清理", "Allow background activity to keep the connection alive."), () -> {
            try {
                Intent intent = new Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS,
                        Uri.parse("package:" + getPackageName()));
                startActivity(intent);
            } catch (Exception e) {
                toast(Lang.t("请到系统设置中允许 TapIsle 后台运行", "Allow TapIsle to run in the background in system settings."));
            }
        }));

        body.addView(sheetRow(Lang.t("使用说明", "Help"), Lang.t("连接步骤、文件传输和常见问题", "Connection, files and troubleshooting"), this::showHelp));
        body.addView(sheetRow(Lang.t("关于 TapIsle", "About TapIsle"), Lang.t("版本 ", "Version ") + Protocol.VERSION + Lang.t(" · 反馈与赞助", " · Feedback and support"), this::showAboutSheet));

        buildSheet(Lang.t("连接设置管理", "Settings"), Lang.t("配对、连接和后台保活", "Pairing, language and background activity"), body, 80, null, null, null);
    }

    private void copyFeedbackEmail() {
        ClipboardManager manager = (ClipboardManager) getSystemService(CLIPBOARD_SERVICE);
        if (manager != null) {
            manager.setPrimaryClip(ClipData.newPlainText("email", "Sandy.feedback@outlook.com"));
        }
        toast(Lang.t("反馈邮箱已复制", "Email copied"));
    }

    private boolean launchUpdateChecked;
    private boolean checkingUpdate, manualUpdate;

    private void checkForUpdates(boolean silent) {
        if (!silent) {
            manualUpdate = true;
            toast(Lang.t("正在检测更新…", "Checking for updates…"));
        }
        if (checkingUpdate) return;
        checkingUpdate = true;
        new Thread(() -> {
            try {
                ReleaseCheck.Result result = ReleaseCheck.latest(url -> (HttpURLConnection) new URL(url).openConnection());
                runOnUiThread(() -> finishUpdate(result, null));
            } catch (Exception failure) {
                runOnUiThread(() -> finishUpdate(null, failure));
            }
        }, "TapIsle-update").start();
    }

    private static String updateError(Throwable error) {
        String message = error.getMessage();
        if (error instanceof java.net.SocketTimeoutException) return Lang.t("连接超时", "Timed out");
        if (error instanceof java.net.UnknownHostException) return Lang.t("域名解析失败", "DNS lookup failed");
        if (error instanceof javax.net.ssl.SSLException) return Lang.t("安全连接失败", "TLS failure");
        if (message != null && message.matches("HTTP [0-9]{3}")) return message;
        if (error instanceof java.net.SocketException) return Lang.t("网络连接失败", "Connection failed");
        return Lang.t("无法验证版本信息", "Could not verify version");
    }

    private void finishUpdate(ReleaseCheck.Result result, Exception failure) {
        boolean manual = manualUpdate;
        checkingUpdate = manualUpdate = false;
        if (isFinishing() || isDestroyed()) return;
        if (failure != null) {
            if (!manual) return;
            Throwable[] earlier = failure.getSuppressed();
            String detail = earlier.length > 0 ? "API · " + updateError(earlier[earlier.length - 1]) + "\n" : "";
            detail += "GitHub · " + updateError(failure) + "\n\n" +
                    Lang.t("请确认手机可以访问 GitHub，或在浏览器中查看最新版本。", "Check your connection or view releases in your browser.");
            showConfirmSheet(Lang.t("无法自动检测更新", "Update check unavailable"), detail,
                    Lang.t("打开发布页", "Open releases"), () -> {
                        try { startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(ReleaseCheck.REPO))); }
                        catch (Exception ignored) { toast(Lang.t("无法打开浏览器", "Cannot open browser")); }
                    });
            return;
        }
        if (ReleaseCheck.compareVersions(result.version, Protocol.VERSION) > 0) {
            if (result.apk != null || result.pageOnly) {
                String notes = result.pageOnly ? Lang.t("请打开官方发布页查看说明和下载。", "Open the release page for notes and downloads.") : result.notes;
                showUpdateSheet(result.version, notes, ReleaseCheck.REPO + "tag/" + result.tag,
                        result.apk, "TapIsle-v" + result.version + ".apk");
            } else if (manual) {
                toast(Lang.t("该版本未提供 Android 更新包", "No Android update in this release"));
            }
        } else if (manual) {
            toast(Lang.t("当前已是最新正式版 ", "Up to date with stable releases: ") + Protocol.VERSION);
        }
    }

    private void showUpdateSheet(String version, String notes, String htmlUrl,
                                 String apkUrl, String apkName) {
        LinearLayout body = new LinearLayout(this);
        body.setOrientation(LinearLayout.VERTICAL);

        TextView text = new TextView(this);
        String display = notes == null ? "" : notes.trim();
        if (display.length() > 1200) display = display.substring(0, Character.isHighSurrogate(display.charAt(1199)) ? 1199 : 1200) + "…";
        if (display.length() == 0) display = Lang.t("（该版本没有填写更新说明）", "No release notes");
        text.setText(display);
        text.setTextColor(C_TEXT);
        text.setTextSize(13);
        text.setPadding(0, dp(6), 0, dp(10));
        body.addView(text);

        final Dialog[] holder = new Dialog[1];
        if (apkUrl != null && apkUrl.length() > 0) {
            body.addView(sheetRow(Lang.t("直接下载更新", "Download update"),
                    Lang.t("下载完成后再点击通知安装（无需打开 GitHub）", "Tap the notification to install when ready."),
                    () -> {
                        startApkDownload(apkUrl, apkName == null ? "TapIsle.apk" : apkName);
                        if (holder[0] != null) holder[0].dismiss();
                    }));
        }
        if (htmlUrl != null && htmlUrl.length() > 0) {
            body.addView(sheetRow(Lang.t("打开发布页", "Release page"), Lang.t("在浏览器中查看版本说明", "View release notes in your browser."),
                    () -> {
                        try {
                            startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(htmlUrl)));
                        } catch (Exception ignored) { }
                        if (holder[0] != null) holder[0].dismiss();
                    }));
        }

        holder[0] = buildSheet(Lang.t("发现新版本 ", "Update available: ") + version,
                Lang.t("当前 ", "Current: ") + Protocol.VERSION + (apkUrl == null ? "" : Lang.t(" · 可单独下载 APK", " · APK available")),
                body, 78, Lang.t("稍后", "Later"),
                () -> { if (holder[0] != null) holder[0].dismiss(); }, null);
    }

    private void startApkDownload(String url, String name) {
        try {
            if (!(url.startsWith("https://"))) {
                toast(Lang.t("下载地址无效", "Invalid link"));
                return;
            }
            DownloadManager manager = (DownloadManager) getSystemService(DOWNLOAD_SERVICE);
            if (manager == null) { toast(Lang.t("下载服务不可用", "Downloads unavailable")); return; }
            DownloadManager.Request request = new DownloadManager.Request(Uri.parse(url));
            request.setTitle("TapIsle " + name);
            request.setDescription(Lang.t("正在下载更新", "Downloading update"));
            request.setMimeType("application/vnd.android.package-archive");
            request.setNotificationVisibility(
                    DownloadManager.Request.VISIBILITY_VISIBLE_NOTIFY_COMPLETED);
            request.setDestinationInExternalPublicDir(Environment.DIRECTORY_DOWNLOADS,
                    name.substring(0, name.length() - 4) + "-" + System.currentTimeMillis() + ".apk");
            manager.enqueue(request);
            toast(Lang.t("已开始下载，完成后点击通知安装", "Download started. Tap the notification to install."));
        } catch (Exception ex) {
            toast(Lang.t("开始下载失败：", "Download failed: ") + ex.getMessage());
        }
    }

    private void uiToast(String text) {
        runOnUiThread(() -> toast(text));
    }

    private void showAboutSheet() {
        LinearLayout body = new LinearLayout(this);
        body.setOrientation(LinearLayout.VERTICAL);
        TextView version = new TextView(this);
        version.setText("TapIsle " + Protocol.VERSION + Lang.t(" · 电脑快捷键中枢", " · PC shortcuts"));
        version.setTextColor(C_TEXT);
        version.setTextSize(13);
        version.setPadding(0, dp(4), 0, dp(4));
        body.addView(version);
        body.addView(sheetRow(Lang.t("问题反馈 / 意见反馈", "Feedback"), Lang.t("Sandy.feedback@outlook.com（点击复制）", "Sandy.feedback@outlook.com (tap to copy)"), this::copyFeedbackEmail));
        body.addView(sheetRow(Lang.t("支持作者", "Support the developer"), Lang.t("扫码自愿赞助，不影响任何功能", "Donations are optional. All features are free."), this::showSponsorSheet));
        body.addView(sheetRow(Lang.t("检测更新", "Check for updates"), Lang.t("当前版本 ", "Current version: ") + Protocol.VERSION + Lang.t("，检查最新版本", ". Check for updates."), () -> checkForUpdates(false)));
        CheckBox autoCheck = new CheckBox(this);
        autoCheck.setText(Lang.t("启动时自动检测更新", "Check on startup"));
        autoCheck.setTextColor(C_TEXT);
        autoCheck.setTextSize(14);
        autoCheck.setChecked(Prefs.autoCheckUpdates(this));
        autoCheck.setPadding(0, dp(6), 0, dp(6));
        autoCheck.setOnCheckedChangeListener((buttonView, isChecked) ->
                Prefs.setAutoCheckUpdates(this, isChecked));
        body.addView(autoCheck);
        final Dialog[] holder = new Dialog[1];
        holder[0] = buildSheet(Lang.t("关于 TapIsle", "About TapIsle"), Lang.t("反馈与赞助", "Feedback and support"), body, 78, Lang.t("关闭", "Close"),
                () -> { if (holder[0] != null) holder[0].dismiss(); }, null);
    }

    private void showSponsorSheet() {
        LinearLayout body = new LinearLayout(this);
        body.setOrientation(LinearLayout.VERTICAL);

        LinearLayout portraits = new LinearLayout(this);
        portraits.setGravity(Gravity.CENTER);
        for (int resource : new int[]{R.drawable.sponsor_intro, R.drawable.sponsor_pearl}) {
            ImageView portrait = new ImageView(this);
            android.graphics.BitmapFactory.Options options = new android.graphics.BitmapFactory.Options();
            options.inJustDecodeBounds = true;
            android.graphics.BitmapFactory.decodeResource(getResources(), resource, options);
            options.inJustDecodeBounds = false;
            options.inSampleSize = 1;
            while (options.outWidth / options.inSampleSize >= dp(220)) options.inSampleSize *= 2;
            portrait.setImageBitmap(android.graphics.BitmapFactory.decodeResource(getResources(), resource, options));
            portrait.setScaleType(ImageView.ScaleType.FIT_CENTER);
            portraits.addView(portrait, new LinearLayout.LayoutParams(dp(110), dp(110)));
            portrait.setTranslationY(dp(12));
            portrait.setAlpha(0f);
            portrait.animate().alpha(1f).translationY(0).setStartDelay(resource == R.drawable.sponsor_intro ? 80 : 145)
                .setInterpolator(new android.view.animation.DecelerateInterpolator()).setDuration(300).start();
        }
        body.addView(portraits);

        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER);
        row.addView(sponsorColumn(R.drawable.sponsor_wechat, Lang.t("微信", "WeChat")));
        row.addView(sponsorColumn(R.drawable.sponsor_alipay, Lang.t("支付宝", "Alipay")));
        body.addView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        TextView note = new TextView(this);
        note.setText(Lang.t("扫码赞助，完全自愿。费用用于后续优化与开发新应用，不赞助也不影响任何功能的使用。", "Scan to support development. All features remain free."));
        note.setTextColor(C_MUTED);
        note.setTextSize(12);
        note.setLineSpacing(dp(3), 1f);
        note.setPadding(0, dp(8), 0, dp(4));
        body.addView(note);

        final Dialog[] holder = new Dialog[1];
        holder[0] = buildSheet(Lang.t("支持作者", "Support the developer"), Lang.t("自愿赞助，感谢支持", "Thank you for your support"), body, 78, Lang.t("关闭", "Close"),
                () -> { if (holder[0] != null) holder[0].dismiss(); }, null);
    }

    private View sponsorColumn(int imageRes, String label) {
        LinearLayout column = new LinearLayout(this);
        column.setOrientation(LinearLayout.VERTICAL);
        column.setGravity(Gravity.CENTER_HORIZONTAL);
        LinearLayout.LayoutParams columnParams = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        columnParams.setMargins(dp(8), dp(6), dp(8), 0);
        column.setLayoutParams(columnParams);

        ImageView image = new ImageView(this);
        image.setImageResource(imageRes);
        image.setAdjustViewBounds(true);
        image.setScaleType(ImageView.ScaleType.FIT_CENTER);
        column.addView(image, new LinearLayout.LayoutParams(dp(150), dp(150)));

        TextView caption = new TextView(this);
        caption.setText(label);
        caption.setTextColor(C_MUTED);
        caption.setTextSize(12);
        caption.setGravity(Gravity.CENTER);
        caption.setPadding(0, dp(6), 0, 0);
        column.addView(caption);
        return column;
    }

    private void showHelp() {
        showInfoSheet(Lang.t("使用说明", "Help"),
                Lang.t("1. 先确认电脑端 TapIsle 已启动。\n\n", "1. Open TapIsle on your PC.\n\n")
                        + Lang.t("2. 手机和电脑连接同一个 Wi-Fi（不要使用访客网络或隔离网络）。\n\n", "2. Connect both devices to the same Wi-Fi. Avoid isolated networks.\n\n")
                        + Lang.t("3. 在“连接”页输入电脑上的 6 位配对码，或直接扫码。\n\n", "3. Scan the app code or enter the six-digit code from your PC.\n\n")
                        + Lang.t("4. 文本在“文本”页手动发送或读取，快捷键在首页直接点击。\n\n", "4. Use Text to exchange text and Keys to run shortcuts.\n\n")
                        + Lang.t("5. 电脑防火墙需要放行 TapIsle；可在电脑互联页点“防火墙放行”。", "5. Allow TapIsle through Windows Firewall from Devices on your PC."));
    }

    private boolean requireService() {
        if (service == null) {
            toast(Lang.t("服务正在启动，请稍候", "Service starting. Try again shortly."));
            return false;
        }
        return true;
    }

    private String readClipboard() {
        try {
            ClipboardManager manager = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
            if (manager == null || !manager.hasPrimaryClip() || manager.getPrimaryClip() == null) return "";
            ClipData clip = manager.getPrimaryClip();
            if (clip.getItemCount() == 0) return "";
            CharSequence text = clip.getItemAt(0).coerceToText(this);
            return text == null ? "" : text.toString();
        } catch (Exception e) {
            return "";
        }
    }

    private void requestRuntimePermissions() {
        List<String> permissions = new ArrayList<>();
        if (Build.VERSION.SDK_INT >= 33
                && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) {
            permissions.add(Manifest.permission.POST_NOTIFICATIONS);
        }
        if (Build.VERSION.SDK_INT >= 31) {
            if (checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT) != PackageManager.PERMISSION_GRANTED)
                permissions.add(Manifest.permission.BLUETOOTH_CONNECT);
            if (checkSelfPermission(Manifest.permission.BLUETOOTH_ADVERTISE) != PackageManager.PERMISSION_GRANTED)
                permissions.add(Manifest.permission.BLUETOOTH_ADVERTISE);
        }
        if (Build.VERSION.SDK_INT <= 28
                && checkSelfPermission(Manifest.permission.WRITE_EXTERNAL_STORAGE) != PackageManager.PERMISSION_GRANTED) {
            permissions.add(Manifest.permission.WRITE_EXTERNAL_STORAGE);
        }
        if (!permissions.isEmpty()) requestPermissions(permissions.toArray(new String[0]), 200);
    }

    @Override
    public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] grantResults) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == 200 && service != null) {
            service.restartBle();
        }
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode == REQUEST_SCAN && resultCode == RESULT_OK && data != null) {
            handleQrPayload(data.getStringExtra(QrScanActivity.EXTRA_RESULT));
            return;
        }
        if (requestCode == REQUEST_FILE && resultCode == RESULT_OK && data != null && data.getData() != null) {
            Uri uri = data.getData();
            try {
                getContentResolver().takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION);
            } catch (Exception ignored) {
            }
            if (service != null) {
                service.sendFile(uri);
                fileText.setText(Lang.t("准备发送…", "Preparing…"));
            } else {
                toast(Lang.t("服务未就绪", "Service not ready"));
            }
        }
    }

    private void openQrScanner() {
        try {
            startActivityForResult(new Intent(this, QrScanActivity.class), REQUEST_SCAN);
        } catch (Exception e) {
            toast(Lang.t("无法打开相机：", "Cannot open camera: ") + e.getMessage());
        }
    }

    private void handleQrPayload(String raw) {
        if (raw == null || raw.trim().isEmpty()) {
            toast(Lang.t("二维码内容为空", "Empty code"));
            return;
        }
        String value = raw.trim();
        if (value.startsWith("tapisle://pair?") || value.startsWith("keydeck://pair?")) {
            Uri uri = Uri.parse(value);
            String host = uri.getQueryParameter("host");
            String portText = uri.getQueryParameter("port");
            String code = uri.getQueryParameter("code");
            int port = 47821;
            try {
                if (portText != null) port = Integer.parseInt(portText);
            } catch (Exception ignored) {
            }
            if (host == null || !android.util.Patterns.IP_ADDRESS.matcher(host).matches()
                    || portText == null || !portText.matches("[0-9]{1,5}") || port < 1 || port > 65535
                    || code == null || !code.matches("[0-9]{6}")) {
                toast(Lang.t("配对信息不完整，请刷新电脑端二维码", "Refresh the QR code on the PC."));
                return;
            }
            if (service == null) {
                toast(Lang.t("服务正在启动，请稍候", "Service starting. Try again shortly."));
                return;
            }
            final String targetHost = host;
            final int targetPort = port;
            final String pairCode = code == null ? "" : code;
            Runnable connect = () -> {
                service.connect(targetHost, targetPort, pairCode);
                toast(Lang.t("扫码成功，正在连接 ", "Scanned. Connecting to ") + targetHost);
            };
            if (!hasWifiTransport()) {
                showMobileDataWarning(connect);
            } else {
                connect.run();
            }
            return;
        }
        if (value.startsWith("http://") || value.startsWith("https://")) {
            final Uri uri = Uri.parse(value);
            showConfirmSheet(Lang.t("这是网页版二维码", "Web QR code"),
                    Lang.t("这个二维码用于手机浏览器，不需要安装 App。\n\n要现在用浏览器打开吗？", "Open the web remote in your browser?\n\nNo app is required."),
                    Lang.t("打开浏览器", "Open browser"), () -> {
                        try {
                            startActivity(new Intent(Intent.ACTION_VIEW, uri));
                        } catch (Exception e) {
                            toast(Lang.t("无法打开浏览器", "Cannot open browser"));
                        }
                    });
            return;
        }
        toast(Lang.t("不是 TapIsle 的配对二维码", "Not a TapIsle pairing code"));
    }

    @Override
    public void onState(String state, String detail, boolean connected) {
        runOnUiThread(() -> {
            syncControls();
            if (LinkService.STATE_CONNECTED.equals(state) || LinkService.STATE_ERROR.equals(state)) {
                pairingAwaitingResult = false;
            }
            updateLastLabel();
            refreshNetworkBanner();
            refreshPcKeys();
            connectionCaption.setText(connected ? Lang.t("已连接 · 查看设备", "Online · Devices") : Lang.t("未连接 · 查看设备", "Offline · Devices"));
            connectionCaption.setTextColor(connected ? 0xFF067253 : C_MUTED);
            if (statusTitle == null) return;
            if (LinkService.STATE_CONNECTED.equals(state)) {
                autoStopNoticeShown = false;
                statusDot.setTextColor(C_GREEN);
                statusTitle.setText(Lang.t("已连接", "Connected") + (detail != null && detail.startsWith(Lang.t("已连接 ", "Connected to ")) ? " · " + detail.substring(Lang.t("已连接 ", "Connected to ").length()) : ""));
                statusDetail.setText(Lang.t("连接正常", "Connected"));
                connectButton.setText(Lang.t("断开连接", "Disconnect"));
                connectButton.setBackground(rounded(C_CARD, dp(12), C_LINE, 1));
                connectButton.setTextColor(C_TEXT);
            } else if (LinkService.STATE_CONNECTING.equals(state) || LinkService.STATE_RECONNECTING.equals(state)) {
                statusDot.setTextColor(C_ACCENT);
                statusTitle.setText(LinkService.STATE_CONNECTING.equals(state) ? Lang.t("正在连接…", "Connecting…") : Lang.t("正在重连…", "Reconnecting…"));
                statusDetail.setText(detail == null ? "" : detail);
                connectButton.setText(Lang.t("取消", "Cancel"));
                connectButton.setBackground(rounded(C_ACCENT_SOFT, dp(12), C_LINE, 1));
                connectButton.setTextColor(C_ACCENT);
            } else if (LinkService.STATE_ERROR.equals(state)) {
                statusDot.setTextColor(C_RED);
                statusTitle.setText(Lang.t("连接需要处理", "Connection needs attention"));
                statusDetail.setText(detail == null ? Lang.t("请重新连接", "Reconnect to continue") : detail);
                connectButton.setText(Lang.t("重新连接", "Reconnect"));
                connectButton.setBackground(rounded(C_ACCENT, dp(12), C_ACCENT, 0));
                connectButton.setTextColor(Color.WHITE);
                if (detail != null && detail.startsWith(Lang.t("连续", "Failed"))) {
                    if (!autoStopNoticeShown) {
                        autoStopNoticeShown = true;
                        showInfoSheet(Lang.t("暂时无法连接", "Cannot connect"), detail);
                    }
                }
            } else {
                statusDot.setTextColor(C_MUTED);
                statusTitle.setText(Lang.t("未连接", "Offline"));
                statusDetail.setText(detail == null || detail.isEmpty() ? Lang.t("点击下方按钮连接电脑", "Tap Connect to get started.") : detail);
                connectButton.setText(Lang.t("连接电脑", "Connect"));
                connectButton.setBackground(rounded(C_ACCENT, dp(12), C_ACCENT, 0));
                connectButton.setTextColor(Color.WHITE);
            }
        });
    }

    @Override
    public void onClipboard(String text, String source) {
        runOnUiThread(() -> {
            if (text == null) return;
            if (textTransferInput != null) textTransferInput.setText(text);
            statusDetail.setText(Lang.t("已收到", "Received ") + source + Lang.t("文本，可长按粘贴或直接发送", " text. Hold to paste or send directly."));
        });
    }

    @Override
    public void onToast(String text) {
        // The service already shows the toast. Keep this callback for future UI use.
    }

    @Override
    public void onRemoteText(String text) {
        runOnUiThread(() -> {
            if (textTransferInput != null && textTransferInput.length() > 0
                    && !textTransferInput.getText().toString().equals(text)) {
                showConfirmSheet(Lang.t("收到电脑文本", "Text from PC"), Lang.t("当前输入框已有内容，要替换成刚收到的文本吗？", "Replace your current text with the new text?"),
                        Lang.t("替换", "Replace"), () -> { textTransferInput.setText(text); selectSection(2); });
                return;
            }
            if (textTransferInput != null) textTransferInput.setText(text);
            if (statusDetail != null) statusDetail.setText(Lang.t("已收到电脑文本", "PC text received"));
        });
    }

    @Override
    public void onAppsChanged() {
        runOnUiThread(this::refreshPcKeys);
    }

    @Override
    public void onPairingRequired(String host, int port, String message) {
        runOnUiThread(() -> showPairingDialog(host, port, message));
    }

    @Override
    public void onFileProgress(String name, long transferred, long total, boolean done, boolean failed, boolean receive) {
        long now = android.os.SystemClock.elapsedRealtime();
        if (!failed && !done && transferred > 0 && now - lastProgressTime < 80) return;
        lastProgressTime = now;
        runOnUiThread(() -> {
            if (fileText == null) return;
            int percent = total <= 0 ? 0 : (int) Math.min(100, transferred * 100 / total);
            fileProgress.setProgress(percent);
            String prefix = receive ? Lang.t("接收 ", "Receiving ") : Lang.t("发送 ", "Sending ");
            if (failed) {
                fileText.setText(prefix + name + Lang.t(" · 失败", " · Failed"));
            } else if (done) {
                fileText.setText(prefix + name + Lang.t(" · 完成（", " · Done (") + Protocol.humanSize(total > 0 ? total : transferred) + "）");
            } else {
                fileText.setText(prefix + name + " · " + Protocol.humanSize(transferred) + " / " + Protocol.humanSize(total));
            }
        });
    }

    private TextView sheetLabel(String text) {
        TextView view = new TextView(this);
        view.setText(text);
        view.setTextColor(C_TEXT);
        view.setTextSize(12);
        view.setTypeface(Typeface.DEFAULT_BOLD);
        view.setPadding(0, dp(12), 0, dp(6));
        return view;
    }

    private void styleField(EditText view) {
        view.setTextColor(C_TEXT);
        view.setHintTextColor(C_MUTED);
        view.setTextSize(14);
        view.setPadding(dp(14), dp(11), dp(14), dp(11));
        view.setBackground(rounded(0xFFFFFFFF, dp(12), C_LINE, 1));
    }

    private static final class ChoiceState {
        TextView label;
        LinearLayout block;
        LinearLayout row;
        TextView value;
        String[] labels;
        String[] values;
        int index;
    }

    private interface ChoiceListener {
        void onPick(int index);
    }

    private void showChoiceSheet(String title, String[] labels, int selected, final ChoiceListener picked) {
        LinearLayout body = new LinearLayout(this);
        body.setOrientation(LinearLayout.VERTICAL);
        body.setPadding(0, dp(2), 0, dp(4));
        final Dialog[] holder = new Dialog[1];
        for (int i = 0; i < labels.length; i++) {
            final int index = i;
            TextView row = new TextView(this);
            row.setText((i == selected ? "✓   " : "     ") + labels[i]);
            row.setTextColor(i == selected ? C_ACCENT : C_TEXT);
            row.setTextSize(14);
            row.setPadding(dp(14), dp(13), dp(14), dp(13));
            row.setBackground(rounded(i == selected ? C_ACCENT_SOFT : C_CARD, dp(12),
                    i == selected ? C_ACCENT : C_LINE, i == selected ? 1 : 0));
            LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            params.topMargin = dp(6);
            row.setOnClickListener(v -> {
                if (holder[0] != null) holder[0].dismiss();
                picked.onPick(index);
            });
            body.addView(row, params);
        }
        holder[0] = buildSheet(title, null, body, 62, null, null, null);
    }

    private ChoiceState choiceBlock(LinearLayout body, String title, String initial,
                                    View.OnClickListener click) {
        ChoiceState state = new ChoiceState();
        state.label = sheetLabel(title);
        body.addView(state.label);
        state.block = new LinearLayout(this);
        state.block.setOrientation(LinearLayout.VERTICAL);
        LinearLayout row = new LinearLayout(this);
        state.row = row;
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setPadding(dp(14), dp(11), dp(12), dp(11));
        row.setBackground(rounded(C_CARD, dp(12), C_LINE, 1));
        state.value = new TextView(this);
        state.value.setText(initial);
        state.value.setTextColor(C_TEXT);
        state.value.setTextSize(14);
        row.addView(state.value, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        TextView arrow = new TextView(this);
        arrow.setText("›");
        arrow.setTextColor(C_MUTED);
        arrow.setTextSize(20);
        row.addView(arrow);
        row.setOnClickListener(click);
        state.block.addView(row, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        body.addView(state.block);
        return state;
    }

    private int currentImeHeight(View view) {
        if (Build.VERSION.SDK_INT >= 30) {
            WindowInsets insets = view.getRootWindowInsets();
            if (insets != null) {
                int ime = insets.getInsets(WindowInsets.Type.ime()).bottom;
                if (ime > 0) return ime;
            }
        }
        Rect visible = new Rect();
        view.getWindowVisibleDisplayFrame(visible);
        int screenHeight = view.getRootView().getHeight();
        return Math.max(0, screenHeight - visible.bottom);
    }

    // Let a downward gesture starting at the top of a list continue into
    // dismissal. A scrolled list, an editor and multi-touch keep their input.
    private static final class SheetLayout extends LinearLayout {
        ScrollView content;
        View.OnTouchListener drag;
        private float x, y;
        private boolean candidate;
        private final int slop;
        SheetLayout(android.content.Context context) {
            super(context);
            slop = android.view.ViewConfiguration.get(context).getScaledTouchSlop();
        }

        @Override public boolean onInterceptTouchEvent(MotionEvent event) {
            if (drag == null || content == null) return false;
            if (event.getActionMasked() == MotionEvent.ACTION_DOWN) {
                x = event.getX();
                y = event.getY();
                candidate = y >= content.getTop() && y < content.getBottom()
                        && !content.canScrollVertically(-1) && !(findFocus() instanceof EditText);
            } else if (event.getActionMasked() == MotionEvent.ACTION_POINTER_DOWN) {
                candidate = false;
            } else if (candidate && event.getActionMasked() == MotionEvent.ACTION_MOVE) {
                float dy = event.getY() - y;
                if (Math.abs(event.getX() - x) > Math.max(slop, Math.abs(dy)) || dy < -slop || content.canScrollVertically(-1))
                    candidate = false;
                if (candidate && dy > slop) {
                    candidate = false;
                    MotionEvent start = MotionEvent.obtain(event.getDownTime(), event.getDownTime(),
                            MotionEvent.ACTION_DOWN, event.getRawX(), event.getRawY() - dy, 0);
                    drag.onTouch(this, start);
                    start.recycle();
                    drag.onTouch(this, event);
                    setPressed(false);
                    return true;
                }
            }
            return false;
        }

        @Override public boolean onTouchEvent(MotionEvent event) {
            if (drag != null && event.getActionMasked() != MotionEvent.ACTION_DOWN
                    && drag.onTouch(this, event)) return true;
            return super.onTouchEvent(event);
        }
    }

    void pointerSheet(String name,String note,LinearLayout content,String apply,Runnable commit) {
        Dialog[] sheet=new Dialog[1];
        sheet[0]=buildSheet(name,note,content,commit==null?86:65,apply,commit==null?null:()->{
            commit.run();sheet[0].dismiss();
        },null);
    }

    private Dialog buildSheet(String titleText, String subtitleText, LinearLayout body,
                              int heightPercent, String primaryText, final Runnable onPrimary,
                              final Runnable onDelete) {
        final Dialog dialog = new Dialog(this);
        sheets.add(dialog);
        dialog.requestWindowFeature(Window.FEATURE_NO_TITLE);
        dialog.setCanceledOnTouchOutside(true);
        Window window = dialog.getWindow();
        if (window != null) {
            window.setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
            window.addFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND);
            window.setDimAmount(0.32f);
            window.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE);
        }

        final FrameLayout shell = new FrameLayout(this);
        shell.setBackgroundColor(Color.TRANSPARENT);
        final SheetLayout root = new SheetLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        GradientDrawable background = new GradientDrawable();
        background.setColor(C_CARD);
        if(glass)background.setColors(new int[]{0xffe5fbf3,0xffffffff,0xfffcfbf7});
        float r = dp(22);
        background.setCornerRadii(new float[]{r, r, r, r, 0, 0, 0, 0});
        background.setStroke(dp(1), C_LINE);
        root.setBackground(background);
        root.setPadding(dp(20), dp(8), dp(20), dp(24));
        root.setClickable(true);

        final int screenHeight = getResources().getDisplayMetrics().heightPixels;
        int requested = heightPercent <= 0 ? ViewGroup.LayoutParams.WRAP_CONTENT
                : Math.min((int) (screenHeight * 0.96f), (int) (screenHeight * heightPercent / 100f));
        final FrameLayout.LayoutParams rootParams = new FrameLayout.LayoutParams(
                boundedWidth(620), requested, Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL);
        shell.addView(root, rootParams);
        shell.setOnClickListener(v -> dialog.dismiss());

        final LinearLayout header = new LinearLayout(this);
        header.setOrientation(LinearLayout.VERTICAL);
        header.setPadding(0, dp(2), 0, dp(2));
        root.addView(header, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        View handle = new View(this);
        handle.setBackground(rounded(0xFFCBD5E1, dp(2), 0, 0));
        LinearLayout.LayoutParams handleParams = new LinearLayout.LayoutParams(dp(38), dp(4));
        handleParams.gravity = Gravity.CENTER_HORIZONTAL;
        handleParams.bottomMargin = dp(12);
        header.addView(handle, handleParams);

        TextView title = new TextView(this);
        title.setText(titleText);
        title.setTextColor(C_TEXT);
        title.setTextSize(20);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        header.addView(title);

        if (subtitleText != null && !subtitleText.isEmpty()) {
            TextView subtitle = new TextView(this);
            subtitle.setText(subtitleText);
            subtitle.setTextColor(C_MUTED);
            subtitle.setTextSize(12);
            subtitle.setPadding(0, dp(4), 0, dp(10));
            header.addView(subtitle);
        }

        if (heightPercent <= 0) {
            root.addView(body, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        } else {
            ScrollView scroll = new ScrollView(this);
            root.content = scroll;
            scroll.setFillViewport(false);
            scroll.setClipToPadding(false);
            scroll.setFocusable(true);
            scroll.setFocusableInTouchMode(true);
            scroll.addView(body, new ScrollView.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
            root.addView(scroll, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f));
        }

        LinearLayout actions = new LinearLayout(this);
        actions.setGravity(Gravity.CENTER_VERTICAL);
        actions.setPadding(0, dp(10), 0, 0);
        root.addView(actions, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        if (onDelete != null) {
            TextView delete = new TextView(this);
            delete.setText(Lang.t("删除", "Delete"));
            delete.setTextColor(C_RED);
            delete.setTextSize(14);
            delete.setTypeface(Typeface.DEFAULT_BOLD);
            delete.setPadding(dp(4), dp(10), dp(14), dp(10));
            delete.setClickable(true);
            delete.setFocusable(true);
            delete.setOnClickListener(v -> {
                dialog.dismiss();
                onDelete.run();
            });
            actions.addView(delete);
        }

        boolean tight = getResources().getConfiguration().screenWidthDp < 400
                || getResources().getConfiguration().fontScale > 1.15f;
        if (tight && onPrimary != null) {
            actions.setGravity(Gravity.END | Gravity.CENTER_VERTICAL);
        } else {
            View spacer = new View(this);
            actions.addView(spacer, new LinearLayout.LayoutParams(0, 1, 1f));
        }

        TextView cancel = new TextView(this);
        cancel.setText(onPrimary == null ? Lang.t("关闭", "Close") : Lang.t("取消", "Cancel"));
        cancel.setTextColor(C_MUTED);
        cancel.setTextSize(14);
        cancel.setTypeface(Typeface.DEFAULT_BOLD);
        cancel.setGravity(Gravity.CENTER);
        cancel.setPadding(dp(tight?8:16), dp(11), dp(tight?8:16), dp(11));
        cancel.setOnClickListener(v -> dialog.dismiss());
        actions.addView(cancel);

        if (onPrimary != null) {
            TextView primary = new TextView(this);
            primary.setText(primaryText);
            primary.setTextColor(Color.WHITE);
            primary.setTextSize(14);
            primary.setTypeface(Typeface.DEFAULT_BOLD);
            primary.setGravity(Gravity.CENTER);
            primary.setPadding(dp(tight?10:20), dp(11), dp(tight?10:20), dp(11));
            primary.setBackground(rounded(C_ACCENT, dp(12), C_ACCENT, 0));
            primary.setOnClickListener(v -> onPrimary.run());
            LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            params.leftMargin = dp(8);
            if (tight) {
                params.width = 0;
                params.weight = 1;
                primary.setAutoSizeTextTypeUniformWithConfiguration(11,14,1,android.util.TypedValue.COMPLEX_UNIT_SP);
            }
            actions.addView(primary, params);
        }

        dialog.setContentView(shell);
        dialog.show();
        Window shown = dialog.getWindow();
        if (shown != null) {
            shown.setGravity(Gravity.BOTTOM);
            shown.setLayout(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT);
            shown.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE);
            // When the app goes to background, drop dialog focus so Android does
            // not restore/scroll to the old input when the app returns.
            shown.getDecorView().setOnFocusChangeListener((v, hasFocus) -> {
                if (!hasFocus) {
                    View focused = dialog.getCurrentFocus();
                    if (focused != null) focused.clearFocus();
                }
            });
        }

        final int[] parkedHeight = {requested};
        if (requested > 0) {
            final int[] lastIme = {-1};
            final ViewTreeObserver.OnGlobalLayoutListener imeListener = () -> {
                int ime = currentImeHeight(shell);
                if (ime == lastIme[0]) return;
                lastIme[0] = ime;
                if (ime > dp(80)) {
                    int available = Math.max(1, Math.min(shell.getHeight(), screenHeight - ime) - dp(8));
                    rootParams.height = Math.min(parkedHeight[0], available);
                    rootParams.bottomMargin = Math.max(0, ime - (screenHeight - shell.getHeight()));
                } else {
                    rootParams.height = parkedHeight[0];
                    rootParams.bottomMargin = 0;
                }
                root.setLayoutParams(rootParams);
            };
            shell.getViewTreeObserver().addOnGlobalLayoutListener(imeListener);
            shell.addOnAttachStateChangeListener(new View.OnAttachStateChangeListener() {
                @Override public void onViewAttachedToWindow(View v) {}
                @Override public void onViewDetachedFromWindow(View v) {
                    if (v.getViewTreeObserver().isAlive())
                        v.getViewTreeObserver().removeOnGlobalLayoutListener(imeListener);
                }
            });
        }

        if (requested > 0) {
            // Slide the sheet up from the bottom when it opens.
            root.setTranslationY(Math.min(dp(110), requested));
            root.post(() -> root.animate()
                    .translationY(0f)
                    .setDuration(210)
                    .setInterpolator(new DecelerateInterpolator())
                    .start());
        }

        // Keep controls attached to the bottom while the viewport changes height.
        // Layout requests are batched by Android into the next display traversal.
        root.drag = new View.OnTouchListener() {
            private android.view.VelocityTracker velocity;
            private android.animation.ValueAnimator spring;
            private float startY, startHeight, parkedOffset;
            private int limit, floor, threshold, before;
            private boolean closing, moved;
            private final int slop = android.view.ViewConfiguration.get(MainActivity.this).getScaledTouchSlop();

            private void resize(int visible) {
                int height = Math.max(floor, visible);
                if (rootParams.height != height) {
                    rootParams.height = height;
                    root.requestLayout();
                }
                // Below the usable control height, slide the whole sheet off screen.
                root.setTranslationY(height - visible);
            }

            @Override public boolean onTouch(View view, MotionEvent event) {
                if (closing) return true;
                int action = event.getActionMasked();
                if (action == MotionEvent.ACTION_DOWN) {
                    if(spring!=null && spring.isRunning()) {
                        spring.cancel();
                        parkedOffset = root.getTranslationY();
                        if(requested>0) parkedHeight[0]=rootParams.height;
                    }
                    root.animate().cancel();
                    startY = event.getRawY();
                    before = rootParams.height;
                    startHeight = root.getHeight() - root.getTranslationY();
                    limit = Math.max(1, (int)(.96f * Math.min(screenHeight, shell.getHeight() - rootParams.bottomMargin)));
                    int controls = header.getHeight() + actions.getHeight() + root.getPaddingTop() + root.getPaddingBottom();
                    floor = root.content == null ? root.getHeight() : Math.min(limit, controls + dp(44));
                    int initial = requested > 0 ? requested : root.getHeight();
                    threshold = Math.min(Math.round(limit * .26f), Math.round(initial * .55f));
                    moved = false;
                    if (velocity != null) velocity.recycle();
                    velocity = android.view.VelocityTracker.obtain();
                }
                if (velocity == null) return false;
                MotionEvent raw = MotionEvent.obtain(event);
                raw.offsetLocation(0, event.getRawY() - event.getY());
                velocity.addMovement(raw);
                raw.recycle();
                float delta = event.getRawY() - startY;
                if (event.getPointerCount() > 1) action = MotionEvent.ACTION_CANCEL;
                moved |= Math.abs(delta) > slop;
                int visible = SheetMotion.rubber(startHeight - delta, limit);
                if (moved && action == MotionEvent.ACTION_MOVE) resize(visible);
                if (action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_CANCEL) {
                    velocity.computeCurrentVelocity(1000, dp(5000));
                    float speed = velocity.getYVelocity();
                    velocity.recycle();
                    velocity = null;
                    if (!moved || action == MotionEvent.ACTION_CANCEL) {
                        rootParams.height = before;
                        root.requestLayout();
                        root.setTranslationY(parkedOffset);
                        return true;
                    }
                    resize(visible);
                    closing = SheetMotion.dismiss(visible, threshold, speed,
                            getResources().getDisplayMetrics().density, delta, slop);
                    if (closing) {
                        long ms = Math.max(95L, Math.min(245L, (long)(1000f * visible / Math.max(dp(1400), speed))));
                        root.animate().translationY(rootParams.height + rootParams.bottomMargin).setDuration(ms)
                                .setInterpolator(new DecelerateInterpolator())
                                .withEndAction(() -> { if (dialog.isShowing()) dialog.dismiss(); }).start();
                    } else {
                        int target = SheetMotion.anchor(visible, limit, threshold + dp(12),
                                requested > 0 ? requested : floor, speed, getResources().getDisplayMetrics().density);
                        parkedOffset = Math.max(0, floor-target);
                        if (requested > 0) parkedHeight[0] = Math.max(floor,target);
                        if(target != visible){
                            spring = android.animation.ValueAnimator.ofInt(visible,target);
                            spring.setDuration(285);
                            spring.setInterpolator(new android.view.animation.OvershootInterpolator(.85f));
                            spring.addUpdateListener(v -> resize((Integer)v.getAnimatedValue()));
                            spring.start();
                        }
                    }
                }
                return true;
            }
        };
        header.setOnTouchListener(root.drag);
        return dialog;
    }

    private View sheetRow(String titleText, String detailText, Runnable action) {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setPadding(dp(14), dp(13), dp(12), dp(13));
        row.setBackground(rounded(0xFFFFFFFF, dp(14), C_LINE, 1));
        LinearLayout.LayoutParams rowParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        rowParams.topMargin = dp(8);
        row.setLayoutParams(rowParams);

        LinearLayout texts = new LinearLayout(this);
        texts.setOrientation(LinearLayout.VERTICAL);
        row.addView(texts, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

        TextView title = new TextView(this);
        title.setText(titleText);
        title.setTextColor(C_TEXT);
        title.setTextSize(14);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        texts.addView(title);

        TextView detail = new TextView(this);
        detail.setText(detailText);
        detail.setTextColor(C_MUTED);
        detail.setTextSize(12);
        detail.setPadding(0, dp(3), 0, 0);
        texts.addView(detail);

        TextView arrow = new TextView(this);
        arrow.setText("›");
        arrow.setTextColor(C_MUTED);
        arrow.setTextSize(20);
        arrow.setPadding(dp(10), 0, 0, 0);
        row.addView(arrow);
        row.setOnClickListener(v -> action.run());
        return row;
    }

    private GradientDrawable surface(int base,int radius){
        if(!glass)return rounded(base,dp(radius),C_LINE,1);
        GradientDrawable g=new GradientDrawable(GradientDrawable.Orientation.TL_BR,
            new int[]{0xffffffff,base,0xc2e0f8ee,0xeefef7ed});
        g.setCornerRadius(dp(radius));g.setStroke(dp(1),Color.WHITE);
        return g;
    }
    private void pressFeedback(View v){
        if(!glass)return;
        v.setElevation(dp(2));
        v.setOnTouchListener((item,event)->{
            int a=event.getActionMasked();
            if(a==MotionEvent.ACTION_DOWN || a==MotionEvent.ACTION_UP || a==MotionEvent.ACTION_CANCEL){
                boolean down=a==MotionEvent.ACTION_DOWN;
                float scale=down?.963f:1f;
                item.animate().scaleX(scale).scaleY(scale).setDuration(down?85:275)
                    .setInterpolator(down?new android.view.animation.DecelerateInterpolator():new android.view.animation.OvershootInterpolator(1.5f)).start();
            }
            return false;
        });
    }
    private LinearLayout card() {
        LinearLayout layout = new LinearLayout(this);
        layout.setOrientation(LinearLayout.VERTICAL);
        layout.setBackground(surface(0xF9FFFFFF,26));
        return layout;
    }

    private View withMargins(View view) {
        LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        params.topMargin = dp(12);
        view.setLayoutParams(params);
        return view;
    }

    private TextView cardTitle(String text) {
        TextView view = new TextView(this);
        view.setText(text);
        view.setTextColor(C_TEXT);
        view.setTextSize(16);
        view.setTypeface(Typeface.DEFAULT_BOLD);
        return view;
    }

    private TextView actionButton(String text, boolean primary) {
        TextView view = new TextView(this);
        view.setText(text);
        view.setTextColor(primary ? Color.WHITE : C_ACCENT);
        view.setTextSize(13);
        view.setTypeface(Typeface.DEFAULT_BOLD);
        view.setGravity(Gravity.CENTER);
        view.setPadding(dp(12), dp(12), dp(12), dp(12));
        view.setBackground(primary ? rounded(C_ACCENT, dp(23), C_ACCENT, 0)
                : surface(C_ACCENT_SOFT,23));
        pressFeedback(view);
        view.setMinHeight(dp(48));
        view.setForeground(new android.graphics.drawable.RippleDrawable(
                android.content.res.ColorStateList.valueOf(primary ? 0x44FFFFFF : 0x2600796A),
                null, rounded(Color.WHITE, dp(12), 0, 0)));
        view.setClickable(true);
        view.setFocusable(true);
        return view;
    }

    private GradientDrawable rounded(int color, int radius, int strokeColor, int strokeWidth) {
        GradientDrawable drawable = new GradientDrawable();
        drawable.setColor(color);
        drawable.setCornerRadius(radius);
        if (strokeWidth > 0) drawable.setStroke(strokeWidth, strokeColor);
        return drawable;
    }

    private int dp(int value) {
        return (int) (value * getResources().getDisplayMetrics().density + 0.5f);
    }

    private void toast(String text) {
        if (text != null) Toast.makeText(this, text, Toast.LENGTH_SHORT).show();
    }
}
