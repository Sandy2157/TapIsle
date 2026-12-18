package com.desklink.app;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.database.Cursor;
import android.net.ConnectivityManager;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.NetworkRequest;
import android.net.Uri;
import android.os.Binder;
import android.os.Build;
import android.os.Environment;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;
import android.net.wifi.WifiManager;
import android.provider.MediaStore;
import android.provider.OpenableColumns;
import android.util.Log;
import android.widget.Toast;

import org.json.JSONObject;

import java.io.BufferedInputStream;
import java.io.BufferedOutputStream;
import java.io.DataInputStream;
import java.io.DataOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public final class LinkService extends Service {
    private static final String TAG = "TapIsleService";
    public static final String ACTION_START = "com.desklink.app.action.START";
    public static final String ACTION_CONNECT = "com.desklink.app.action.CONNECT";
    public static final String ACTION_DISCONNECT = "com.desklink.app.action.DISCONNECT";
    public static final String ACTION_SEND_FILE = "com.desklink.app.action.SEND_FILE";
    public static final String ACTION_CLIP_GET = "com.desklink.app.action.CLIP_GET";
    public static final String ACTION_CLIP_SET = "com.desklink.app.action.CLIP_SET";
    public static final String ACTION_ACTION = "com.desklink.app.action.ACTION";

    public static final String EXTRA_HOST = "host";
    public static final String EXTRA_PORT = "port";
    public static final String EXTRA_CODE = "code";
    public static final String EXTRA_URI = "uri";
    public static final String EXTRA_TEXT = "text";
    public static final String EXTRA_PASTE = "paste";
    public static final String EXTRA_ACTION = "action";
    public static final String EXTRA_ARG = "arg";

    public static final String STATE_DISCONNECTED = "disconnected";
    public static final String STATE_CONNECTING = "connecting";
    public static final String STATE_CONNECTED = "connected";
    public static final String STATE_RECONNECTING = "reconnecting";
    public static final String STATE_ERROR = "error";

    private static final int NOTIFICATION_ID = 2417;
    private static final String CHANNEL_ID = "desklink_connection";
    private static final int MAX_AUTO_ATTEMPTS = 3;

    public interface Listener {
        void onState(String state, String detail, boolean connected);
        void onClipboard(String text, String source);
        void onToast(String text);
        void onRemoteText(String text);
        void onPairingRequired(String host, int port, String message);
        void onFileProgress(String name, long transferred, long total, boolean done, boolean failed, boolean receive);
        void onAppsChanged();
    }

    public final class LocalBinder extends Binder {
        public LinkService service() {
            return LinkService.this;
        }
    }

    private final LocalBinder binder = new LocalBinder();
    private final Handler main = new Handler(Looper.getMainLooper());
    private final Object writeLock = new Object();
    private final Object stateLock = new Object();
    private final ExecutorService sendExecutor = Executors.newSingleThreadExecutor();

    private volatile boolean running;
    private volatile boolean appVisible;
    private volatile long lastTransferProgress;
    private int probeVersion;
    private volatile boolean userStopped;
    private volatile boolean explicitStop;
    private volatile int generation;
    private volatile String state = STATE_DISCONNECTED;
    private volatile String stateDetail = "";
    private volatile Socket socket;
    private volatile DataInputStream input;
    private volatile DataOutputStream output;
    private volatile long lastReceived;
    private volatile String pcKeys = "[]";
    private volatile boolean pointerEnabled, pointerNeedsPairing;
    private volatile int pointerVersion;
    private final Object pointerLock = new Object();
    private int queuedPointers;
    private PointerFrame pendingPointer;
    private volatile long snapshot;
    public String pcKeys(){ return pcKeys; }

    private void updateSnapshot(JSONObject msg){
        if(msg.optJSONArray("apps")!=null) Prefs.setAppsJson(this,msg.optJSONArray("apps").toString());
        pcKeys=msg.optString("hotkeys","[]");
        snapshot++;
        main.post(()->{ Listener l=listener; if(l!=null) l.onAppsChanged(); });
    }
    private volatile String host = "";
    private volatile int port = Protocol.PORT;
    private volatile String pendingCode = "";
    private volatile String serverName = "";
    private volatile boolean bleAuthenticated;
    private volatile boolean autoClipboard;
    private volatile String lastRemoteClipboard = "";
    private volatile String lastSyncedClipboard = "";
    private volatile String pendingFileSendId = "";
    private volatile long lastRemoteClipboardAt;
    private PowerManager.WakeLock wakeLock;
    private WifiManager.WifiLock wifiLock;
    private ConnectivityManager connectivityManager;
    private ConnectivityManager.NetworkCallback wifiCallback;
    private volatile Network boundWifi;
    private ClipboardManager clipboardWatcher;
    private final ClipboardManager.OnPrimaryClipChangedListener clipboardListener = this::onLocalClipboardChanged;

    private Thread connectThread;
    private Thread heartbeatThread;
    private Thread fileSendThread;
    private Listener listener;
    private BlePeripheral ble;

    @Override
    public void onCreate() {
        super.onCreate();
        Lang.init(this);
        stateDetail = Lang.t("未连接", "Offline");
        running = true;
        createChannel();
        startForeground(NOTIFICATION_ID, buildNotification(Lang.t("未连接", "Offline"), Lang.t("等待连接电脑", "Waiting for PC")));
        host = Prefs.lastHost(this);
        port = Prefs.lastPort(this);
        serverName = Prefs.lastServerName(this);
        autoClipboard = false;
        acquireLocks();
        bindToWifi();
        registerClipboardWatcher();

        if (Prefs.bleEnabled(this)) {
            createBle();
        }

        if (Prefs.autoReconnect(this) && host != null && host.length() > 0 && hasWifiTransport()) {
            connect(host, port, "");
        } else {
            setState(STATE_DISCONNECTED, Lang.t("未连接", "Offline"));
        }
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        if (intent == null) return START_STICKY;
        String action = intent.getAction();
        if (action == null) return START_STICKY;
        switch (action) {
            case ACTION_START:
                if (!isConnected() && host != null && host.length() > 0
                        && !userStopped && Prefs.autoReconnect(this)) {
                    ensureConnected();
                }
                break;
            case ACTION_CONNECT:
                connect(intent.getStringExtra(EXTRA_HOST), intent.getIntExtra(EXTRA_PORT, Protocol.PORT),
                        intent.getStringExtra(EXTRA_CODE));
                break;
            case ACTION_DISCONNECT:
                disconnect();
                break;
            case ACTION_CLIP_GET:
                requestClipboard();
                break;
            case ACTION_CLIP_SET:
                sendClipboard(intent.getStringExtra(EXTRA_TEXT), intent.getBooleanExtra(EXTRA_PASTE, false));
                break;
            case ACTION_SEND_FILE:
                String uriText = intent.getStringExtra(EXTRA_URI);
                if (uriText != null) sendFile(Uri.parse(uriText));
                break;
            case ACTION_ACTION:
                sendAction(intent.getStringExtra(EXTRA_ACTION), intent.getStringExtra(EXTRA_ARG));
                break;
        }
        return START_STICKY;
    }

    @Override
    public void onTaskRemoved(Intent rootIntent) {
        // Swiping the task away must not tear down a live foreground link.
        // Do not revive a connection the user explicitly stopped first.
        // Preserve the saved preference, including a manual disconnect before service recreation.
        Log.d(TAG, "task removed; keep foreground connection");
        super.onTaskRemoved(rootIntent);
    }

    @Override
    public IBinder onBind(Intent intent) {
        return binder;
    }

    @Override
    public void onDestroy() {
        // If the system reclaims the service, do not mark the connection as
        // user-stopped: START_STICKY will recreate us and onCreate should
        // reconnect to the remembered host.
        if (explicitStop) userStopped = true;
        running = false;
        generation++;
        closeSocket();
        sendExecutor.shutdownNow();
        if (clipboardWatcher != null) {
            try { clipboardWatcher.removePrimaryClipChangedListener(clipboardListener); } catch (Exception ignored) { }
            clipboardWatcher = null;
        }
        releaseLocks();
        unbindWifi();
        if (ble != null) {
            ble.stop();
            ble = null;
        }
        super.onDestroy();
    }

    private void createBle() {
        ble = new BlePeripheral(this);
        ble.setListener(new BlePeripheral.Listener() {
            @Override
            public void onLog(String message) {
                Log.d(TAG, message);
            }

            @Override
            public void onMessage(String json, BlePeripheral.Responder responder) {
                main.post(() -> handleBleMessage(json, responder));
            }

            @Override
            public void onReset() {
                bleAuthenticated = false;
            }
        });
        ble.start();
    }

    public void restartBle() {
        if (!Prefs.bleEnabled(this)) return;
        if (ble == null) createBle();
        else ble.start();
    }

    public void setListener(Listener listener) {
        this.listener = listener;
        if (listener != null) {
            listener.onState(state, stateDetail, STATE_CONNECTED.equals(state));
        }
    }

    public boolean isConnected() {
        return STATE_CONNECTED.equals(state) && socket != null && !socket.isClosed();
    }

    public String state() {
        return state;
    }

    public String serverName() {
        return serverName;
    }

    public synchronized void disconnect() {
        explicitStop = true;
        userStopped = true;
        Prefs.setAutoReconnect(this, false);
        generation++;
        closeSocket();
        if (ble != null) ble.stopAdvertising();
        setState(STATE_DISCONNECTED, Lang.t("已断开（下次手动连接）", "Disconnected. Reconnect manually."));
    }

    public synchronized void connect(String host, int port, String code) {
        if (host == null || host.trim().isEmpty()) {
            toast(Lang.t("请输入电脑 IP 地址", "Enter the PC IP address."));
            return;
        }
        this.host = host.trim();
        this.port = port <= 0 ? Protocol.PORT : port;
        this.pendingCode = code == null ? "" : code.trim();
        this.explicitStop = false;
        this.userStopped = false;
        Prefs.setAutoReconnect(this, true);
        Prefs.rememberServer(this, this.host, this.port, serverName, null);
        final int myGeneration = ++generation;
        closeSocket();
        if (connectThread != null) connectThread.interrupt();
        connectThread = new Thread(() -> connectionWorker(myGeneration), "TapIsle-connect");
        connectThread.start();
    }

    private void connectionWorker(int myGeneration) {
        int attempt = 0;
        while (running && !userStopped && myGeneration == generation) {
            try {
                if (attempt > 0 && hasWifiTransport()) {
                    String[] found = DiscoveryClient.findServer(this, 1200);
                    if(myGeneration!=generation)return;
                    if (found != null && found.length >= 3 && found[0].equals(host)) {
                        host = found[0];
                        port = Integer.parseInt(found[1]);
                        serverName = found[2];
                        Prefs.rememberServer(this, host, port, serverName, null);
                        Log.d(TAG, "rediscovered server " + host + ":" + port);
                    }
                }
                if (!running || userStopped || myGeneration != generation) return;
                setState(attempt == 0 ? STATE_CONNECTING : STATE_RECONNECTING,
                        attempt == 0 ? Lang.t("正在连接 ", "Connecting to ") + host + "..." : Lang.t("正在重连 ", "Reconnecting to ") + host + "...");
                openAndHandshake(myGeneration);
                if(myGeneration!=generation)return;
                attempt = 0;
                lastReceived = System.currentTimeMillis();
                setState(STATE_CONNECTED, Lang.t("已连接 ", "Connected to ") + (serverName.length() > 0 ? serverName : host));
                if (ble != null) ble.stopAdvertising();
                final Socket activeSocket = socket;
                heartbeatThread = new Thread(() -> heartbeatLoop(myGeneration, activeSocket), "TapIsle-heartbeat");
                heartbeatThread.start();
                readLoop(myGeneration);
            } catch (PairingException pe) {
                if(myGeneration!=generation)return;
                Prefs.setAutoReconnect(this,false);
                explicitStop = true;
                userStopped = true;
                setState(STATE_ERROR, pe.getMessage());
                notifyPairingRequired(pe.getMessage());
                break;
            } catch (Exception e) {
                Log.d(TAG, "connection ended: " + e.getMessage());
            } finally {
                synchronized (this) {
                    if (myGeneration == generation) {
                        if (heartbeatThread != null) heartbeatThread.interrupt();
                        closeSocket();
                    }
                }
                if (running && !userStopped && myGeneration == generation && ble != null) {
                    ble.startAdvertising();
                }
            }
            if (!running || userStopped || myGeneration != generation) break;
            attempt++;
            if (!canRetry()) {
                setState(STATE_ERROR, Lang.t("连接已中断，返回应用或恢复局域网后将重试。", "Connection lost. We’ll retry when you return or your network is back."));
                break;
            }
            if (attempt >= MAX_AUTO_ATTEMPTS) {
                // Do not hammer the network forever. This is almost always a
                // different Wi-Fi / different subnet, or the PC app is not running.
                setState(STATE_ERROR,
                        Lang.t("连续 ", "Failed ") + MAX_AUTO_ATTEMPTS + Lang.t(" 次连接失败，返回应用或恢复网络时将重试。请确认电脑仍连接手机热点或同一 Wi-Fi，且 TapIsle 已启动。", " times. Check that TapIsle is running and your PC is on your hotspot or Wi-Fi. We’ll retry when you return."));
                break;
            }
            setState(STATE_RECONNECTING, Lang.t("连接断开，正在重试（", "Retrying (") + attempt + "/" + MAX_AUTO_ATTEMPTS + "）...");
            int delay = Math.min(10, attempt) * 1500;
            try {
                Thread.sleep(delay);
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
                break;
            }
        }
    }

    private void openAndHandshake(int myGeneration) throws Exception {
        Socket s = new Socket();
        synchronized(this){
            if(myGeneration!=generation){s.close();return;}
            socket=s;
        }
        s.connect(new InetSocketAddress(host, port), 5000);
        s.setTcpNoDelay(true);
        s.setKeepAlive(true);
        s.setSoTimeout(9000);
        DataInputStream in = new DataInputStream(new BufferedInputStream(s.getInputStream()));
        DataOutputStream out = new DataOutputStream(new BufferedOutputStream(s.getOutputStream()));

        synchronized (this) {
            if(myGeneration!=generation){s.close();return;}
            if(socket!=s){s.close();return;}
            input = in;
            output = out;
        }

        JSONObject hello = Protocol.message("hello");
        hello.put("deviceId", Prefs.deviceId(this));
        hello.put("deviceName", Prefs.deviceName());
        hello.put("appVersion", Protocol.VERSION);
        String token = Prefs.token(this);
        if (token != null && token.length() > 0) {
            hello.put("token", token);
        } else if (pendingCode.length() > 0) {
            hello.put("code", pendingCode);
        }
        synchronized (writeLock) {
            Protocol.write(out, hello);
        }

        JSONObject reply;
        try {
            reply = Protocol.read(in);
        } catch (Exception e) {
            throw new IOException(Lang.t("等待电脑响应失败", "PC timed out"), e);
        }
        if(myGeneration!=generation)return;
        String type = reply.optString("type");
        if ("hello_err".equals(type)) {
            String reason = reply.optString("reason", "error");
            String message = reply.optString("message", Lang.t("配对失败", "Pairing failed"));
            if ("bad_token".equals(reason) || "pairing_required".equals(reason)) {
                Prefs.setToken(this, "");
                throw new PairingException(message);
            }
            throw new IOException(message);
        }
        if (!"hello_ok".equals(type)) throw new IOException(Lang.t("电脑返回了未知响应", "Unknown response from PC"));
        pointerEnabled = reply.optBoolean("pointer", false);
        pointerVersion = reply.optInt("pointerVersion",1);
        pointerNeedsPairing = !reply.optBoolean("pairingRequired", true);

        String newToken = reply.optString("token", "");
        serverName = reply.optString("serverName", host);
        if (newToken.length() > 0) Prefs.setToken(this, newToken);
        updateSnapshot(reply);
        if (reply.has("autoClipboard")) autoClipboard = reply.optBoolean("autoClipboard", autoClipboard);
        // Do not sync the clipboard just because a connection was established.
        lastSyncedClipboard = readClipboard();
        Prefs.rememberServer(this, host, port, serverName, newToken);
        s.setSoTimeout(0);
        pendingCode = "";
        toast(Lang.t("已连接 ", "Connected to ") + serverName);
    }

    private void readLoop(int myGeneration) throws Exception {
        while (running && !userStopped && myGeneration == generation && socket != null && !socket.isClosed()) {
            JSONObject msg = Protocol.read(input);
            if(myGeneration!=generation)return;
            lastReceived = System.currentTimeMillis();
            String type = msg.optString("type");
            if ("file_begin".equals(type)) {
                receiveFile(msg);
                continue;
            }
            if ("ping".equals(type)) {
                JSONObject pong = Protocol.message("pong");
                pong.put("t", msg.optLong("t"));
                sendObject(pong);
            } else if ("text".equals(type)) {
                String text = msg.optString("text", "");
                setClipboard(text);
                main.post(() -> {
                    Listener l = listener;
                    if (l != null) l.onRemoteText(text);
                });
            } else if ("clip".equals(type) || "clip_push".equals(type)) {
                String text = msg.optString("text", "");
                handleIncomingClipboard(text, Lang.t("电脑", "PC"));
            } else if ("server_stop".equals(type)) {
                explicitStop = true;
                userStopped = true;
                Prefs.setAutoReconnect(this, false);
                generation++;
                closeSocket();
                setState(STATE_DISCONNECTED, Lang.t("电脑服务已停止，请手动连接", "PC service stopped. Reconnect manually."));
                toast(msg.optString("reason", Lang.t("电脑服务已停止", "PC service stopped")));
                return;
            } else if ("disconnect".equals(type)) {
                explicitStop = true;
                userStopped = true;
                Prefs.setAutoReconnect(this, false);
                generation++;
                closeSocket();
                setState(STATE_DISCONNECTED, Lang.t("电脑已断开，请手动重连", "Disconnected by PC. Reconnect manually."));
                toast(msg.optString("reason", Lang.t("电脑已断开", "PC disconnected")));
                return;
            } else if ("file_done".equals(type)) {
                String id = msg.optString("id");
                if (id.equals(pendingFileSendId)) {
                    pendingFileSendId = "";
                    boolean ok = msg.optBoolean("ok", false);
                    if (ok) toast(Lang.t("文件已发送到电脑", "Sent file to PC"));
                    else toast(Lang.t("电脑接收失败: ", "PC could not receive file: ") + msg.optString("error", Lang.t("未知错误", "Unknown error")));
                }
            } else if ("get_phone_text".equals(type)) {
                try {
                    JSONObject reply = Protocol.message("phone_text");
                    reply.put("text", readClipboard());
                    sendObject(reply);
                } catch (Exception ignored) {
                }
            } else if ("apps".equals(type)) {
                updateSnapshot(msg);
            } else if ("config".equals(type)) {
                if (msg.has("autoClipboard")) {
                    autoClipboard = msg.optBoolean("autoClipboard", autoClipboard);
                    Prefs.setAutoClipboard(this, autoClipboard);
                }
            } else if ("ack".equals(type)) {
                if (!msg.optBoolean("ok", true)) {
                    toast(msg.optString("error", Lang.t("电脑返回错误", "PC error")));
                }
            } else if ("toast".equals(type)) {
                toast(msg.optString("text"));
            }
        }
    }

    private void heartbeatLoop(int myGeneration, Socket activeSocket) {
        while (running && !userStopped && myGeneration == generation && isConnected()) {
            try {
                Thread.sleep(6000);
            } catch (InterruptedException e) {
                return;
            }
            if (myGeneration != generation || socket != activeSocket || !isConnected()) return;
            try {
                JSONObject ping = Protocol.message("ping");
                ping.put("t", System.currentTimeMillis());
                sendObject(ping);
            } catch (Exception e) {
                closeIfCurrent(activeSocket);
                return;
            }
            if (System.currentTimeMillis() - lastReceived > 35000) {
                Log.w(TAG, "heartbeat timeout");
                closeIfCurrent(activeSocket);
                return;
            }
        }
    }

    boolean canPoint() { return pointerEnabled && isConnected(); }
    boolean needsPairing() { return pointerNeedsPairing; }

    boolean smoothPointer() { return pointerVersion >= 2; }

    // Combine adjacent samples only until the writer takes them. A button is an ordering barrier.
    void pointer(String op, int x, int y) {
        pointer(op,x,y,0);
    }
    void pointer(String op, int x, int y,long sampleMs) {
        Socket current = socket;
        if (current == null || !canPoint()) return;
        long now = android.os.SystemClock.elapsedRealtime();
        synchronized (pointerLock) {
            PointerFrame last = pendingPointer;
            boolean stream = "glide".equals(op) || "wheel".equals(op) || "move".equals(op) || "scroll".equals(op);
            if (stream && last != null && last.session == current && last.op.equals(op) && now-last.when < 40) {
                last.x += x; last.y += y; last.sampleMs=sampleMs;
                return;
            }
            if (queuedPointers >= 12 && !"up".equals(op)) return;
            PointerFrame frame = new PointerFrame(current,op,x,y,now);
            frame.sampleMs=sampleMs;
            pendingPointer = frame;
            queuedPointers++;
            try { sendExecutor.execute(frame); }
            catch (java.util.concurrent.RejectedExecutionException stopped) { queuedPointers--; pendingPointer=null; }
        }
    }
    // Only used under writeLock. Reuse ASCII storage for the high-frequency numeric frames.
    private final StringBuilder pointerJson=new StringBuilder(128);
    private final byte[] pointerBytes=new byte[128];
    private void writeMotion(DataOutputStream out,boolean glide,int x,int y,long timestamp)throws IOException{
        pointerJson.setLength(0);
        pointerJson.append("{\"type\":\"pointer\",\"op\":\"").append(glide?"glide":"wheel")
            .append("\",\"x\":").append(x).append(",\"y\":").append(y);
        if(timestamp>0)pointerJson.append(",\"sampleMs\":").append(timestamp);
        pointerJson.append('}');
        int n=pointerJson.length();
        for(int i=0;i<n;i++)pointerBytes[i]=(byte)pointerJson.charAt(i);
        out.writeInt(n);
        out.write(pointerBytes,0,n);
        out.flush();
    }
    private final class PointerFrame implements Runnable {
        final Socket session;
        final String op;
        final long when;
        long sampleMs;
        int x,y;
        PointerFrame(Socket session,String op,int x,int y,long when){
            this.session=session;this.op=op;this.x=x;this.y=y;this.when=when;
        }
        @Override public void run() {
            try {
                synchronized (writeLock) {
                    synchronized (pointerLock) {
                        if (pendingPointer==this) pendingPointer=null;
                        queuedPointers--;
                    }
                    DataOutputStream stream=output;
                    if (session!=socket || stream==null || !canPoint()) return;
                    if (!"up".equals(op) && (!appVisible || android.os.SystemClock.elapsedRealtime()-when>100)) return;
                    if("glide".equals(op)||"wheel".equals(op)){
                        writeMotion(stream,"glide".equals(op),x,y,sampleMs);
                        return;
                    }
                    JSONObject frame=Protocol.message("pointer");
                    frame.put("op",op).put("x",x).put("y",y);
                    if(sampleMs>0)frame.put("sampleMs",sampleMs);
                    Protocol.write(stream,frame);
                }
            } catch(IOException failure){ closeIfCurrent(session); }
            catch(org.json.JSONException impossible){ Log.w(TAG,"Pointer frame",impossible); }
        }
    }

    private void sendObject(JSONObject msg) throws IOException {
        synchronized (writeLock) {
            DataOutputStream out = output;
            if (out == null) throw new IOException(Lang.t("未连接", "Offline"));
            Protocol.write(out, msg);
        }
    }

    public void requestClipboard() {
        if (!isConnected()) {
            toast(Lang.t("还没有连接电脑", "Connect to a PC first"));
            return;
        }
        try {
            JSONObject msg = Protocol.message("clip_get");
            msg.put("id", newId());
            sendAsync(msg, Lang.t("拉取失败", "Read failed"));
            toast(Lang.t("正在拉取电脑剪贴板...", "Reading PC clipboard…"));
        } catch (Exception e) {
            toast(Lang.t("发送失败: ", "Send failed: ") + describe(e));
        }
    }

    public void sendClipboard(String text, boolean pasteOnPc) {
        if (text == null) text = "";
        if (text.getBytes(java.nio.charset.StandardCharsets.UTF_8).length > Protocol.MAX_CLIPBOARD) {
            toast(Lang.t("剪贴板内容超过 2 MiB", "Clipboard exceeds 2 MiB"));
            return;
        }
        if (!isConnected()) {
            toast(Lang.t("还没有连接电脑", "Connect to a PC first"));
            return;
        }
        try {
            JSONObject msg = Protocol.message(pasteOnPc ? "clip_set_paste" : "clip_set");
            msg.put("id", newId());
            msg.put("text", text);
            sendAsync(msg, Lang.t("发送失败", "Could not send"));
            toast(pasteOnPc ? Lang.t("已发送，电脑将粘贴", "Sent for pasting") : Lang.t("已发送到电脑剪贴板", "Sent to PC clipboard"));
        } catch (Exception e) {
            toast(Lang.t("发送失败: ", "Send failed: ") + describe(e));
        }
    }

    public void sendAction(String action, String arg) {
        if (!isConnected()) {
            toast(Lang.t("还没有连接电脑", "Connect to a PC first"));
            return;
        }
        try {
            JSONObject msg = Protocol.message("action");
            msg.put("id", newId());
            msg.put("action", action);
            msg.put("arg", arg == null ? "" : arg);
            sendAsync(msg, Lang.t("发送失败", "Could not send"));
        } catch (Exception e) {
            toast(Lang.t("发送失败: ", "Send failed: ") + describe(e));
        }
    }

    private void sendAsync(final JSONObject msg, final String failurePrefix) {
        sendExecutor.execute(() -> {
            try {
                sendObject(msg);
            } catch (Exception e) {
                toast(failurePrefix + ": " + describe(e));
            }
        });
    }

    private static String describe(Exception e) {
        if (e == null) return Lang.t("未知错误", "Unknown error");
        String message = e.getMessage();
        return message == null || message.isEmpty() ? e.getClass().getSimpleName() : message;
    }

    public void sendFile(final Uri uri) {
        if (!isConnected()) {
            toast(Lang.t("还没有连接电脑", "Connect to a PC first"));
            return;
        }
        if (fileSendThread != null && fileSendThread.isAlive()) {
            toast(Lang.t("正在发送另一个文件", "Another transfer is running"));
            return;
        }
        fileSendThread = new Thread(() -> doSendFile(uri), "TapIsle-file-send");
        fileSendThread.start();
    }

    private void doSendFile(Uri uri) {
        String name = "file";
        long size = -1;
        ContentResolver resolver = getContentResolver();
        try {
            Cursor cursor = resolver.query(uri, new String[]{OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE},
                    null, null, null);
            if (cursor != null) {
                try {
                    if (cursor.moveToFirst()) {
                        int ni = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME);
                        int si = cursor.getColumnIndex(OpenableColumns.SIZE);
                        if (ni >= 0) name = cursor.getString(ni);
                        if (si >= 0 && !cursor.isNull(si)) size = cursor.getLong(si);
                    }
                } finally {
                    cursor.close();
                }
            }
        } catch (Exception ignored) {
        }
        name = Protocol.safeName(name);
        final String displayName = name;
        File cacheCopy = new File(getCacheDir(), "outgoing-" + System.currentTimeMillis());
        boolean protocolStarted = false;
        try {
            // Copy first so file_begin carries the exact byte count. Some document
            // providers report 0/null size, which used to desynchronise the protocol.
            try (InputStream source = resolver.openInputStream(uri);
                 OutputStream temp = new FileOutputStream(cacheCopy)) {
                if (source == null) throw new IOException(Lang.t("无法读取文件", "Cannot read file"));
                byte[] buffer = new byte[64 * 1024];
                int read;
                while ((read = source.read(buffer)) > 0) temp.write(buffer, 0, read);
            }
            final long totalSize = cacheCopy.length();
            try (InputStream in = new FileInputStream(cacheCopy)) {
                synchronized (writeLock) {
                    DataOutputStream out = output;
                    if (out == null) throw new IOException(Lang.t("未连接", "Offline"));
                    String fileId = "f-" + newId();
                    pendingFileSendId = fileId;
                    JSONObject begin = Protocol.message("file_begin");
                    begin.put("id", fileId);
                    begin.put("name", displayName);
                    begin.put("size", totalSize);
                    begin.put("mime", getContentResolver().getType(uri));
                    protocolStarted = true;
                    Protocol.write(out, begin);

                    byte[] buffer = new byte[64 * 1024];
                    long sent = 0;
                    long lastReport = 0;
                    int read;
                    while ((read = in.read(buffer)) > 0) {
                        out.write(buffer, 0, read);
                        lastTransferProgress = System.currentTimeMillis();
                        sent += read;
                        if (sent - lastReport > 128 * 1024) {
                            lastReport = sent;
                            final long fSent = sent;
                            main.post(() -> notifyFile(displayName, fSent, totalSize, false, false, false));
                        }
                    }
                    out.flush();
                    if (sent != totalSize) throw new IOException(Lang.t("文件长度不一致", "File size changed"));
                    final long fSent = sent;
                    main.post(() -> notifyFile(displayName, fSent, totalSize, true, false, false));
                    updateNotification(Lang.t("已发送文件 ", "Sent ") + displayName, Lang.t("WiFi 文件传输", "Wi-Fi transfer"));
                }
            }
        } catch (Exception e) {
            main.post(() -> notifyFile(displayName, 0, 0, true, true, false));
            toast(Lang.t("发送文件失败: ", "Send failed: ") + describe(e));
            if (protocolStarted) closeSocket();
        } finally {
            try { cacheCopy.delete(); } catch (Exception ignored) { }
        }
    }

    private void receiveFile(JSONObject begin) throws Exception {
        String id = begin.optString("id");
        String name = Protocol.safeName(begin.optString("name", "file"));
        long size = begin.optLong("size", -1);
        if (size < 0 || size > 8L * 1024 * 1024 * 1024) throw new IOException(Lang.t("文件大小无效", "Invalid file size"));

        DownloadSink sink = DownloadSink.open(this, name, begin.optString("mime", "application/octet-stream"));
        long received = 0;
        long lastReport = 0;
        boolean saved = false;
        try {
            byte[] buffer = new byte[64 * 1024];
            while (received < size) {
                int want = (int) Math.min(buffer.length, size - received);
                int read = input.read(buffer, 0, want);
                if (read <= 0) throw new IOException(Lang.t("文件传输中断", "Transfer interrupted"));
                sink.stream.write(buffer, 0, read);
                received += read;
                lastReceived = System.currentTimeMillis();
                if (received - lastReport > 256 * 1024) {
                    lastReport = received;
                    final long fReceived = received;
                    main.post(() -> notifyFile(name, fReceived, size, false, false, true));
                }
            }
            sink.finish();
            saved = true;
            main.post(() -> notifyFile(name, size, size, true, false, true));
            toast(Lang.t("文件已保存: ", "Saved: ") + sink.displayPath);
            JSONObject done = Protocol.message("file_done");
            done.put("id", id);
            done.put("ok", true);
            done.put("path", sink.displayPath);
            sendObject(done);
        } catch (Exception e) {
            if (!saved) sink.abort();
            toast(Lang.t("文件接收失败: ", "Receive failed: ") + describe(e));
            try {
                JSONObject done = Protocol.message("file_done");
                done.put("id", id);
                done.put("ok", false);
                done.put("error", e.getMessage());
                sendObject(done);
            } catch (Exception ignored) {
            }
            throw e;
        }
    }

    private void handleIncomingClipboard(String text, String source) {
        if (text == null) text = "";
        final String clipboardText = text;
        main.post(() -> {
            setClipboard(clipboardText);
            toast(Lang.t("已复制", "Copied") + source + Lang.t("剪贴板 (", "Clipboard (") + clipboardText.length() + Lang.t(" 字符)", " chars)"));
            Listener l = listener;
            if (l != null) l.onClipboard(clipboardText, source);
        });
    }

    private void handleBleMessage(String json, BlePeripheral.Responder responder) {
        try {
            JSONObject msg = new JSONObject(json);
            String type = msg.optString("type");
            if ("ble_hello".equals(type)) {
                String token = Prefs.token(this);
                String given = msg.optString("token", "");
                if (token != null && token.length() > 0 && token.equals(given)) {
                    bleAuthenticated = true;
                    JSONObject ok = Protocol.message("ble_ok");
                    ok.put("deviceId", Prefs.deviceId(this));
                    ok.put("deviceName", Prefs.deviceName());
                    responder.send(ok.toString());
                    Log.d(TAG, "BLE authenticated");
                } else {
                    bleAuthenticated = false;
                    JSONObject err = Protocol.message("ble_err");
                    err.put("reason", "bad_token");
                    responder.send(err.toString());
                }
                return;
            }
            if (!bleAuthenticated) {
                JSONObject err = Protocol.message("ble_err");
                err.put("reason", "not_authenticated");
                responder.send(err.toString());
                return;
            }
            if ("ping".equals(type)) {
                JSONObject pong = Protocol.message("pong");
                pong.put("t", msg.optLong("t"));
                responder.send(pong.toString());
                return;
            }
            if ("clip_get".equals(type)) {
                String text = readClipboard();
                JSONObject clip = Protocol.message("clip");
                clip.put("id", msg.optString("id"));
                clip.put("text", text);
                responder.send(clip.toString());
                return;
            }
            if ("clip_set".equals(type) || "clip_set_paste".equals(type)) {
                String text = msg.optString("text", "");
                setClipboard(text);
                JSONObject ack = Protocol.message("ack");
                ack.put("id", msg.optString("id"));
                ack.put("ok", true);
                responder.send(ack.toString());
                return;
            }
            if ("clip_push".equals(type)) {
                setClipboard(msg.optString("text", ""));
                return;
            }
            if ("action".equals(type)) {
                String action = msg.optString("action");
                String arg = msg.optString("arg");
                boolean ok = true;
                try {
                    if ("open_url".equals(action)) openUrl(arg);
                    else if ("open_app".equals(action)) openApp(arg);
                    else ok = false;
                } catch (Exception e) {
                    ok = false;
                }
                JSONObject ack = Protocol.message("ack");
                ack.put("id", msg.optString("id"));
                ack.put("ok", ok);
                if (!ok) ack.put("error", Lang.t("无法执行动作", "Action failed"));
                responder.send(ack.toString());
                return;
            }
            if ("file_begin".equals(type)) {
                JSONObject ack = Protocol.message("ack");
                ack.put("id", msg.optString("id"));
                ack.put("ok", false);
                ack.put("error", Lang.t("BLE 不传输文件", "Files require Wi-Fi"));
                responder.send(ack.toString());
            }
        } catch (Exception e) {
            Log.w(TAG, "BLE message error", e);
        }
    }

    private void openUrl(String url) {
        Intent intent = new Intent(Intent.ACTION_VIEW, Uri.parse(url));
        intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        startActivity(intent);
    }

    private void openApp(String packageName) {
        Intent intent = getPackageManager().getLaunchIntentForPackage(packageName);
        if (intent == null) throw new IllegalArgumentException(Lang.t("未安装应用", "App not installed"));
        intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        startActivity(intent);
    }

    public String readClipboard() {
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

    public void setClipboard(String text) {
        String value = text == null ? "" : text;
        lastRemoteClipboard = value;
        lastSyncedClipboard = value;
        lastRemoteClipboardAt = System.currentTimeMillis();
        try {
            ClipboardManager manager = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
            if (manager != null) manager.setPrimaryClip(ClipData.newPlainText("TapIsle", value));
        } catch (Exception e) {
            Log.w(TAG, "set clipboard failed", e);
        }
    }

    public void setAutoClipboard(boolean enabled) {
        autoClipboard = enabled;
        Prefs.setAutoClipboard(this, enabled);
    }

    public boolean isAutoClipboard() {
        return autoClipboard;
    }

    private void acquireLocks() {
        try {
            PowerManager pm = (PowerManager) getSystemService(Context.POWER_SERVICE);
            if (pm != null) {
                wakeLock = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "TapIsle:connection");
                wakeLock.setReferenceCounted(false);
                wakeLock.acquire();
            }
        } catch (Exception e) {
            Log.w(TAG, "wake lock failed", e);
        }
        try {
            WifiManager wm = (WifiManager) getApplicationContext().getSystemService(Context.WIFI_SERVICE);
            if (wm != null) {
                wifiLock = wm.createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "TapIsle:wifi");
                wifiLock.setReferenceCounted(false);
                wifiLock.acquire();
            }
        } catch (Exception e) {
            Log.w(TAG, "wifi lock failed", e);
        }
    }

    private void bindToWifi() {
        try {
            connectivityManager = (ConnectivityManager) getSystemService(Context.CONNECTIVITY_SERVICE);
            if (connectivityManager == null) return;
            Network active = connectivityManager.getActiveNetwork();
            NetworkCapabilities caps = active == null ? null : connectivityManager.getNetworkCapabilities(active);
            if (caps != null && caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)) {
                boundWifi = active;
                Log.d(TAG, "active wifi detected");
            }
            NetworkRequest request = new NetworkRequest.Builder()
                    .addTransportType(NetworkCapabilities.TRANSPORT_WIFI)
                    .build();
            wifiCallback = new ConnectivityManager.NetworkCallback() {
                @Override
                public void onAvailable(Network network) {
                    try {
                        boundWifi = network;
                        Log.d(TAG, "wifi network available");
                        // Do not bindProcessToNetwork here: when Android swaps the
                        // WiFi Network object after backgrounding, existing sockets
                        // can be invalidated within seconds. The normal route table
                        // already sends LAN traffic over WiFi.
                        main.postDelayed(LinkService.this::ensureConnected, 700);
                    } catch (Exception e) {
                        Log.w(TAG, "wifi callback failed", e);
                    }
                }

                @Override
                public void onLost(Network network) {
                    if (network.equals(boundWifi)) {
                        boundWifi = null;
                        Log.w(TAG, "wifi network lost");
                    }
                }
            };
            connectivityManager.registerNetworkCallback(request, wifiCallback);
        } catch (Exception e) {
            Log.w(TAG, "wifi binding failed", e);
        }
    }

    private void unbindWifi() {
        try {
            if (wifiCallback != null && connectivityManager != null) {
                connectivityManager.unregisterNetworkCallback(wifiCallback);
            }
        } catch (Exception ignored) {
        }
        wifiCallback = null;
        connectivityManager = null;
        boundWifi = null;
    }

    private void releaseLocks() {
        try {
            if (wakeLock != null && wakeLock.isHeld()) wakeLock.release();
        } catch (Exception ignored) {
        }
        wakeLock = null;
        try {
            if (wifiLock != null && wifiLock.isHeld()) wifiLock.release();
        } catch (Exception ignored) {
        }
        wifiLock = null;
    }

    // A phone providing tethering may report cellular or no upstream network.
    // Only retry the saved local address on this path, never discover other hosts.
    private static boolean localIPv4(String host) {
        if (host == null) return false;
        String[] parts = host.split("[.]", -1);
        if (parts.length != 4) return false;
        for (String part : parts) {
            if (part.isEmpty() || part.length() > 3) return false;
            for (int i = 0; i < part.length(); i++)
                if (part.charAt(i) < '0' || part.charAt(i) > '9') return false;
            if (Integer.parseInt(part) > 255) return false;
        }
        int a = Integer.parseInt(parts[0]), b = Integer.parseInt(parts[1]);
        return a == 10 || (a == 172 && b >= 16 && b <= 31)
                || (a == 192 && b == 168) || (a == 169 && b == 254);
    }

    private boolean canRetry() {
        return hasWifiTransport() || (appVisible && localIPv4(host));
    }

    public synchronized void setAppVisible(boolean visible) {
        appVisible = visible;
        if (visible) ensureConnected();
    }

    private synchronized void closeIfCurrent(Socket expected) {
        if (expected != null && socket == expected) closeSocket();
    }

    public synchronized void ensureConnected() {
        if (!running || explicitStop || userStopped || !Prefs.autoReconnect(this)) return;
        if (isConnected()) {
            final Socket current = socket;
            final long before = snapshot;
            final int probe = ++probeVersion;
            // Start the deadline before queueing the write. A stale socket can block writes.
            main.postDelayed(() -> {
                if (probe == probeVersion && current == socket && snapshot == before
                        && System.currentTimeMillis() - Math.max(lastReceived, lastTransferProgress) >= 4500)
                    closeIfCurrent(current);
            }, 5000);
            sendExecutor.execute(() -> {
                if (current == null || current != socket) return;
                try { sendObject(Protocol.message("get_apps")); }
                catch (Exception e) { closeIfCurrent(current); }
            });
            return;
        }
        if (host == null || host.isEmpty() || !canRetry()) return;
        // A failed worker can still be unwinding when the activity returns.
        if (connectThread != null && connectThread.isAlive() && !STATE_ERROR.equals(state)) return;
        connect(host, port, "");
    }

    public void runPcKey(String id){
        if(!isConnected())return;
        try{
            JSONObject msg=Protocol.message("run_hotkey");
            msg.put("id",newId());
            msg.put("hotkeyId",id);
            sendAsync(msg,Lang.t("执行失败", "Could not run"));
        }catch(Exception ignored){}
    }

    public void syncClipboardNow() {
        if (!isConnected()) return;
        String text = readClipboard();
        if (text == null || text.isEmpty()) return;
        if (text.equals(lastSyncedClipboard)) return;
        sendAutoClipboard(text);
    }

    private void sendAutoClipboard(String text) {
        lastSyncedClipboard = text;
        try {
            JSONObject msg = Protocol.message("clip_set");
            msg.put("id", "auto-" + newId());
            msg.put("text", text);
            sendAsync(msg, Lang.t("剪贴板同步失败", "Clipboard sync failed"));
        } catch (Exception e) {
            Log.w(TAG, "auto clipboard send failed", e);
        }
    }

    private void registerClipboardWatcher() {
        try {
            clipboardWatcher = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
            if (clipboardWatcher != null) clipboardWatcher.addPrimaryClipChangedListener(clipboardListener);
        } catch (Exception e) {
            Log.w(TAG, "clipboard watcher unavailable", e);
        }
    }

    private void onLocalClipboardChanged() {
        // Automatic clipboard push was removed; manual text transfer is used instead.
    }

    private synchronized void closeSocket() {
        pointerEnabled = false;
        Socket s = socket;
        socket = null;
        input = null;
        output = null;
        try {
            if (s != null) s.close();
        } catch (Exception ignored) {
        }
    }

    private boolean hasWifiTransport() {
        try {
            ConnectivityManager cm = (ConnectivityManager) getSystemService(CONNECTIVITY_SERVICE);
            Network active = cm.getActiveNetwork();
            NetworkCapabilities caps = cm.getNetworkCapabilities(active);
            return caps != null && (caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)
                    || caps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET));
        } catch (Exception ignored) {
        }
        return false;
    }

    void refreshLanguage() {
        createChannel();
        synchronized (stateLock) {
            if (STATE_CONNECTED.equals(state))
                stateDetail = Lang.t("已连接 ", "Connected to ") + (serverName.length() > 0 ? serverName : host);
            else if (STATE_DISCONNECTED.equals(state))
                stateDetail = Lang.t("未连接", "Offline");
            updateNotification(notificationTitle(state), stateDetail);
        }
    }

    private void setState(String state, String detail) {
        synchronized (stateLock) {
            this.state = state;
            this.stateDetail = detail;
        }
        updateNotification(notificationTitle(state), detail);
        main.post(() -> {
            Listener l = listener;
            if (l != null) l.onState(state, detail, STATE_CONNECTED.equals(state));
        });
    }

    private String notificationTitle(String state) {
        if (STATE_CONNECTED.equals(state)) return Lang.t("TapIsle 已连接", "TapIsle connected");
        if (STATE_CONNECTING.equals(state) || STATE_RECONNECTING.equals(state)) return Lang.t("TapIsle 正在连接", "TapIsle connecting");
        if (STATE_ERROR.equals(state)) return Lang.t("TapIsle 暂未连接", "TapIsle waiting");
        return Lang.t("TapIsle 未连接", "TapIsle offline");
    }

    private void notifyPairingRequired(String message) {
        main.post(() -> {
            Listener l = listener;
            if (l != null) l.onPairingRequired(host, port, message);
            else toast(message);
        });
    }

    private void notifyFile(String name, long transferred, long total, boolean done, boolean failed, boolean receive) {
        Listener l = listener;
        if (l != null) l.onFileProgress(name, transferred, total, done, failed, receive);
    }

    private void toast(String message) {
        if (message == null) return;
        main.post(() -> {
            try {
                Toast.makeText(this, message, Toast.LENGTH_SHORT).show();
            } catch (Exception ignored) {
            }
            Listener l = listener;
            if (l != null) l.onToast(message);
        });
    }

    private void createChannel() {
        if (Build.VERSION.SDK_INT >= 26) {
            NotificationManager manager = (NotificationManager) getSystemService(Context.NOTIFICATION_SERVICE);
            if (manager != null && manager.getNotificationChannel(CHANNEL_ID) == null) {
                NotificationChannel channel = new NotificationChannel(CHANNEL_ID,
                        Lang.t("TapIsle 连接", "TapIsle connection"), NotificationManager.IMPORTANCE_LOW);
                channel.setDescription(Lang.t("保持与电脑的连接", "Stay connected to your PC"));
                channel.setShowBadge(false);
                manager.createNotificationChannel(channel);
            }
        }
    }

    private Notification buildNotification(String title, String text) {
        Intent open = new Intent(this, MainActivity.class);
        open.setFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP | Intent.FLAG_ACTIVITY_CLEAR_TOP);
        PendingIntent content = PendingIntent.getActivity(this, 1, open,
                PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        Intent disconnect = new Intent(this, LinkService.class).setAction(ACTION_DISCONNECT);
        PendingIntent disconnectPending = PendingIntent.getService(this, 2, disconnect,
                PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);

        Notification.Builder builder;
        if (Build.VERSION.SDK_INT >= 26) builder = new Notification.Builder(this, CHANNEL_ID);
        else builder = new Notification.Builder(this);
        builder.setSmallIcon(R.drawable.ic_stat_link)
                .setContentTitle(title)
                .setContentText(text)
                .setContentIntent(content)
                .setOngoing(true)
                .setOnlyAlertOnce(true)
                .addAction(android.R.drawable.ic_menu_close_clear_cancel, Lang.t("断开", "Disconnect"), disconnectPending);
        return builder.build();
    }

    private void updateNotification(String title, String text) {
        try {
            NotificationManager manager = (NotificationManager) getSystemService(Context.NOTIFICATION_SERVICE);
            if (manager != null) manager.notify(NOTIFICATION_ID, buildNotification(title, text));
        } catch (Exception ignored) {
        }
    }

    private static String newId() {
        return "m-" + Long.toHexString(System.nanoTime());
    }

    private static final class PairingException extends Exception {
        PairingException(String message) {
            super(message);
        }
    }

    private static final class DownloadSink {
        final Context context;
        final OutputStream stream;
        final Uri uri;
        final File file;
        final String displayPath;

        private DownloadSink(Context context, OutputStream stream, Uri uri, File file, String displayPath) {
            this.context = context;
            this.stream = stream;
            this.uri = uri;
            this.file = file;
            this.displayPath = displayPath;
        }

        static DownloadSink open(Context context, String name, String mime) throws IOException {
            if (Build.VERSION.SDK_INT >= 29) {
                ContentResolver resolver = context.getContentResolver();
                ContentValues values = new ContentValues();
                values.put(MediaStore.Downloads.DISPLAY_NAME, name);
                values.put(MediaStore.Downloads.MIME_TYPE, mime);
                values.put(MediaStore.Downloads.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS + "/TapIsle");
                values.put(MediaStore.Downloads.IS_PENDING, 1);
                Uri uri = resolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values);
                if (uri == null) throw new IOException(Lang.t("无法创建下载文件", "Cannot create download"));
                OutputStream stream = resolver.openOutputStream(uri);
                if (stream == null) {
                    resolver.delete(uri, null, null);
                    throw new IOException(Lang.t("无法写入下载文件", "Cannot write file"));
                }
                return new DownloadSink(context, new BufferedOutputStream(stream), uri, null,
                        Lang.t("下载/TapIsle/", "Downloads/TapIsle/") + name);
            }

            File dir = new File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS), "TapIsle");
            if (!dir.exists() && !dir.mkdirs()) {
                File ext = context.getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS);
                if (ext == null) ext = context.getFilesDir();
                dir = new File(ext, "TapIsle");
                if (!dir.exists() && !dir.mkdirs()) throw new IOException(Lang.t("无法创建下载目录", "Cannot create folder"));
            }
            File target = uniqueFile(dir, name);
            OutputStream stream = new BufferedOutputStream(new FileOutputStream(target));
            return new DownloadSink(context, stream, null, target, target.getAbsolutePath());
        }

        void finish() throws IOException {
            stream.flush();
            stream.close();
            if (uri != null) {
                ContentValues values = new ContentValues();
                values.put(MediaStore.Downloads.IS_PENDING, 0);
                context.getContentResolver().update(uri, values, null, null);
            }
        }

        void abort() {
            try {
                stream.close();
            } catch (Exception ignored) {
            }
            try {
                if (uri != null) {
                    context.getContentResolver().delete(uri, null, null);
                } else if (file != null && file.exists()) {
                    file.delete();
                }
            } catch (Exception ignored) {
            }
        }

        private static File uniqueFile(File dir, String name) {
            File target = new File(dir, name);
            if (!target.exists()) return target;
            String stem = name;
            String ext = "";
            int dot = name.lastIndexOf('.');
            if (dot > 0) {
                stem = name.substring(0, dot);
                ext = name.substring(dot);
            }
            for (int i = 2; i < 10000; i++) {
                target = new File(dir, stem + " (" + i + ")" + ext);
                if (!target.exists()) return target;
            }
            return new File(dir, System.currentTimeMillis() + ext);
        }
    }
}
