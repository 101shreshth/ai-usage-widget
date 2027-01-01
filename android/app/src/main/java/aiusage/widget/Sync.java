package aiusage.widget;

import android.content.Context;
import android.content.SharedPreferences;
import java.io.BufferedReader;
import java.io.IOException;
import java.io.InputStreamReader;
import java.net.HttpURLConnection;
import java.io.OutputStream;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.util.UUID;
import java.util.function.Consumer;
import org.json.JSONException;
import org.json.JSONObject;

/** Keeps the key and the last figures, and fetches newer ones. */
final class Sync {
    static String relay = "https://ntfy.sh/"; // the tests use their own

    private Sync() { }

    static SharedPreferences kept(Context c) { return c.getSharedPreferences("figures", Context.MODE_PRIVATE); }

    static String key(Context c) { return kept(c).getString("key", null); }

    static void connect(Context c, String key) {
        if (!key.equals(key(c))) kept(c).edit().clear().putString("key", key).putLong("toldAt", System.currentTimeMillis()).commit();
    }

    /** A name for this phone, so that the PC can tell it from another one. */
    static synchronized String phone(Context c) {
        String id = kept(c).getString("phone", null);
        if (id == null) kept(c).edit().putString("phone", id = UUID.randomUUID().toString().replace("-", "").substring(0, 16)).commit();
        return id;
    }

    /** The widget, the notifications and the page take what has just been kept. */
    static void tell(Context c) {
        Widget.drawAll(c, false);
        Live.news();
        MainActivity.news();
    }

    /** Leaves what the phone asks for on ntfy.sh, where the PC hears it at once, or when it is next on. */
    static void post(Context c, String json) throws IOException, GeneralSecurityException {
        String key = key(c);
        if (key == null) throw new IOException("no PC");
        HttpURLConnection web = (HttpURLConnection) new URL(relay + Seal.topic(key, "asks-topic")).openConnection();
        try {
            web.setConnectTimeout(10000);
            web.setReadTimeout(10000);
            web.setRequestMethod("POST");
            web.setDoOutput(true);
            web.setRequestProperty("Content-Type", "text/plain");
            web.setRequestProperty("Firebase", "no"); // only the PC asks for it, so it needs to go nowhere else
            try (OutputStream to = web.getOutputStream()) { to.write(Seal.close(json, key).getBytes(StandardCharsets.US_ASCII)); }
            if (web.getResponseCode() != 200) throw new IOException("status");
        } finally { web.disconnect(); }
    }

    static Figures last(Context c) {
        String json = kept(c).getString("last", null);
        try { return json == null ? null : new Figures(json); } catch (JSONException e) { return null; }
    }

    /** Looks once. Call it off the main thread. False when there was no answer; the last figures stay either way. */
    static boolean fetch(Context c) {
        String key = key(c);
        if (key == null) return true;
        HttpURLConnection web = null;
        try {
            web = open(key, "/json?poll=1&since=latest", 10000);
            read(c, web, key, () -> { });
            return true;
        } catch (IOException | GeneralSecurityException e) {
            return false;
        } finally {
            if (web != null) web.disconnect();
        }
    }

    /** Stays connected and takes what the PC sends as it comes. Ends with the connection, which "held" can cut. */
    static void listen(Context c, String key, Consumer<HttpURLConnection> held, Runnable changed) throws IOException, GeneralSecurityException {
        HttpURLConnection web = open(key, "/json?since=latest", 150000); // ntfy.sh sends a sign of life more often than that
        try {
            held.accept(web);
            read(c, web, key, changed);
        } finally { web.disconnect(); }
    }

    private static HttpURLConnection open(String key, String what, int patience) throws IOException, GeneralSecurityException {
        HttpURLConnection web = (HttpURLConnection) new URL(relay + Seal.topic(key) + what).openConnection();
        web.setConnectTimeout(10000);
        web.setReadTimeout(patience);
        web.setUseCaches(false);
        web.setRequestProperty("Accept-Encoding", "identity"); // squeezed, the lines could wait for each other
        return web;
    }

    private static void read(Context c, HttpURLConnection web, String key, Runnable changed) throws IOException {
        if (web.getResponseCode() != 200) throw new IOException("status");
        try (BufferedReader lines = new BufferedReader(new InputStreamReader(web.getInputStream(), StandardCharsets.UTF_8))) {
            for (String line; (line = lines.readLine()) != null; ) if (take(c, line, key)) changed.run();
        }
    }

    /** One line from ntfy.sh. True when it held newer figures. */
    private static boolean take(Context c, String line, String key) {
        try {
            JSONObject m = new JSONObject(line);
            if (!"message".equals(m.optString("event"))) return false;
            return keep(c, Seal.open(m.getString("message"), key), key, false);
        } catch (JSONException | GeneralSecurityException | IOException e) {
            return false; // Anyone could send to the address, but only the PC has the key. What doesn't open isn't from the PC.
        }
    }

    /** True when these are newer than the last. Over the line itself the order is certain, also when the PC's clock was set back. */
    static boolean keep(Context c, String json, String key, boolean isDirect) {
        Figures fresh, old;
        synchronized (Sync.class) {
            try { fresh = new Figures(json); } catch (JSONException e) { return false; }
            old = last(c);
            if (fresh.version != 1 || !isDirect && old != null && fresh.at <= old.at || !key.equals(key(c))) return false;
            kept(c).edit().putString("last", json).commit();
        }
        Notes.news(c, old, fresh);
        return true;
    }
}
