package local.webmonitor.tabletmodern;

import android.app.Activity;
import android.content.SharedPreferences;
import android.text.Editable;
import android.text.TextWatcher;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Matrix;
import android.net.nsd.NsdManager;
import android.net.nsd.NsdServiceInfo;
import android.net.wifi.WifiManager;
import android.os.Bundle;
import android.os.PowerManager;
import android.text.TextUtils;
import android.view.MotionEvent;
import android.view.SurfaceHolder;
import android.view.SurfaceView;
import android.view.View;
import android.view.ViewConfiguration;
import android.view.KeyEvent;
import android.view.Window;
import android.view.WindowManager;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.SeekBar;
import android.widget.TextView;

import java.net.InetAddress;
import java.util.Locale;
import java.util.concurrent.atomic.AtomicReference;

import org.json.JSONObject;

import okhttp3.Call;
import okhttp3.Callback;
import okhttp3.MediaType;
import okhttp3.OkHttpClient;
import okhttp3.Request;
import okhttp3.RequestBody;
import okhttp3.Response;
import okhttp3.WebSocket;
import okhttp3.WebSocketListener;
import okio.ByteString;

public final class MainActivity extends Activity {
    private static final String PREFS = "webmonitor";
    private static final String KEY_HOST = "host";
    private static final String KEY_ZOOM = "zoom";
    private static final String KEY_INPUT_MODE = "input_mode";
    private static final String KEY_TAP_TO_CLICK = "tap_to_click";
    private static final String KEY_MOUSE_SENSITIVITY = "mouse_sensitivity";
    private static final String KEY_FILL_MODE = "fill_mode";
    private static final String SERVICE_TYPE = "_web-monitor._tcp.";
    private static final float MIN_ZOOM = 1.0f;
    private static final float MAX_ZOOM = 4.0f;
    private static final float ZOOM_STEP = 0.25f;
    private static final float MIN_MOUSE_SENSITIVITY = 0.5f;
    private static final float MAX_MOUSE_SENSITIVITY = 4.0f;
    private static final int INPUT_MODE_TABLET = 0;
    private static final int INPUT_MODE_MOUSE = 1;

    private SurfaceView surface;
    private TextView status;
    private TextView zoomText;
    private TextView sensitivityText;
    private EditText hostEdit;
    private EditText hiddenInput;
    private View overlay;
    private View menuPanel;
    private SharedPreferences prefs;
    private Button inputModeButton;
    private Button menuButton;
    private Button rightClickButton;
    private Button fillModeButton;
    private CheckBox tapToClickCheck;
    private SeekBar sensitivitySeek;

    private final OkHttpClient http = new OkHttpClient.Builder().retryOnConnectionFailure(true).build();
    private WebSocket videoWs;
    private WebSocket inputWs;

    private final AtomicReference<byte[]> latestJpeg = new AtomicReference<>(null);
    private final byte[] inputBuf = new byte[6];
    private volatile double pendingMoveX;
    private volatile double pendingMoveY;
    private volatile boolean moveScheduled;
    private volatile long lastMoveSendMs;
    private volatile boolean renderRunning;
    private Thread renderThread;
    private Bitmap reuseBitmap;
    private volatile DrawState drawState = new DrawState(1f, 0f, 0f, 1, 1);
    private volatile boolean highQuality = false;
    private volatile float zoom = 1.0f;
    private volatile int inputMode = INPUT_MODE_TABLET;
    private volatile boolean tapToClick = true;
    private volatile float mouseSensitivity = 1.5f;
    private volatile boolean supportsAdvancedMouseInput;
    private volatile boolean supportsTextInput = true;
    private volatile double fallbackMouseX = 0.5;
    private volatile double fallbackMouseY = 0.5;
    private volatile boolean fillMode;

    private volatile String connectedHost;
    private volatile int lastTargetW;
    private volatile int lastTargetH;
    private float lastTouchViewX;
    private float lastTouchViewY;
    private long touchDownMs;
    private boolean touchMoved;
    private boolean touchDown;
    private boolean dragButtonHeld;
    private boolean multiTouchGestureActive;
    private boolean multiTouchMoved;
    private boolean suppressHiddenInputChange;
    private Runnable pendingDragRunnable;
    private long multiTouchStartMs;
    private float multiTouchStartX;
    private float multiTouchStartY;
    private int multiTouchMaxPointers;

    private PowerManager.WakeLock wakeLock;
    private WifiManager.MulticastLock multicastLock;
    private NsdManager nsd;
    private NsdManager.DiscoveryListener discoveryListener;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        requestWindowFeature(Window.FEATURE_NO_TITLE);
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_main);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_FULLSCREEN);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);

        surface = findViewById(R.id.surface);
        status = findViewById(R.id.status);
        zoomText = findViewById(R.id.zoom_text);
        sensitivityText = findViewById(R.id.sensitivity_text);
        hostEdit = findViewById(R.id.host);
        hiddenInput = findViewById(R.id.hidden_input);
        overlay = findViewById(R.id.overlay);
        menuPanel = findViewById(R.id.menu_panel);
        inputModeButton = findViewById(R.id.input_mode);
        menuButton = findViewById(R.id.menu_button);
        rightClickButton = findViewById(R.id.right_click);
        fillModeButton = findViewById(R.id.fill_mode);
        tapToClickCheck = findViewById(R.id.tap_to_click);
        sensitivitySeek = findViewById(R.id.sensitivity_seek);
        if (menuPanel != null) {
            menuPanel.setAlpha(0f);
            menuPanel.setTranslationX(dp(24));
            menuPanel.setVisibility(View.GONE);
        }

        surface.getHolder().addCallback(new SurfaceHolder.Callback() {
            @Override public void surfaceCreated(SurfaceHolder holder) {
                requestTargetSizeSoon();
            }

            @Override public void surfaceChanged(SurfaceHolder holder, int format, int width, int height) {
                requestTargetSizeSoon();
            }

            @Override public void surfaceDestroyed(SurfaceHolder holder) {
            }
        });

        prefs = getSharedPreferences(PREFS, MODE_PRIVATE);
        hostEdit.setText(prefs.getString(KEY_HOST, ""));
        setZoom(prefs.getFloat(KEY_ZOOM, 1.0f));
        setFillMode(prefs.getBoolean(KEY_FILL_MODE, false));
        setInputMode(prefs.getInt(KEY_INPUT_MODE, INPUT_MODE_TABLET));

        final Button connect = findViewById(R.id.connect);
        final Button disconnect = findViewById(R.id.disconnect);
        final Button zoomOut = findViewById(R.id.zoom_out);
        final Button zoomReset = findViewById(R.id.zoom_reset);
        final Button zoomIn = findViewById(R.id.zoom_in);

        connect.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                String host = hostEdit.getText().toString().trim();
                if (TextUtils.isEmpty(host)) return;
                prefs.edit().putString(KEY_HOST, host).apply();
                connectToHost(host);
            }
        });

        disconnect.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                disconnectAll();
            }
        });

        menuButton.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                setMenuOpen(menuPanel != null && menuPanel.getVisibility() != View.VISIBLE);
            }
        });

        inputModeButton.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                setInputMode(inputMode == INPUT_MODE_TABLET ? INPUT_MODE_MOUSE : INPUT_MODE_TABLET);
            }
        });

        zoomOut.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                setZoom(zoom - ZOOM_STEP);
            }
        });

        zoomReset.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                setZoom(1.0f);
                setFillMode(false);
            }
        });

        zoomIn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                setZoom(zoom + ZOOM_STEP);
            }
        });

        fillModeButton.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                setFillMode(!fillMode);
            }
        });

        rightClickButton.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                sendRightClick();
            }
        });

        tapToClickCheck.setChecked(prefs.getBoolean(KEY_TAP_TO_CLICK, true));
        setTapToClick(tapToClickCheck.isChecked(), false);
        tapToClickCheck.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                setTapToClick(tapToClickCheck.isChecked(), true);
            }
        });

        sensitivitySeek.setProgress(sensitivityToProgress(prefs.getFloat(KEY_MOUSE_SENSITIVITY, 1.5f)));
        setMouseSensitivity(progressToSensitivity(sensitivitySeek.getProgress()), false);
        sensitivitySeek.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar seekBar, int progress, boolean fromUser) {
                if (fromUser) {
                    setMouseSensitivity(progressToSensitivity(progress), true);
                }
            }

            @Override public void onStartTrackingTouch(SeekBar seekBar) {
            }

            @Override public void onStopTrackingTouch(SeekBar seekBar) {
            }
        });

        hiddenInput.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {
            }

            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {
            }

            @Override public void afterTextChanged(Editable s) {
                if (suppressHiddenInputChange) return;
                if (s == null || s.length() == 0) return;
                sendTextInput(s.toString());
                suppressHiddenInputChange = true;
                s.clear();
                suppressHiddenInputChange = false;
            }
        });

        hiddenInput.setOnKeyListener(new View.OnKeyListener() {
            @Override public boolean onKey(View v, int keyCode, KeyEvent event) {
                if (event.getAction() != KeyEvent.ACTION_DOWN) return false;
                if (keyCode == KeyEvent.KEYCODE_DEL) {
                    sendKeyInput("backspace");
                    return true;
                }
                if (keyCode == KeyEvent.KEYCODE_ENTER) {
                    sendKeyInput("enter");
                    return true;
                }
                return false;
            }
        });

        status.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                toggleOverlay();
            }
        });

        status.setOnLongClickListener(new View.OnLongClickListener() {
            @Override public boolean onLongClick(View v) {
                highQuality = !highQuality;
                reuseBitmap = null;
                setStatus(highQuality ? "HQ decode on" : "HQ decode off");
                return true;
            }
        });

        surface.setOnTouchListener(new View.OnTouchListener() {
            @Override public boolean onTouch(View v, MotionEvent e) {
                if (inputWs == null) return true;
                if (handleMultiTouchGesture(e)) return true;
                if (inputMode == INPUT_MODE_MOUSE) {
                    return handleMouseModeTouch(e);
                }
                int action = e.getActionMasked();
                float x = e.getX();
                float y = e.getY();
                DrawState ds = drawState;
                float imgX = (x - ds.dx) / ds.scale;
                float imgY = (y - ds.dy) / ds.scale;
                if (imgX < 0) imgX = 0;
                if (imgY < 0) imgY = 0;
                if (imgX > ds.iw - 1) imgX = ds.iw - 1;
                if (imgY > ds.ih - 1) imgY = ds.ih - 1;
                double xn = ds.iw <= 1 ? 0 : (imgX / (ds.iw - 1f));
                double yn = ds.ih <= 1 ? 0 : (imgY / (ds.ih - 1f));
                xn = clamp01(xn);
                yn = clamp01(yn);

                byte type;
                if (action == MotionEvent.ACTION_DOWN) type = 1;
                else if (action == MotionEvent.ACTION_MOVE) type = 0;
                else if (action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_CANCEL) type = 2;
                else return true;

                if (type == 0) {
                    sendMoveThrottled(xn, yn);
                } else {
                    sendInputBinary(type, xn, yn);
                }
                return true;
            }
        });

        PowerManager pm = (PowerManager) getSystemService(POWER_SERVICE);
        wakeLock = pm.newWakeLock(PowerManager.SCREEN_DIM_WAKE_LOCK, "WebMonitor:Wake");

        WifiManager wifi = (WifiManager) getApplicationContext().getSystemService(WIFI_SERVICE);
        if (wifi != null) {
            multicastLock = wifi.createMulticastLock("WebMonitor:MDNS");
            multicastLock.setReferenceCounted(false);
        }
        nsd = (NsdManager) getSystemService(NSD_SERVICE);
        applyImmersive();
    }

    @Override
    protected void onResume() {
        super.onResume();
        if (wakeLock != null && !wakeLock.isHeld()) wakeLock.acquire();
        if (multicastLock != null && !multicastLock.isHeld()) multicastLock.acquire();
        startDiscovery();
        applyImmersive();
    }

    @Override
    protected void onPause() {
        super.onPause();
        stopDiscovery();
        if (multicastLock != null && multicastLock.isHeld()) multicastLock.release();
        if (wakeLock != null && wakeLock.isHeld()) wakeLock.release();
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        stopDiscovery();
        disconnectAll();
    }

    private void startDiscovery() {
        if (nsd == null) return;
        if (discoveryListener != null) return;

        discoveryListener = new NsdManager.DiscoveryListener() {
            @Override public void onStartDiscoveryFailed(String serviceType, int errorCode) {}
            @Override public void onStopDiscoveryFailed(String serviceType, int errorCode) {}
            @Override public void onDiscoveryStarted(String serviceType) {}
            @Override public void onDiscoveryStopped(String serviceType) {}

            @Override public void onServiceFound(NsdServiceInfo serviceInfo) {
                if (serviceInfo == null) return;
                if (!SERVICE_TYPE.equals(serviceInfo.getServiceType())) return;

                nsd.resolveService(serviceInfo, new NsdManager.ResolveListener() {
                    @Override public void onResolveFailed(NsdServiceInfo serviceInfo, int errorCode) {}

                    @Override public void onServiceResolved(final NsdServiceInfo resolved) {
                        if (resolved == null) return;
                        final InetAddress host = resolved.getHost();
                        final int port = resolved.getPort();
                        if (host == null || port <= 0) return;

                        final String hostPort = host.getHostAddress() + ":" + port;
                        runOnUiThread(new Runnable() {
                            @Override public void run() {
                                if (TextUtils.isEmpty(hostEdit.getText().toString().trim())) {
                                    hostEdit.setText(hostPort);
                                }
                                setStatus("Found: " + hostPort);
                            }
                        });
                    }
                });
            }

            @Override public void onServiceLost(NsdServiceInfo serviceInfo) {}
        };

        try {
            nsd.discoverServices(SERVICE_TYPE, NsdManager.PROTOCOL_DNS_SD, discoveryListener);
        } catch (IllegalArgumentException ignored) {
        }
    }

    private void stopDiscovery() {
        if (nsd == null) return;
        if (discoveryListener == null) return;
        try {
            nsd.stopServiceDiscovery(discoveryListener);
        } catch (IllegalArgumentException ignored) {
        }
        discoveryListener = null;
    }

    private void connectToHost(String host) {
        disconnectAll();
        setStatus("Connecting…");

        connectedHost = host;
        supportsAdvancedMouseInput = false;
        supportsTextInput = true;
        fallbackMouseX = 0.5;
        fallbackMouseY = 0.5;
        requestTargetSizeSoon();
        probeServerCapabilities(host);

        String base = "ws://" + host;

        Request videoReq = new Request.Builder().url(base + "/ws/frames/raw").build();
        videoWs = http.newWebSocket(videoReq, new WebSocketListener() {
            @Override public void onOpen(WebSocket webSocket, Response response) {
                runOnUiThread(new Runnable() {
                    @Override public void run() {
                        setStatus("Video connected");
                        if (overlay != null) overlay.setVisibility(View.GONE);
                        setMenuOpen(false);
                        applyImmersive();
                    }
                });
                requestTargetSizeSoon();
                startRenderLoop();
            }

            @Override public void onMessage(WebSocket webSocket, ByteString bytes) {
                latestJpeg.set(bytes.toByteArray());
            }

            @Override public void onClosing(WebSocket webSocket, int code, String reason) {
                webSocket.close(code, reason);
            }

            @Override public void onClosed(WebSocket webSocket, int code, String reason) {
                runOnUiThread(new Runnable() {
                    @Override public void run() {
                        setStatus("Disconnected");
                    }
                });
                stopRenderLoop();
            }

            @Override public void onFailure(WebSocket webSocket, Throwable t, Response response) {
                runOnUiThread(new Runnable() {
                    @Override public void run() {
                        setStatus("Video error");
                    }
                });
                stopRenderLoop();
            }
        });

        Request inputReq = new Request.Builder().url(base + "/ws/input/raw").build();
        inputWs = http.newWebSocket(inputReq, new WebSocketListener() {});
    }

    private void disconnectAll() {
        stopRenderLoop();
        latestJpeg.set(null);
        moveScheduled = false;
        cancelPendingDrag();
        if (dragButtonHeld) {
            sendCommandBinary((byte)6);
            dragButtonHeld = false;
        }
        touchDown = false;
        multiTouchGestureActive = false;
        connectedHost = null;
        supportsAdvancedMouseInput = false;
        supportsTextInput = true;
        fallbackMouseX = 0.5;
        fallbackMouseY = 0.5;
        lastTargetW = 0;
        lastTargetH = 0;
        if (videoWs != null) {
            videoWs.cancel();
            videoWs = null;
        }
        if (inputWs != null) {
            inputWs.cancel();
            inputWs = null;
        }
        if (overlay != null) overlay.setVisibility(View.VISIBLE);
        setStatus("Idle");
    }

    private boolean handleMouseModeTouch(MotionEvent e) {
        int action = e.getActionMasked();
        float x = e.getX();
        float y = e.getY();

        if (action == MotionEvent.ACTION_DOWN) {
            touchDown = true;
            touchMoved = false;
            dragButtonHeld = false;
            touchDownMs = System.currentTimeMillis();
            lastTouchViewX = x;
            lastTouchViewY = y;
            scheduleDragStart();
            return true;
        }

        if (action == MotionEvent.ACTION_MOVE) {
            float dx = x - lastTouchViewX;
            float dy = y - lastTouchViewY;
            lastTouchViewX = x;
            lastTouchViewY = y;

            if (Math.abs(dx) >= 1f || Math.abs(dy) >= 1f) {
                touchMoved = true;
                if (!dragButtonHeld && (Math.abs(dx) >= 6f || Math.abs(dy) >= 6f)) {
                    cancelPendingDrag();
                }
                if (supportsAdvancedMouseInput) {
                    sendRelativeMove(dx, dy);
                } else {
                    sendFallbackRelativeMove(dx, dy);
                }
            }
            return true;
        }

        if (action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_CANCEL) {
            cancelPendingDrag();
            if (dragButtonHeld) {
                if (supportsAdvancedMouseInput) {
                    sendCommandBinary((byte)6);
                } else {
                    sendInputBinary((byte)2, fallbackMouseX, fallbackMouseY);
                }
            } else if (tapToClick && !touchMoved && action == MotionEvent.ACTION_UP &&
                    (System.currentTimeMillis() - touchDownMs) < ViewConfiguration.getTapTimeout() * 2L) {
                if (supportsAdvancedMouseInput) {
                    sendCommandBinary((byte)4);
                } else {
                    sendInputBinary((byte)1, fallbackMouseX, fallbackMouseY);
                    sendInputBinary((byte)2, fallbackMouseX, fallbackMouseY);
                }
            }
            touchDown = false;
            dragButtonHeld = false;
            return true;
        }

        return true;
    }

    private boolean handleMultiTouchGesture(MotionEvent e) {
        int action = e.getActionMasked();

        if (action == MotionEvent.ACTION_DOWN) {
            multiTouchGestureActive = false;
            multiTouchMoved = false;
            multiTouchMaxPointers = 1;
            multiTouchStartMs = 0L;
            multiTouchStartX = e.getX();
            multiTouchStartY = e.getY();
            return false;
        }

        if (action == MotionEvent.ACTION_POINTER_DOWN) {
            int count = e.getPointerCount();
            if (!multiTouchGestureActive && count >= 2) {
                multiTouchGestureActive = true;
                multiTouchMoved = false;
                multiTouchMaxPointers = count;
                multiTouchStartMs = System.currentTimeMillis();
                multiTouchStartX = averagePointerX(e);
                multiTouchStartY = averagePointerY(e);
            } else if (multiTouchGestureActive) {
                multiTouchMaxPointers = Math.max(multiTouchMaxPointers, count);
            }
            return true;
        }

        if (!multiTouchGestureActive) {
            return false;
        }

        if (action == MotionEvent.ACTION_MOVE) {
            multiTouchMaxPointers = Math.max(multiTouchMaxPointers, e.getPointerCount());
            float dx = averagePointerX(e) - multiTouchStartX;
            float dy = averagePointerY(e) - multiTouchStartY;
            float slop = ViewConfiguration.get(this).getScaledTouchSlop();
            if ((dx * dx) + (dy * dy) > (slop * slop)) {
                multiTouchMoved = true;
            }
            return true;
        }

        if (action == MotionEvent.ACTION_POINTER_UP) {
            multiTouchMaxPointers = Math.max(multiTouchMaxPointers, e.getPointerCount());
            return true;
        }

        if (action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_CANCEL) {
            boolean wasActive = multiTouchGestureActive;
            boolean moved = multiTouchMoved;
            int maxPointers = multiTouchMaxPointers;
            long elapsed = multiTouchStartMs <= 0 ? Long.MAX_VALUE : (System.currentTimeMillis() - multiTouchStartMs);

            multiTouchGestureActive = false;
            multiTouchMoved = false;
            multiTouchMaxPointers = 0;

            if (wasActive && !moved && elapsed <= ViewConfiguration.getTapTimeout() * 3L) {
                if (maxPointers >= 3) {
                    showSoftKeyboard();
                } else if (maxPointers >= 2) {
                    sendRightClick();
                }
            }

            return true;
        }

        return true;
    }

    private void scheduleDragStart() {
        cancelPendingDrag();
        pendingDragRunnable = new Runnable() {
            @Override public void run() {
                pendingDragRunnable = null;
                if (!touchDown || touchMoved || dragButtonHeld) return;
                dragButtonHeld = true;
                if (supportsAdvancedMouseInput) {
                    sendCommandBinary((byte)5);
                } else {
                    sendInputBinary((byte)1, fallbackMouseX, fallbackMouseY);
                }
            }
        };
        surface.postDelayed(pendingDragRunnable, ViewConfiguration.getLongPressTimeout());
    }

    private void cancelPendingDrag() {
        if (pendingDragRunnable != null) {
            surface.removeCallbacks(pendingDragRunnable);
            pendingDragRunnable = null;
        }
    }

    private void requestTargetSizeSoon() {
        final String host = connectedHost;
        if (host == null) return;
        surface.post(new Runnable() {
            @Override public void run() {
                String h = connectedHost;
                if (h == null) return;
                int w = surface.getWidth();
                int hh = surface.getHeight();
                if (w <= 0 || hh <= 0) return;
                if (w == lastTargetW && hh == lastTargetH) return;
                lastTargetW = w;
                lastTargetH = hh;
                postTargetSize(h, w, hh);
            }
        });
    }

    private void postTargetSize(String host, int width, int height) {
        String url = "http://" + host + "/api/target";
        String json = String.format(Locale.US, "{\"width\":%d,\"height\":%d}", width, height);
        RequestBody body = RequestBody.create(MediaType.parse("application/json; charset=utf-8"), json);
        Request req = new Request.Builder().url(url).post(body).build();
        http.newCall(req).enqueue(new Callback() {
            @Override public void onFailure(Call call, java.io.IOException e) {
            }

            @Override public void onResponse(Call call, Response response) throws java.io.IOException {
                response.close();
            }
        });
    }

    private void probeServerCapabilities(String host) {
        String url = "http://" + host + "/api/info";
        Request req = new Request.Builder().url(url).build();
        http.newCall(req).enqueue(new Callback() {
            @Override public void onFailure(Call call, java.io.IOException e) {
                supportsAdvancedMouseInput = false;
                supportsTextInput = true;
                runOnUiThread(new Runnable() {
                    @Override public void run() {
                        updateMouseControlsUi();
                    }
                });
            }

            @Override public void onResponse(Call call, Response response) throws java.io.IOException {
                try {
                    String body = response.body() != null ? response.body().string() : "";
                    JSONObject json = new JSONObject(body);
                    supportsAdvancedMouseInput = json.optBoolean("supportsRelativeInput", false);
                    supportsTextInput = json.optBoolean("supportsTextInput", true);
                    runOnUiThread(new Runnable() {
                        @Override public void run() {
                            updateMouseControlsUi();
                        }
                    });
                } catch (Exception ignored) {
                    supportsAdvancedMouseInput = false;
                    supportsTextInput = true;
                } finally {
                    response.close();
                }
            }
        });
    }

    private void startRenderLoop() {
        if (renderRunning) return;
        renderRunning = true;

        final SurfaceHolder holder = surface.getHolder();
        renderThread = new Thread(new Runnable() {
            @Override public void run() {
                BitmapFactory.Options opts = new BitmapFactory.Options();
                opts.inPreferredConfig = Bitmap.Config.RGB_565;
                opts.inDither = true;
                opts.inMutable = true;

                while (renderRunning) {
                    byte[] data = latestJpeg.getAndSet(null);
                    if (data == null) {
                        sleep(5);
                        continue;
                    }

                    try {
                        opts.inPreferredConfig = highQuality ? Bitmap.Config.ARGB_8888 : Bitmap.Config.RGB_565;
                        if (reuseBitmap != null) {
                            opts.inBitmap = reuseBitmap;
                        } else {
                            opts.inBitmap = null;
                        }
                        Bitmap bmp = BitmapFactory.decodeByteArray(data, 0, data.length, opts);
                        if (bmp == null) continue;
                        reuseBitmap = bmp;

                        Canvas c = holder.lockCanvas();
                        if (c != null) {
                            try {
                                c.drawColor(Color.BLACK);
                                drawFrame(c, bmp);
                            } finally {
                                holder.unlockCanvasAndPost(c);
                            }
                        }
                    } catch (IllegalArgumentException iae) {
                        reuseBitmap = null;
                    } catch (Throwable t) {
                        sleep(10);
                    }
                }
            }
        }, "render");
        renderThread.start();
    }

    private void stopRenderLoop() {
        renderRunning = false;
        if (renderThread != null) {
            try { renderThread.join(500); } catch (InterruptedException ignored) {}
            renderThread = null;
        }
        if (reuseBitmap != null) {
            reuseBitmap.recycle();
            reuseBitmap = null;
        }
    }

    private void drawFrame(Canvas c, Bitmap bmp) {
        float vw = c.getWidth();
        float vh = c.getHeight();
        float iw = bmp.getWidth();
        float ih = bmp.getHeight();
        float base = fillMode ? Math.max(vw / iw, vh / ih) : Math.min(vw / iw, vh / ih);
        float s = base * zoom;
        float dw = iw * s;
        float dh = ih * s;
        float dx = (vw - dw) * 0.5f;
        float dy = (vh - dh) * 0.5f;
        drawState = new DrawState(s, dx, dy, (int)iw, (int)ih);

        Matrix m = new Matrix();
        m.postScale(s, s);
        m.postTranslate(dx, dy);
        c.drawBitmap(bmp, m, null);
    }

    private void setStatus(String s) {
        status.setText(s);
    }

    private void setZoom(float newZoom) {
        if (newZoom < MIN_ZOOM) newZoom = MIN_ZOOM;
        if (newZoom > MAX_ZOOM) newZoom = MAX_ZOOM;
        zoom = newZoom;
        if (prefs != null) {
            prefs.edit().putFloat(KEY_ZOOM, zoom).apply();
        }
        if (zoomText != null) {
            zoomText.setText(String.format(Locale.US, "Zoom %.2fx", zoom));
        }
    }

    private void setFillMode(boolean enabled) {
        fillMode = enabled;
        if (prefs != null) {
            prefs.edit().putBoolean(KEY_FILL_MODE, fillMode).apply();
        }
        if (fillModeButton != null) {
            fillModeButton.setText(fillMode ? "Scale: Fill" : "Scale: Fit");
        }
    }

    private void setInputMode(int newMode) {
        inputMode = newMode == INPUT_MODE_MOUSE ? INPUT_MODE_MOUSE : INPUT_MODE_TABLET;
        if (prefs != null) {
            prefs.edit().putInt(KEY_INPUT_MODE, inputMode).apply();
        }
        if (inputModeButton != null) {
            inputModeButton.setText(inputMode == INPUT_MODE_MOUSE ? "Mode: Mouse" : "Mode: Tablet");
        }
        updateMouseControlsUi();
    }

    private void setTapToClick(boolean enabled, boolean persist) {
        tapToClick = enabled;
        if (tapToClickCheck != null && tapToClickCheck.isChecked() != enabled) {
            tapToClickCheck.setChecked(enabled);
        }
        if (persist && prefs != null) {
            prefs.edit().putBoolean(KEY_TAP_TO_CLICK, enabled).apply();
        }
    }

    private void setMouseSensitivity(float value, boolean persist) {
        if (value < MIN_MOUSE_SENSITIVITY) value = MIN_MOUSE_SENSITIVITY;
        if (value > MAX_MOUSE_SENSITIVITY) value = MAX_MOUSE_SENSITIVITY;
        mouseSensitivity = value;
        if (sensitivityText != null) {
            sensitivityText.setText(String.format(Locale.US, "Sensitivity %.2fx", mouseSensitivity));
        }
        int progress = sensitivityToProgress(mouseSensitivity);
        if (sensitivitySeek != null && sensitivitySeek.getProgress() != progress) {
            sensitivitySeek.setProgress(progress);
        }
        if (persist && prefs != null) {
            prefs.edit().putFloat(KEY_MOUSE_SENSITIVITY, mouseSensitivity).apply();
        }
    }

    private void setMenuOpen(boolean open) {
        if (menuPanel != null) {
            menuPanel.animate().cancel();
            if (open) {
                menuPanel.setVisibility(View.VISIBLE);
                menuPanel.setAlpha(0f);
                menuPanel.setTranslationX(dp(24));
                menuPanel.animate()
                        .alpha(1f)
                        .translationX(0f)
                        .setDuration(180)
                        .start();
            } else {
                menuPanel.animate()
                        .alpha(0f)
                        .translationX(dp(24))
                        .setDuration(160)
                        .withEndAction(new Runnable() {
                            @Override public void run() {
                                if (menuPanel != null) {
                                    menuPanel.setVisibility(View.GONE);
                                }
                            }
                        })
                        .start();
            }
        }
        if (menuButton != null) {
            menuButton.setText(open ? "×" : "☰");
        }
    }

    private void updateMouseControlsUi() {
        boolean mouse = inputMode == INPUT_MODE_MOUSE;
        if (tapToClickCheck != null) tapToClickCheck.setEnabled(mouse);
        if (sensitivitySeek != null) sensitivitySeek.setEnabled(mouse);
        if (rightClickButton != null) rightClickButton.setEnabled(mouse);
        if (sensitivityText != null) sensitivityText.setAlpha(mouse ? 1f : 0.5f);
    }

    private void sendMoveThrottled(double xn, double yn) {
        pendingMoveX = xn;
        pendingMoveY = yn;
        long now = System.currentTimeMillis();
        long since = now - lastMoveSendMs;
        if (since >= 8) {
            lastMoveSendMs = now;
            sendInputBinary((byte)0, xn, yn);
            return;
        }

        if (moveScheduled) return;
        moveScheduled = true;
        long delay = 8 - since;
        surface.postDelayed(new Runnable() {
            @Override public void run() {
                moveScheduled = false;
                if (inputWs == null) return;
                long t = System.currentTimeMillis();
                lastMoveSendMs = t;
                sendInputBinary((byte)0, pendingMoveX, pendingMoveY);
            }
        }, delay);
    }

    private void sendInputBinary(byte type, double xn, double yn) {
        if (inputWs == null) return;
        int x = (int) Math.round(clamp01(xn) * 65535.0);
        int y = (int) Math.round(clamp01(yn) * 65535.0);
        if (x < 0) x = 0;
        if (x > 65535) x = 65535;
        if (y < 0) y = 0;
        if (y > 65535) y = 65535;

        inputBuf[0] = type;
        inputBuf[1] = (byte) (x & 0xFF);
        inputBuf[2] = (byte) ((x >> 8) & 0xFF);
        inputBuf[3] = (byte) (y & 0xFF);
        inputBuf[4] = (byte) ((y >> 8) & 0xFF);
        inputBuf[5] = 0;

        inputWs.send(ByteString.of(inputBuf, 0, 6));
    }

    private void sendRelativeMove(float dx, float dy) {
        if (inputWs == null) return;
        int mx = Math.round(dx * mouseSensitivity);
        int my = Math.round(dy * mouseSensitivity);
        if (mx < Short.MIN_VALUE) mx = Short.MIN_VALUE;
        if (mx > Short.MAX_VALUE) mx = Short.MAX_VALUE;
        if (my < Short.MIN_VALUE) my = Short.MIN_VALUE;
        if (my > Short.MAX_VALUE) my = Short.MAX_VALUE;

        inputBuf[0] = 3;
        inputBuf[1] = (byte) (mx & 0xFF);
        inputBuf[2] = (byte) ((mx >> 8) & 0xFF);
        inputBuf[3] = (byte) (my & 0xFF);
        inputBuf[4] = (byte) ((my >> 8) & 0xFF);
        inputBuf[5] = 0;
        inputWs.send(ByteString.of(inputBuf, 0, 6));
    }

    private void sendFallbackRelativeMove(float dx, float dy) {
        float width = Math.max(1f, surface.getWidth());
        float height = Math.max(1f, surface.getHeight());
        fallbackMouseX += (dx * mouseSensitivity) / width;
        fallbackMouseY += (dy * mouseSensitivity) / height;
        fallbackMouseX = clamp01(fallbackMouseX);
        fallbackMouseY = clamp01(fallbackMouseY);
        sendInputBinary((byte)0, fallbackMouseX, fallbackMouseY);
    }

    private void sendCommandBinary(byte type) {
        if (inputWs == null) return;
        inputBuf[0] = type;
        inputBuf[1] = 0;
        inputBuf[2] = 0;
        inputBuf[3] = 0;
        inputBuf[4] = 0;
        inputBuf[5] = 0;
        inputWs.send(ByteString.of(inputBuf, 0, 6));
    }

    private void sendTextInput(String text) {
        String host = connectedHost;
        if (!supportsTextInput) return;
        if (host == null || text == null || text.length() == 0) return;
        String url = "http://" + host + "/api/input/text-plain";
        RequestBody body = RequestBody.create(MediaType.parse("text/plain; charset=utf-8"), text);
        Request req = new Request.Builder().url(url).post(body).build();
        http.newCall(req).enqueue(new Callback() {
            @Override public void onFailure(Call call, java.io.IOException e) {
                runOnUiThread(new Runnable() {
                    @Override public void run() {
                        setStatus("Text input failed");
                    }
                });
            }

            @Override public void onResponse(Call call, Response response) throws java.io.IOException {
                final boolean ok = response.isSuccessful();
                response.close();
                if (!ok) {
                    runOnUiThread(new Runnable() {
                        @Override public void run() {
                            setStatus("Text input not supported");
                        }
                    });
                }
            }
        });
    }

    private void sendKeyInput(String key) {
        String host = connectedHost;
        if (!supportsTextInput) return;
        if (host == null) return;
        String url = "http://" + host + "/api/input/key";
        String json = String.format(Locale.US, "{\"key\":\"%s\"}", key);
        RequestBody body = RequestBody.create(MediaType.parse("application/json; charset=utf-8"), json);
        Request req = new Request.Builder().url(url).post(body).build();
        http.newCall(req).enqueue(new Callback() {
            @Override public void onFailure(Call call, java.io.IOException e) {
                runOnUiThread(new Runnable() {
                    @Override public void run() {
                        setStatus("Key input failed");
                    }
                });
            }

            @Override public void onResponse(Call call, Response response) throws java.io.IOException {
                response.close();
            }
        });
    }

    private void sendRightClick() {
        if (supportsAdvancedMouseInput && inputWs != null) {
            sendCommandBinary((byte)7);
            return;
        }

        String host = connectedHost;
        if (host == null) return;
        String url = "http://" + host + "/api/input/rightclick";
        RequestBody body = RequestBody.create(MediaType.parse("application/json; charset=utf-8"), "{}");
        Request req = new Request.Builder().url(url).post(body).build();
        http.newCall(req).enqueue(new Callback() {
            @Override public void onFailure(Call call, java.io.IOException e) {
                runOnUiThread(new Runnable() {
                    @Override public void run() {
                        setStatus("Right click failed");
                    }
                });
            }

            @Override public void onResponse(Call call, Response response) throws java.io.IOException {
                final boolean ok = response.isSuccessful();
                response.close();
                if (!ok) {
                    runOnUiThread(new Runnable() {
                        @Override public void run() {
                            setStatus("Right click not supported");
                        }
                    });
                }
            }
        });
    }

    private void toggleOverlay() {
        if (overlay == null) return;
        overlay.setVisibility(overlay.getVisibility() == View.VISIBLE ? View.GONE : View.VISIBLE);
        applyImmersive();
    }

    private void applyImmersive() {
        final View decor = getWindow().getDecorView();
        decor.setSystemUiVisibility(
                View.SYSTEM_UI_FLAG_LAYOUT_STABLE
                        | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION
                        | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN
                        | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION
                        | View.SYSTEM_UI_FLAG_FULLSCREEN
                        | View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY);
    }

    private static final class DrawState {
        final float scale;
        final float dx;
        final float dy;
        final int iw;
        final int ih;
        DrawState(float scale, float dx, float dy, int iw, int ih) {
            this.scale = scale;
            this.dx = dx;
            this.dy = dy;
            this.iw = iw;
            this.ih = ih;
        }
    }

    private static void sleep(long ms) {
        try { Thread.sleep(ms); } catch (InterruptedException ignored) {}
    }

    private static double clamp01(double v) {
        if (v < 0) return 0;
        if (v > 1) return 1;
        return v;
    }

    private static int sensitivityToProgress(float sensitivity) {
        if (sensitivity < MIN_MOUSE_SENSITIVITY) sensitivity = MIN_MOUSE_SENSITIVITY;
        if (sensitivity > MAX_MOUSE_SENSITIVITY) sensitivity = MAX_MOUSE_SENSITIVITY;
        return Math.round((sensitivity - MIN_MOUSE_SENSITIVITY) * 10f);
    }

    private static float progressToSensitivity(int progress) {
        return MIN_MOUSE_SENSITIVITY + (progress / 10f);
    }

    private float dp(int value) {
        return value * getResources().getDisplayMetrics().density;
    }

    private void showSoftKeyboard() {
        if (hiddenInput == null) return;
        if (!supportsTextInput) return;
        suppressHiddenInputChange = true;
        hiddenInput.setText("");
        suppressHiddenInputChange = false;
        hiddenInput.setFocusable(true);
        hiddenInput.setFocusableInTouchMode(true);
        hiddenInput.requestFocus();
        hiddenInput.setSelection(hiddenInput.getText().length());
        InputMethodManager imm = (InputMethodManager) getSystemService(INPUT_METHOD_SERVICE);
        if (imm != null) {
            hiddenInput.post(new Runnable() {
                @Override public void run() {
                    hiddenInput.requestFocus();
                    imm.restartInput(hiddenInput);
                    imm.showSoftInput(hiddenInput, InputMethodManager.SHOW_IMPLICIT);
                }
            });
        }
    }

    private float averagePointerX(MotionEvent e) {
        float sum = 0f;
        int count = e.getPointerCount();
        for (int i = 0; i < count; i++) {
            sum += e.getX(i);
        }
        return count <= 0 ? 0f : (sum / count);
    }

    private float averagePointerY(MotionEvent e) {
        float sum = 0f;
        int count = e.getPointerCount();
        for (int i = 0; i < count; i++) {
            sum += e.getY(i);
        }
        return count <= 0 ? 0f : (sum / count);
    }
}

