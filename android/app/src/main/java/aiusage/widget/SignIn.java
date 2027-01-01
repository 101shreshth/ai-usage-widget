package aiusage.widget;

import android.content.Context;
import android.net.Uri;
import java.io.BufferedReader;
import java.io.IOException;
import java.io.InputStreamReader;
import java.net.InetAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.net.SocketTimeoutException;
import java.nio.charset.StandardCharsets;
import org.json.JSONException;
import org.json.JSONObject;

/**
 * Signs in to Higgsfield, whose page brings its answer back to the device it was opened on. The PC makes the address and keeps
 * the sign-in. The phone only shows the page in its browser, and hands the answer to the PC, straight over the Wi-Fi. The
 * answer alone is of no use to anyone, as the PC keeps the other half. See Higgsfield.cs.
 */
final class SignIn extends Thread {
    private static final int LASTS = 10 * 60000;
    private static volatile SignIn now;
    /** The name under which the PC says how it went, or "!" and why it didn't get that far. The page reads it. */
    static volatile String result;

    private final Context c;
    private final ServerSocket door;
    private final String service;
    private final long until = System.currentTimeMillis() + LASTS;
    private volatile String state;

    /** Opens the place where the browser brings the answer, and returns its number. Only this phone can reach it. */
    static synchronized int start(Context c, String service) throws IOException {
        stopNow();
        result = null;
        now = new SignIn(c.getApplicationContext(), service);
        now.start();
        Live.start(c); // the app is behind the browser meanwhile, and has to keep the line
        return now.door.getLocalPort();
    }

    static synchronized void stopNow() {
        SignIn old = now;
        now = null;
        if (old != null) try { old.door.close(); } catch (IOException e) { /* closed */ }
    }

    static boolean isOn() { return now != null; }

    /** Whether this is Higgsfield's page for the sign-in that waits. No other address is opened. */
    static boolean isPage(Uri u) {
        SignIn s = now;
        String host = u.getHost(), given = s == null || !u.isHierarchical() ? null : u.getQueryParameter("state");
        if (given == null || !"https".equals(u.getScheme()) || host == null || !host.equals("higgsfield.ai") && !host.endsWith(".higgsfield.ai")) return false;
        s.state = given;
        return true;
    }

    private SignIn(Context c, String service) throws IOException {
        this.c = c;
        this.service = service;
        door = new ServerSocket(0, 5, InetAddress.getByAddress(new byte[] { 127, 0, 0, 1 }));
    }

    @Override public void run() {
        try (ServerSocket d = door) {
            while (now == this) {
                long left = until - System.currentTimeMillis();
                if (left <= 0) throw new SocketTimeoutException();
                d.setSoTimeout((int) left);
                try (Socket browser = d.accept()) {
                    browser.setSoTimeout(5000);
                    if (take(browser)) break;
                } catch (SocketTimeoutException e) { /* one that said nothing, or the time is over */ }
            }
        } catch (IOException e) { if (now == this) result = "!The sign-in took too long. Try again."; }
        if (now == this) now = null;
        Live.news(); // it may rest again
        MainActivity.news();
    }

    /** True when the answer came, good or bad. Another app could knock here too, so only the one with the right state counts. */
    private boolean take(Socket browser) throws IOException {
        String first = new BufferedReader(new InputStreamReader(browser.getInputStream(), StandardCharsets.US_ASCII), 8192).readLine();
        String[] parts = first == null || first.length() > 8000 ? new String[0] : first.split(" ");
        Uri u = parts.length < 2 || !parts[1].startsWith("/callback?") ? null : Uri.parse("http://127.0.0.1" + parts[1]);
        boolean isOurs = u != null && state != null && state.equals(u.getQueryParameter("state"));
        String code = isOurs ? u.getQueryParameter("code") : null;
        String wrong = code == null ? "The sign-in was cancelled." : null;
        if (code != null) try {
            JSONObject o = new JSONObject().put("do", "sign-in").put("state", state).put("answer", code);
            if (service != null) o.put("service", service);
            result = Line.ask(c, o);
        } catch (IOException | JSONException e) { wrong = "Your PC wasn’t on the line any more. Connect this phone to the same Wi-Fi and try again."; }
        if (isOurs && wrong != null) result = "!" + wrong;
        String say = wrong == null ? "You are signed in. Your PC does the rest." : isOurs ? wrong : "Nothing to see here.";
        byte[] page = ("<!doctype html><meta charset=utf-8><meta name=viewport content=\"width=device-width\"><title>AI Usage</title><body style=\"font:17px system-ui;margin:15vh auto;max-width:28em;padding:0 1em\"><h1 style=\"font-size:21px\">AI Usage</h1><p>" + say
            + (isOurs ? "<p><a style=\"display:inline-block;padding:12px 18px;border-radius:12px;background:#111;color:#fff;text-decoration:none\" href=\"aiusage://connect/\">Back to the app</a>" : "")).getBytes(StandardCharsets.UTF_8);
        browser.getOutputStream().write(("HTTP/1.1 " + (isOurs ? "200 OK" : "404 Not Found") + "\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: " + page.length + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n").getBytes(StandardCharsets.US_ASCII));
        browser.getOutputStream().write(page);
        return isOurs;
    }
}
