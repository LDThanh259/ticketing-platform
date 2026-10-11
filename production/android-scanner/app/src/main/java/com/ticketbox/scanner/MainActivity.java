package com.ticketbox.scanner;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.net.Uri;
import android.os.Bundle;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.webkit.CookieManager;
import android.webkit.PermissionRequest;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

public final class MainActivity extends Activity {
    private static final int CAMERA_PERMISSION_REQUEST = 40;
    private static final String PREFS = "scanner";
    private static final String SERVER_KEY = "server_origin";
    private static final String CAMERA = PermissionRequest.RESOURCE_VIDEO_CAPTURE;

    private WebView webView;
    private TextView loadError;
    private String serverOrigin = "";
    private PermissionRequest pendingCameraRequest;

    @Override
    protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().setStatusBarColor(Color.rgb(10, 42, 33));
        getWindow().setNavigationBarColor(Color.rgb(13, 15, 16));

        serverOrigin = getPreferences(MODE_PRIVATE).getString(SERVER_KEY, "");
        buildView();
        if (serverOrigin.isEmpty()) {
            showServerDialog(true);
        } else {
            loadScanner();
        }
    }

    private void buildView() {
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(Color.rgb(13, 15, 16));
        root.setOnApplyWindowInsetsListener((view, insets) -> {
            view.setPadding(0, insets.getSystemWindowInsetTop(), 0, insets.getSystemWindowInsetBottom());
            return insets.consumeSystemWindowInsets();
        });

        LinearLayout toolbar = new LinearLayout(this);
        toolbar.setGravity(Gravity.CENTER_VERTICAL);
        toolbar.setPadding(dp(16), 0, dp(12), 0);
        toolbar.setBackgroundColor(Color.rgb(10, 42, 33));

        TextView title = new TextView(this);
        title.setText("Ticketbox Scanner");
        title.setTextColor(Color.WHITE);
        title.setTextSize(18);
        title.setTypeface(null, android.graphics.Typeface.BOLD);
        toolbar.addView(title, new LinearLayout.LayoutParams(0, dp(56), 1));

        Button serverButton = new Button(this);
        serverButton.setText("Địa chỉ");
        serverButton.setAllCaps(false);
        serverButton.setMinHeight(dp(48));
        serverButton.setOnClickListener(view -> showServerDialog(false));
        toolbar.addView(serverButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, dp(56)));
        root.addView(toolbar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(56)));

        FrameLayout content = new FrameLayout(this);
        webView = new WebView(this);
        webView.setBackgroundColor(Color.rgb(13, 15, 16));

        WebSettings settings = webView.getSettings();
        settings.setJavaScriptEnabled(true);
        settings.setDomStorageEnabled(true);
        settings.setMediaPlaybackRequiresUserGesture(false);
        settings.setAllowFileAccess(false);
        settings.setAllowContentAccess(false);
        settings.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);

        CookieManager cookies = CookieManager.getInstance();
        cookies.setAcceptCookie(true);

        webView.setWebViewClient(new WebViewClient() {
            @Override
            public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                Uri url = request.getUrl();
                if (!"https".equalsIgnoreCase(url.getScheme()) && !isConfiguredLocalHttpHost(url)) {
                    Toast.makeText(MainActivity.this, "Chỉ mở HTTPS hoặc địa chỉ local đã cấu hình.", Toast.LENGTH_SHORT).show();
                    return true;
                }
                return false;
            }

            @Override
            public void onPageFinished(WebView view, String url) {
                loadError.setVisibility(View.GONE);
            }

            @Override
            public void onReceivedError(WebView view, WebResourceRequest request, WebResourceError error) {
                if (request.isForMainFrame()) {
                    loadError.setText("Không kết nối được máy chủ. Kiểm tra địa chỉ hoặc mạng rồi chạm để thử lại.");
                    loadError.setVisibility(View.VISIBLE);
                }
            }
        });

        webView.setWebChromeClient(new WebChromeClient() {
            @Override
            public void onPermissionRequest(PermissionRequest request) {
                runOnUiThread(() -> handleWebPermission(request));
            }

            @Override
            public void onPermissionRequestCanceled(PermissionRequest request) {
                if (pendingCameraRequest == request) pendingCameraRequest = null;
            }
        });

        content.addView(webView, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        loadError = new TextView(this);
        loadError.setGravity(Gravity.CENTER);
        loadError.setTextColor(Color.WHITE);
        loadError.setTextSize(16);
        loadError.setPadding(dp(28), dp(24), dp(28), dp(24));
        loadError.setBackgroundColor(Color.rgb(13, 15, 16));
        loadError.setVisibility(View.GONE);
        loadError.setOnClickListener(view -> loadScanner());
        content.addView(loadError, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        root.addView(content, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1));
        setContentView(root);
    }

    private void handleWebPermission(PermissionRequest request) {
        boolean asksOnlyForCamera = request.getResources().length == 1 && CAMERA.equals(request.getResources()[0]);
        if (!asksOnlyForCamera || !isServerOrigin(request.getOrigin())) {
            request.deny();
            return;
        }
        if (checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) {
            request.grant(new String[]{CAMERA});
            return;
        }
        pendingCameraRequest = request;
        requestPermissions(new String[]{Manifest.permission.CAMERA}, CAMERA_PERMISSION_REQUEST);
    }

    @Override
    public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] grantResults) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != CAMERA_PERMISSION_REQUEST) return;

        PermissionRequest request = pendingCameraRequest;
        pendingCameraRequest = null;
        if (request == null) return;
        if (grantResults.length > 0
                && grantResults[0] == PackageManager.PERMISSION_GRANTED
                && isServerOrigin(request.getOrigin())) {
            request.grant(new String[]{CAMERA});
        } else {
            request.deny();
        }
    }

    private boolean isServerOrigin(Uri origin) {
        Uri configured = Uri.parse(serverOrigin);
        return configured.getScheme() != null
                && configured.getScheme().equalsIgnoreCase(origin.getScheme())
                && configured.getHost() != null
                && configured.getHost().equalsIgnoreCase(origin.getHost())
                && configured.getPort() == origin.getPort();
    }

    private boolean isConfiguredLocalHttpHost(Uri url) {
        Uri configured = Uri.parse(serverOrigin);
        String configuredHost = configured.getHost();
        return "http".equalsIgnoreCase(configured.getScheme())
                && "http".equalsIgnoreCase(url.getScheme())
                && configuredHost != null
                && configuredHost.equalsIgnoreCase(url.getHost());
    }

    private void showServerDialog(boolean firstRun) {
        EditText input = new EditText(this);
        input.setSingleLine(true);
        input.setInputType(android.text.InputType.TYPE_CLASS_TEXT | android.text.InputType.TYPE_TEXT_VARIATION_URI);
        input.setHint("https://... hoặc http://localhost:3000");
        input.setText(serverOrigin);
        input.setSelection(input.length());
        input.setPadding(dp(12), dp(12), dp(12), dp(12));

        AlertDialog dialog = new AlertDialog.Builder(this)
                .setTitle("Kết nối hệ thống")
                .setMessage("Nhập địa chỉ HTTPS của Ticketbox. Khi chạy local, dùng http://localhost:3000 cùng adb reverse.")
                .setView(input)
                .setPositiveButton("Kết nối", null)
                .setNegativeButton(firstRun ? "Thoát" : "Hủy", (d, which) -> {
                    if (firstRun && serverOrigin.isEmpty()) finish();
                })
                .create();

        dialog.setOnShowListener(ignored -> dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(view -> {
            String origin = normalizeServerOrigin(input.getText().toString());
            if (origin == null) {
                input.setError("Dùng địa chỉ HTTPS hoặc HTTP localhost, không kèm đường dẫn.");
                return;
            }
            serverOrigin = origin;
            getPreferences(MODE_PRIVATE).edit().putString(SERVER_KEY, origin).apply();
            dialog.dismiss();
            loadScanner();
        }));
        dialog.setCancelable(!firstRun);
        dialog.show();
    }

    private String normalizeServerOrigin(String value) {
        Uri uri = Uri.parse(value.trim());
        String scheme = uri.getScheme();
        String host = uri.getHost();
        boolean https = "https".equalsIgnoreCase(scheme);
        boolean localHttp = "http".equalsIgnoreCase(scheme)
                && host != null
                && ("localhost".equalsIgnoreCase(host) || "127.0.0.1".equals(host));
        if ((!https && !localHttp)
                || host == null
                || uri.getUserInfo() != null
                || (uri.getPath() != null && !uri.getPath().isEmpty() && !"/".equals(uri.getPath()))
                || uri.getQuery() != null
                || uri.getFragment() != null) {
            return null;
        }
        return scheme.toLowerCase(java.util.Locale.ROOT) + "://" + uri.getEncodedAuthority();
    }

    private void loadScanner() {
        if (webView == null || serverOrigin.isEmpty()) return;
        loadError.setText("Đang mở hệ thống…");
        loadError.setVisibility(View.VISIBLE);
        webView.loadUrl(serverOrigin + "/scanner");
    }

    private int dp(int value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }

    @Override
    public void onBackPressed() {
        if (webView != null && webView.canGoBack()) {
            webView.goBack();
        } else {
            super.onBackPressed();
        }
    }

    @Override
    protected void onDestroy() {
        pendingCameraRequest = null;
        if (webView != null) {
            webView.stopLoading();
            webView.destroy();
        }
        super.onDestroy();
    }
}
