package aiusage.widget;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.app.NotificationManager;
import android.appwidget.AppWidgetManager;
import android.content.ActivityNotFoundException;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.Settings;
import android.view.WindowInsets;
import android.webkit.JavascriptInterface;
import android.webkit.RenderProcessGoneDetail;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import java.io.ByteArrayInputStream;
import java.io.IOException;
import java.security.GeneralSecurityException;
import org.json.JSONException;
import org.json.JSONObject;

/** Shows the phone page from a copy inside the app, and takes the key from the page in the browser. */
public final class MainActivity extends Activity {
    /** Android keeps this address for files inside apps. Nothing is loaded from it over the internet. */
    static final String HOST = "appassets.androidplatform.net";
    private static final String SITE = "https://101shreshth.github.io/ai-usage-widget/phone/";
    private static volatile MainActivity open;
    static volatile boolean isOpen;
    private FrameLayout frame;
    private WebView page; // null when this phone can't show it: see plain
    private boolean wasGone, isReady; // ready: the page has run
    private boolean isNew; // just connected, and the widget, which is what the user came for, is not offered yet
    private String part; // what was tapped on the widget, until the page shows it: a service, or nothing for the top
    private volatile String problem; // what went wrong with an update

    @Override protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        frame = new FrameLayout(this);
        frame.setOnApplyWindowInsetsListener((v, in) -> {
            if (Build.VERSION.SDK_INT >= 30) {
                android.graphics.Insets i = in.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
                v.setPadding(i.left, i.top, i.right, i.bottom);
                return WindowInsets.CONSUMED;
            }
            v.setPadding(in.getSystemWindowInsetLeft(), in.getSystemWindowInsetTop(), in.getSystemWindowInsetRight(), in.getSystemWindowInsetBottom());
            return in.consumeSystemWindowInsets();
        });
        setContentView(frame);
        show();
        if (saved == null) take(getIntent());
    }

    private void show() {
        frame.removeAllViews();
        isReady = false;
        try {
            page = new WebView(this);
            page.setBackgroundColor(0);
            page.getSettings().setJavaScriptEnabled(true); // only the app's own script: see Client
            page.getSettings().setDomStorageEnabled(true);
            page.getSettings().setAllowFileAccess(false);
            page.getSettings().setAllowContentAccess(false);
            page.addJavascriptInterface(new Bridge(), "app"); // safe, as no other page is ever shown in here
            page.setWebViewClient(new Client());
            frame.addView(page);
            page.loadUrl("https://" + HOST + "/index.html");
        } catch (RuntimeException | LinkageError e) { // Android's WebView is switched off, missing, or being updated
            page = null;
            plain();
        }
    }

    /** What the app can do without the page. The widget and the notifications don't need it. */
    private void plain() {
        if (page != null) page.destroy();
        page = null;
        frame.removeAllViews();
        LinearLayout all = new LinearLayout(this);
        all.setOrientation(LinearLayout.VERTICAL);
        int gap = Math.round(20 * getResources().getDisplayMetrics().density);
        all.setPadding(gap, gap, gap, gap);
        line(all, "AI usage", 24, R.color.ink);
        line(all, Sync.key(this) == null ? "To connect, point your phone’s camera at the code on your PC." : "Connected to your PC.", 16, R.color.ink);
        button(all, Widget.ids(this).length > 0 ? null : "Add the widget", this::addWidget);
        button(all, Notes.isOn(this) ? "Turn notifications off" : "Show tasks on the lock screen", () -> turnNotes(!Notes.isOn(this)));
        line(all, "The full page with all figures needs a newer Android System WebView. Update it and Chrome in the Play Store, then open this app again.", 16, R.color.soft);
        button(all, "Update it", () -> {
            try { startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse("market://details?id=com.google.android.webview"))); } catch (ActivityNotFoundException e) { /* no Play Store */ }
        });
        ScrollView down = new ScrollView(this);
        down.addView(all);
        frame.addView(down);
    }

    private void line(LinearLayout to, String text, int size, int color) {
        TextView t = new TextView(this);
        t.setText(text);
        t.setTextSize(size);
        t.setTextColor(getColor(color));
        t.setPadding(0, 0, 0, Math.round(12 * getResources().getDisplayMetrics().density));
        to.addView(t);
    }

    private void button(LinearLayout to, String text, Runnable click) {
        if (text == null) return;
        Button b = new Button(this);
        b.setText(text);
        b.setAllCaps(false);
        b.setOnClickListener(v -> click.run());
        to.addView(b);
    }

    private void tell(String script) { if (page != null) page.evaluateJavascript(script, null); else plain(); }

    /** Back from the Play Store, perhaps with a page that works. */
    @Override protected void onRestart() {
        super.onRestart();
        if (page == null) show();
    }

    @Override protected void onNewIntent(Intent i) {
        super.onNewIntent(i);
        take(i);
    }

    @Override protected void onResume() {
        super.onResume();
        open = this;
        isOpen = true;
        Line.use(this, "app", true);
        refresh();
        Live.start(this);
        news();
        showPart();
        frame.post(this::offerWidget);
    }

    private void showPart() {
        if (!isReady || part == null) return;
        tell("window.reveal && reveal(" + JSONObject.quote(part) + ")");
        part = null;
    }

    @Override protected void onPause() {
        isOpen = false;
        open = null;
        Line.use(this, "app", false);
        super.onPause();
    }

    /** From the settings back to the figures. */
    @Override public void onBackPressed() { if (page != null && page.canGoBack()) page.goBack(); else super.onBackPressed(); }

    /** The page takes what has come since. Called from any thread. */
    static void news() {
        MainActivity a = open;
        if (a != null) a.runOnUiThread(() -> { if (open == a) a.tell("window.news && news()"); });
    }

    @Override protected void onDestroy() {
        if (asked != null) asked.dismiss();
        if (page != null) page.destroy();
        super.onDestroy();
    }

    private AlertDialog asked;

    /** "Show as a widget" on the page in the browser opens aiusage://connect/ and the key. */
    private void take(Intent i) {
        Uri u = i == null ? null : i.getData();
        if (u == null || !"aiusage".equals(u.getScheme())) return;
        if ("show".equals(u.getHost())) part = u.getLastPathSegment() == null ? "" : u.getLastPathSegment();
        if (!"connect".equals(u.getHost())) return;
        String key = u.getLastPathSegment(), old = Sync.key(this);
        if (!Seal.isKey(key)) return;
        if (asked != null) asked.dismiss(); // the link was opened again
        asked = null;
        if (key.equals(old)) return;
        if (old == null) { use(key); return; }
        // Any website could open this address, so it never replaces a PC without asking.
        asked = new AlertDialog.Builder(this).setTitle("Show another PC?").setMessage("This phone already shows the figures of a PC. Replace them with those of the code you just opened?")
            .setPositiveButton("Replace", (d, w) -> use(key)).setNegativeButton("Cancel", null).show();
    }

    private void use(String key) {
        Sync.connect(this, key);
        if (isOpen) Line.use(this, "app", true);
        refresh();
        Live.start(this);
        news();
        isNew = Widget.ids(this).length == 0;
        frame.post(this::offerWidget);
    }

    private void offerWidget() {
        if (!isNew || !isOpen) return; // not on the screen, such as when the phone was locked meanwhile: once it is back
        isNew = false;
        addWidget();
    }

    private void refresh() {
        new Thread(() -> { Sync.fetch(getApplicationContext()); Sync.tell(getApplicationContext()); Updates.look(getApplicationContext()); }).start();
    }

    /** What the page may ask the app for. The key stays out of the page. */
    private final class Bridge {
        /** The last figures, as the PC sent them. */
        @JavascriptInterface public String last() { return Sync.kept(MainActivity.this).getString("last", null); }

        @JavascriptInterface public String state() {
            Context c = MainActivity.this;
            try {
                return new JSONObject().put("hasKey", Sync.key(c) != null).put("isDirect", Line.isDirect()).put("isPlaced", Widget.ids(c).length > 0).put("hasNotes", Notes.isOn(c))
                    .put("signedIn", SignIn.result).put("version", Updates.version(c)).put("newer", Updates.ready(c)).put("problem", problem).put("connect", SITE + "#open").toString();
            } catch (JSONException e) { return "{}"; }
        }

        /** Gives back the name of what was asked for, or "!" and why it couldn't be sent. */
        @JavascriptInterface public String ask(String json) {
            try {
                JSONObject ask = new JSONObject(json);
                String id = Line.name(ask);
                if (Line.give(ask)) return id;
                if (ask.has("key")) return "!wifi";
                new Thread(() -> {
                    try { Sync.post(getApplicationContext(), ask.toString()); }
                    catch (IOException | GeneralSecurityException e) { runOnUiThread(() -> tell("window.failed && failed('" + id + "')")); }
                }).start();
                return id;
            } catch (IOException | JSONException e) { return "!"; }
        }

        /** Gets ready to sign in to Higgsfield. Gives back the number that the PC needs for it, or 0. */
        @JavascriptInterface public int signIn(String service) {
            try { return SignIn.start(MainActivity.this, service.isEmpty() ? null : service); } catch (IOException e) { return 0; }
        }

        /** Shows Higgsfield's page in the browser. False when there is none, or when it is another page. */
        @JavascriptInterface public boolean visit(String address) {
            Uri u = Uri.parse(address);
            if (!SignIn.isPage(u)) return false;
            try { startActivity(new Intent(Intent.ACTION_VIEW, u).addCategory(Intent.CATEGORY_BROWSABLE)); return true; } catch (ActivityNotFoundException e) { return false; }
        }

        @JavascriptInterface public void look() { refresh(); }

        @JavascriptInterface public void add() { runOnUiThread(MainActivity.this::addWidget); }

        @JavascriptInterface public void notes(boolean isOn) { runOnUiThread(() -> turnNotes(isOn)); }

        @JavascriptInterface public void update() { runOnUiThread(MainActivity.this::update); }
    }

    private void turnNotes(boolean isOn) {
        Notes.turn(this, isOn);
        if (isOn && !getSystemService(NotificationManager.class).areNotificationsEnabled()) {
            // Android asks once or twice. After a no, only its settings help.
            if (Build.VERSION.SDK_INT >= 33 && (!Sync.kept(this).getBoolean("asked", false) || shouldShowRequestPermissionRationale(Manifest.permission.POST_NOTIFICATIONS))) {
                Sync.kept(this).edit().putBoolean("asked", true).apply();
                requestPermissions(new String[] { Manifest.permission.POST_NOTIFICATIONS }, 1);
            } else startActivity(new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, getPackageName()));
        }
        ready();
    }

    @Override public void onRequestPermissionsResult(int code, String[] what, int[] answers) { ready(); }

    private void ready() {
        if (Notes.isOn(this)) { SyncJob.start(this); Live.start(this); Live.news(); } else if (!Live.isWanted(this)) Live.stop(this); else Live.news();
        news();
    }

    /** Android wants the user to allow this once. After that, updates come by themselves. */
    private void update() {
        if (!getPackageManager().canRequestPackageInstalls()) {
            startActivity(new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:" + getPackageName())));
            return;
        }
        problem = null;
        new Thread(() -> {
            try { Updates.install(getApplicationContext()); } catch (IOException | RuntimeException e) { problem = "The update didn’t work. Try again later."; news(); }
        }).start();
    }

    private void addWidget() {
        AppWidgetManager m = getSystemService(AppWidgetManager.class);
        try {
            if (m.isRequestPinAppWidgetSupported() && m.requestPinAppWidget(new ComponentName(this, Widget.class), null, null)) return;
        } catch (IllegalStateException e) { isNew = true; return; } // it has just left the screen
        new AlertDialog.Builder(this).setTitle("Add the widget").setMessage("Touch and hold an empty place on your home screen, tap Widgets, and choose AI Usage.").setPositiveButton("OK", null).show();
    }

    private final class Client extends WebViewClient {
        /** An old WebView can't read the page's script, and would show an empty page. */
        @Override public void onPageFinished(WebView v, String url) {
            v.evaluateJavascript("!!window.news && !!document.getElementById('main').firstChild", ok -> { if (v != page) return; isReady = "true".equals(ok); if (isReady) showPart(); else plain(); });
        }

        /** Android may take the page's memory back. Without this, it closes the whole app. */
        @Override public boolean onRenderProcessGone(WebView v, RenderProcessGoneDetail d) {
            if (v != page) return true;
            if (wasGone) { plain(); return true; }
            wasGone = true;
            page = null;
            frame.removeAllViews();
            v.destroy();
            show();
            return true;
        }

        @Override public WebResourceResponse shouldInterceptRequest(WebView v, WebResourceRequest r) {
            Uri u = r.getUrl();
            String name = u.getLastPathSegment();
            if (HOST.equals(u.getHost()) && name != null && name.matches("[a-z0-9-]+\\.[a-z]+"))
                try { return new WebResourceResponse(type(name), "utf-8", getAssets().open(name)); } catch (IOException e) { /* not one of ours */ }
            return new WebResourceResponse("text/plain", "utf-8", 404, "Not found", null, new ByteArrayInputStream(new byte[0]));
        }

        @Override public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest r) {
            Uri u = r.getUrl();
            if (HOST.equals(u.getHost())) return false;
            if ("https".equals(u.getScheme()) && r.hasGesture()) try { startActivity(new Intent(Intent.ACTION_VIEW, u)); } catch (ActivityNotFoundException e) { /* no browser */ }
            return true;
        }
    }

    static String type(String name) {
        return name.endsWith(".html") ? "text/html" : name.endsWith(".css") ? "text/css" : name.endsWith(".js") ? "text/javascript" : name.endsWith(".png") ? "image/png" : "application/json";
    }
}
