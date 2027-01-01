package aiusage.widget;

import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageInstaller;
import android.content.pm.PackageManager;
import android.os.Build;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

/**
 * Gets new versions of this app from the project's releases on GitHub, as the widget on the PC does. Android only takes one
 * that is signed with the same key as this one. Once the user has allowed it, that happens by itself.
 */
public final class Updates extends BroadcastReceiver {
    private static final String FILE = "AiUsage-Android.apk", FROM = "https://github.com/101shreshth/ai-usage-widget/releases/download/";
    private static final long EVERY = 20 * 3600000L, LARGEST = 50 << 20;
    static String site = "https://api.github.com/repos/101shreshth/ai-usage-widget/releases/latest", from = FROM; // the tests use their own

    static String version(Context c) {
        try { return c.getPackageManager().getPackageInfo(c.getPackageName(), 0).versionName; } catch (PackageManager.NameNotFoundException e) { return "0"; }
    }

    /** A newer version, when one was seen. */
    static String ready(Context c) {
        String v = Sync.kept(c).getString("newest", null);
        return v != null && isNewer(v, version(c)) ? v : null;
    }

    static boolean isNewer(String a, String b) {
        String[] x = a.split("\\."), y = b.split("\\.");
        try {
            for (int i = 0; i < 3; i++) {
                int p = i < x.length ? Integer.parseInt(x[i]) : 0, q = i < y.length ? Integer.parseInt(y[i]) : 0;
                if (p != q) return p > q;
            }
        } catch (NumberFormatException e) { /* not a version */ }
        return false;
    }

    /** Looks once a day, and installs what it finds when the user has allowed that. Off the main thread. */
    static void look(Context c) {
        if (isDue(c, "lookedAt")) find(c);
        // Android closes an app that is updated, so never while the user looks at it.
        if (ready(c) == null || MainActivity.isOpen || Build.VERSION.SDK_INT < 31 || !c.getPackageManager().canRequestPackageInstalls() || !isDue(c, "triedAt")) return;
        try { install(c); } catch (IOException | RuntimeException e) { /* tomorrow again, and the app offers it */ }
    }

    private static boolean isDue(Context c, String what) {
        long now = System.currentTimeMillis(), last = Sync.kept(c).getLong(what, 0);
        if (now - last < EVERY && now >= last) return false;
        Sync.kept(c).edit().putLong(what, now).commit();
        return true;
    }

    private static void find(Context c) {
        try {
            JSONObject r = new JSONObject(new String(get(site, 1 << 20), StandardCharsets.UTF_8));
            JSONArray files = r.getJSONArray("assets");
            for (int i = 0; i < files.length(); i++) {
                JSONObject f = files.getJSONObject(i);
                String url = f.optString("browser_download_url"), sum = f.optString("digest"), v = r.getString("tag_name").replaceFirst("^v", "");
                if (!FILE.equals(f.optString("name")) || !url.startsWith(from) || !sum.startsWith("sha256:") || !isNewer(v, version(c))) continue;
                Sync.kept(c).edit().putString("newest", v).putString("newestUrl", url).putString("newestSum", sum.substring(7)).commit();
            }
        } catch (IOException | JSONException e) { /* tomorrow again */ }
    }

    /** Downloads it, checks it and hands it to Android. Off the main thread. */
    static void install(Context c) throws IOException {
        String url = Sync.kept(c).getString("newestUrl", ""), sum = Sync.kept(c).getString("newestSum", "");
        if (ready(c) == null || !url.startsWith(from)) throw new IOException("nothing newer");
        byte[] app = get(url, LARGEST);
        try {
            StringBuilder s = new StringBuilder();
            for (byte b : MessageDigest.getInstance("SHA-256").digest(app)) s.append(String.format("%02x", b));
            if (!s.toString().equalsIgnoreCase(sum)) throw new IOException("not what GitHub published");
        } catch (NoSuchAlgorithmException e) { throw new IOException(e); }
        PackageInstaller all = c.getPackageManager().getPackageInstaller();
        PackageInstaller.SessionParams p = new PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL);
        p.setAppPackageName(c.getPackageName());
        if (Build.VERSION.SDK_INT >= 31) p.setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED);
        int id = all.createSession(p);
        try (PackageInstaller.Session one = all.openSession(id)) {
            try (OutputStream to = one.openWrite("app", 0, app.length)) { to.write(app); one.fsync(to); }
            one.commit(PendingIntent.getBroadcast(c, 2, new Intent(c, Updates.class), PendingIntent.FLAG_UPDATE_CURRENT | (Build.VERSION.SDK_INT >= 31 ? PendingIntent.FLAG_MUTABLE : 0)).getIntentSender());
        }
    }

    /** Android asks the user when it wants a yes. That only works while the app is open; otherwise the page offers it again. */
    @Override public void onReceive(Context c, Intent i) {
        if (i.getIntExtra(PackageInstaller.EXTRA_STATUS, 0) != PackageInstaller.STATUS_PENDING_USER_ACTION) return;
        Intent ask = i.getParcelableExtra(Intent.EXTRA_INTENT);
        if (ask != null && MainActivity.isOpen) c.startActivity(ask.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
    }

    private static byte[] get(String url, long most) throws IOException {
        HttpURLConnection web = (HttpURLConnection) new URL(url).openConnection();
        web.setConnectTimeout(10000);
        web.setReadTimeout(30000);
        web.setRequestProperty("User-Agent", "ai-usage-widget");
        try {
            if (web.getResponseCode() != 200) throw new IOException("status");
            ByteArrayOutputStream all = new ByteArrayOutputStream();
            try (InputStream in = web.getInputStream()) {
                byte[] part = new byte[1 << 16];
                for (int n; (n = in.read(part)) > 0; ) { all.write(part, 0, n); if (all.size() > most) throw new IOException("too large"); }
            }
            return all.toByteArray();
        } finally { web.disconnect(); }
    }
}
