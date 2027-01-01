package aiusage.widget;

import android.content.Context;
import android.content.SharedPreferences;
import android.net.ConnectivityManager;
import android.net.LinkAddress;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.NetworkRequest;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import java.io.IOException;
import java.net.HttpURLConnection;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.security.GeneralSecurityException;
import java.security.SecureRandom;
import java.time.Instant;
import java.util.Base64;
import java.util.HashSet;
import java.util.Set;
import org.json.JSONException;
import org.json.JSONObject;

/**
 * The connection to the PC while the widget or the app is in use: straight over the Wi-Fi when both are on the same one,
 * and through ntfy.sh when not. It changes from one to the other by itself. Runs on the main thread, but for ask().
 */
final class Line {
    private static final long GREET = 5000, AGAIN = 30 * 60000;
    private static final Handler main = new Handler(Looper.getMainLooper());
    private static final Set<String> users = new HashSet<>();
    private static volatile Line line;
    static InetAddress inTests; // instead of the Wi-Fi address

    private final Context c;
    private final String key;
    private final ConnectivityManager web;
    private Network network, wifi;
    private Ears ears;
    private volatile Direct door;
    private boolean isOver;

    /** Who says whether it still needs the line: the app while it is open, or the service behind the widget. */
    static void use(Context c, String who, boolean isOn) {
        if (isOn) users.add(who); else users.remove(who);
        String key = users.isEmpty() ? null : Sync.key(c);
        Line old = line;
        if (old != null && !old.key.equals(key)) { line = null; old.end(); }
        if (key != null && line == null) line = new Line(c.getApplicationContext(), key);
    }

    static boolean isDirect() { Line l = line; Direct d = l == null ? null : l.door; return d != null && d.isOpen(); }

    /**
     * Hands the PC what the user tapped, and gives back the name under which it will say that it was done. Off the main thread.
     * A key for a service, or a sign-in, only goes straight to the PC, never through ntfy.sh.
     */
    static String ask(Context c, JSONObject ask) throws IOException {
        String id = name(ask);
        if (give(ask)) return id;
        if (ask.has("key") || ask.has("answer")) throw new IOException("direct");
        try { Sync.post(c, ask.toString()); } catch (GeneralSecurityException e) { throw new IOException(e); }
        return id;
    }

    static String name(JSONObject ask) throws IOException {
        byte[] id = new byte[9];
        new SecureRandom().nextBytes(id);
        try { return ask.put("id", Base64.getUrlEncoder().encodeToString(id)).put("at", Instant.now().toString()).getString("id"); } catch (JSONException e) { throw new IOException(e); }
    }

    /** Straight to the PC. False when it isn't on the line. */
    static boolean give(JSONObject ask) {
        Line l = line;
        Direct d = l == null ? null : l.door;
        return d != null && d.send(ask);
    }

    private Line(Context c, String key) {
        this.c = c;
        this.key = key;
        web = c.getSystemService(ConnectivityManager.class);
        web.registerDefaultNetworkCallback(any, main);
        web.registerNetworkCallback(new NetworkRequest.Builder().addTransportType(NetworkCapabilities.TRANSPORT_WIFI).addTransportType(NetworkCapabilities.TRANSPORT_ETHERNET).build(), near, main);
        if (inTests != null) open(inTests);
    }

    private void end() {
        isOver = true;
        web.unregisterNetworkCallback(any);
        web.unregisterNetworkCallback(near);
        quiet();
        shut();
    }

    private final ConnectivityManager.NetworkCallback any = new ConnectivityManager.NetworkCallback() {
        @Override public void onAvailable(Network n) { if (!n.equals(network)) { network = n; quiet(); listen(); } }
        @Override public void onLost(Network n) { if (n.equals(network)) { network = null; quiet(); } }
    };

    private final ConnectivityManager.NetworkCallback near = new ConnectivityManager.NetworkCallback() {
        @Override public void onAvailable(Network n) { see(n, web.getLinkProperties(n)); }
        @Override public void onLinkPropertiesChanged(Network n, LinkProperties p) { see(n, p); }
        @Override public void onLost(Network n) { if (n.equals(wifi)) { wifi = null; if (inTests == null) shut(); } }
        private void see(Network n, LinkProperties p) {
            if (p == null || inTests != null) return;
            for (LinkAddress a : p.getLinkAddresses())
                if (a.getAddress() instanceof Inet4Address && a.getAddress().isSiteLocalAddress()) { wifi = n; open(a.getAddress()); return; }
        }
    };

    // ---- straight ----

    private void open(InetAddress at) {
        if (isOver || door != null && door.at().equals(at)) return;
        shut();
        SharedPreferences kept = Sync.kept(c);
        Direct[] mine = new Direct[1];
        try {
            mine[0] = new Direct(key, Sync.phone(c), at, kept.getInt("port", 0), isOpen -> main.post(() -> { if (!isOver && door == mine[0]) turn(); }), json -> { if (Direct.isNews(json) && Sync.keep(c, json, key, true)) Sync.tell(c); });
        } catch (IOException e) { return; } // ntfy.sh it is
        door = mine[0];
        kept.edit().putInt("port", door.port()).apply();
        // The PC tries the last address by itself. It has to be told about a new one.
        main.postDelayed(() -> greet(mine[0]), where(mine[0]).equals(kept.getString("greeted", null)) ? GREET : 0);
    }

    private void shut() {
        Direct d = door;
        door = null;
        if (d != null) d.close();
    }

    /** The PC came, or went. */
    private void turn() {
        if (isDirect()) quiet(); else listen();
        Sync.tell(c);
    }

    private static String where(Direct d) { return d.at().getHostAddress() + ":" + d.port(); }

    /** Tells the PC where the door is, when it doesn't come by itself. It remembers that, so this is rare. */
    private void greet(Direct d) {
        if (isOver || door != d) return;
        main.removeCallbacksAndMessages(d);
        main.postAtTime(() -> greet(d), d, SystemClock.uptimeMillis() + AGAIN);
        String where = where(d);
        SharedPreferences kept = Sync.kept(c);
        long now = System.currentTimeMillis(), last = kept.getLong("greetedAt", 0);
        if (d.isOpen() || where.equals(kept.getString("greeted", null)) && now - last < AGAIN && now >= last) return;
        new Thread(() -> {
            try {
                ask(c, new JSONObject().put("do", "hello").put("phone", Sync.phone(c)).put("name", Build.MODEL).put("ip", d.at().getHostAddress()).put("port", d.port()));
                kept.edit().putString("greeted", where).putLong("greetedAt", now).apply();
            } catch (IOException | JSONException e) { main.postDelayed(() -> greet(d), 30000); }
        }).start();
    }

    // ---- through ntfy.sh ----

    private void listen() { if (!isOver && ears == null && network != null && !isDirect()) (ears = new Ears()).start(); }

    private void quiet() {
        if (ears != null) ears.end();
        ears = null;
    }

    private final class Ears extends Thread {
        private volatile boolean isDone;
        private volatile HttpURLConnection held;

        @Override public void run() {
            for (int wait = 2; !isDone; wait = Math.min(300, wait * 2)) {
                long from = System.nanoTime();
                try { Sync.listen(c, key, w -> { held = w; if (isDone) w.disconnect(); }, () -> Sync.tell(c)); }
                catch (IOException | GeneralSecurityException | RuntimeException e) { /* again, after a while */ }
                if (System.nanoTime() - from > 60_000_000_000L) wait = 2;
                try { if (!isDone) Thread.sleep(wait * 1000L); } catch (InterruptedException e) { return; }
            }
        }

        void end() {
            isDone = true;
            interrupt();
            HttpURLConnection w = held;
            if (w != null) new Thread(w::disconnect).start(); // not allowed on the main thread
        }
    }
}
