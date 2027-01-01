package aiusage.widget;

import static aiusage.widget.WidgetTest.until;
import static org.junit.Assert.*;
import static org.robolectric.Shadows.shadowOf;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.appwidget.AppWidgetManager;
import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.view.View;
import android.view.ViewGroup;
import android.widget.FrameLayout;
import java.io.ByteArrayOutputStream;
import java.io.DataInputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.InetAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.time.Instant;
import java.util.Arrays;
import java.util.Base64;
import java.util.List;
import java.util.Map;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.CopyOnWriteArrayList;
import javax.crypto.Cipher;
import javax.crypto.spec.GCMParameterSpec;
import javax.crypto.spec.SecretKeySpec;
import org.json.JSONArray;
import org.json.JSONObject;
import org.junit.After;
import org.junit.Before;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.RuntimeEnvironment;
import org.robolectric.annotation.Config;

/** The line straight to the PC, what the phone asks for, the notifications, and the updates. */
@RunWith(RobolectricTestRunner.class)
@Config(sdk = { 26, 30, 33, 35 })
public final class LineTest {
    private final Context c = RuntimeEnvironment.getApplication();
    private final List<String> posts = new CopyOnWriteArrayList<>();
    private final Map<String, byte[]> files = new ConcurrentHashMap<>();
    private ServerSocket web;
    private String key;
    private JSONObject figures;

    @Before public void start() throws Exception {
        try (InputStream in = getClass().getResourceAsStream("/sample.txt")) {
            String[] parts = new String(in.readAllBytes(), StandardCharsets.US_ASCII).trim().split(" ");
            key = parts[0];
            figures = new JSONObject(Seal.open(parts[1], key)).put("at", Instant.now().toString());
        }
        web = new ServerSocket(0, 0, InetAddress.getLoopbackAddress());
        new Thread(() -> { while (!web.isClosed()) try (Socket x = web.accept()) { reply(x); } catch (IOException e) { /* closed, or the next one */ } }).start();
        Sync.relay = address() + "/";
        Sync.connect(c, key);
    }

    @After public void stop() throws IOException {
        Line.use(c, "test", false);
        Line.inTests = null;
        web.close();
    }

    private void reply(Socket x) throws IOException {
        DataInputStream in = new DataInputStream(x.getInputStream());
        StringBuilder head = new StringBuilder();
        while (head.indexOf("\r\n\r\n") < 0) head.append((char) in.readUnsignedByte());
        String[] first = head.toString().split(" ");
        byte[] file = files.get(first[1]);
        if (first[0].equals("POST")) {
            byte[] body = new byte[Integer.parseInt(head.toString().split("(?i)content-length: ")[1].split("\r")[0])];
            in.readFully(body);
            posts.add(first[1] + " " + new String(body, StandardCharsets.US_ASCII));
            file = new byte[] { '{', '}' };
        }
        x.getOutputStream().write(("HTTP/1.1 " + (file == null ? 404 : 200) + " X\r\nContent-Length: " + (file == null ? 0 : file.length) + "\r\nConnection: close\r\n\r\n").getBytes(StandardCharsets.US_ASCII));
        if (file != null) x.getOutputStream().write(file);
        x.getOutputStream().flush();
    }

    private String address() { return "http://127.0.0.1:" + web.getLocalPort(); }

    /** The PC, as in PhoneLine.cs. */
    private static final class Pc implements AutoCloseable {
        final Socket wire;
        private final DataInputStream in;
        private final SecretKeySpec mine, its;
        private long sent, read;

        Pc(int port, String key) throws Exception {
            wire = new Socket(InetAddress.getLoopbackAddress(), port);
            wire.setSoTimeout(4000);
            in = new DataInputStream(wire.getInputStream());
            byte[] my = new byte[16], phone = new byte[20];
            new java.security.SecureRandom().nextBytes(my);
            wire.getOutputStream().write(ByteBuffer.allocate(20).put("AIU1".getBytes(StandardCharsets.US_ASCII)).put(my).array());
            in.readFully(phone);
            byte[] both = ByteBuffer.allocate(32).put(phone, 4, 16).put(my).array();
            mine = half(key, "pc to phone ", both);
            its = half(key, "phone to pc ", both);
        }

        private static SecretKeySpec half(String key, String use, byte[] both) throws Exception {
            byte[] u = use.getBytes(StandardCharsets.US_ASCII);
            return new SecretKeySpec(Seal.derive(key, ByteBuffer.allocate(u.length + 32).put(u).put(both).array(), 32), "AES");
        }

        private static byte[] run(int mode, SecretKeySpec k, long n, byte[] b) throws Exception {
            Cipher aes = Cipher.getInstance("AES/GCM/NoPadding");
            aes.init(mode, k, new GCMParameterSpec(128, ByteBuffer.allocate(12).putInt(0).putLong(n).array()));
            return aes.doFinal(b);
        }

        byte[] seal(String s) throws Exception { byte[] b = run(Cipher.ENCRYPT_MODE, mine, sent++, Seal.squeeze(s)); return ByteBuffer.allocate(4 + b.length).putInt(b.length).put(b).array(); }

        void say(String s) throws Exception { wire.getOutputStream().write(seal(s)); }

        String hear() throws Exception { byte[] b = new byte[in.readInt()]; in.readFully(b); return Seal.unsqueeze(run(Cipher.DECRYPT_MODE, its, read++, b)); }

        @Override public void close() throws IOException { wire.close(); }
    }

    private int open() {
        Line.inTests = InetAddress.getLoopbackAddress();
        Line.use(c, "test", true);
        return Sync.kept(c).getInt("port", 0);
    }

    private static JSONObject openAsk(String key, String post) throws Exception {
        byte[] all = Base64.getDecoder().decode(post.split(" ")[1]);
        Cipher aes = Cipher.getInstance("AES/GCM/NoPadding");
        aes.init(Cipher.DECRYPT_MODE, new SecretKeySpec(Seal.derive(key, "asks", 32), "AES"), new GCMParameterSpec(128, all, 0, 12));
        return new JSONObject(Seal.unsqueeze(aes.doFinal(all, 12, all.length - 12)));
    }

    @Test public void tellsThePcWhereItsDoorIsAndTakesWhatItBrings() throws Exception {
        int port = open();
        assertTrue("says where it is", until(() -> posts.size() == 1));
        assertTrue(posts.get(0).startsWith("/" + Seal.topic(key, "asks-topic") + " "));
        JSONObject hello = openAsk(key, posts.get(0));
        assertEquals("hello", hello.getString("do"));
        assertEquals("127.0.0.1", hello.getString("ip"));
        assertEquals(port, hello.getInt("port"));
        try (Pc pc = new Pc(port, key)) {
            assertEquals(Sync.phone(c), new JSONObject(pc.hear()).getString("phone"));
            assertFalse("nothing is open before the PC has proved itself", Line.isDirect());
            pc.say(figures.toString());
            assertTrue(until(() -> Line.isDirect() && Sync.last(c) != null));
            pc.say("{\"ping\":1}");
            assertEquals("{\"ping\":1}", pc.hear());
            String id = Line.ask(c, new JSONObject().put("do", "add").put("code", "elevenlabs").put("key", "not-a-real-key"));
            JSONObject got = new JSONObject(pc.hear());
            assertEquals(id, got.getString("id"));
            assertEquals("not-a-real-key", got.getString("key"));
            assertEquals("nothing of it went through ntfy.sh", 1, posts.size());
        }
        assertTrue("sees that the PC is gone", until(() -> !Line.isDirect()));
        try { Line.ask(c, new JSONObject().put("do", "add").put("key", "not-a-real-key")); fail("a key never goes through ntfy.sh"); } catch (IOException e) { assertEquals("direct", e.getMessage()); }
        Line.ask(c, new JSONObject().put("do", "refresh"));
        assertEquals(2, posts.size());
        Line.use(c, "test", false);
        Line.use(c, "test", true);
        assertEquals("the same door the next time", port, Sync.kept(c).getInt("port", 0));
    }

    @Test public void lets_nobody_else_in() throws Exception {
        int port = open();
        String hi = null;
        try (Pc thief = new Pc(port, "AAAAAAAAAAAAAAAAAAAAAA")) {
            try { hi = thief.hear(); } catch (java.security.GeneralSecurityException e) { /* can't read even the first word */ }
            thief.say(figures.toString());
            assertEquals("the door shuts", -1, thief.wire.getInputStream().read());
        }
        assertNull(hi);
        try (Pc pc = new Pc(port, key)) {
            pc.hear();
            byte[] once = pc.seal(figures.toString());
            pc.wire.getOutputStream().write(once);
            assertTrue(until(Line::isDirect));
            pc.wire.getOutputStream().write(once);
            assertTrue("the same message a second time ends it", until(() -> !Line.isDirect()));
        }
        try (Socket s = new Socket(InetAddress.getLoopbackAddress(), port)) {
            s.getOutputStream().write("GET / HTTP/1.1\r\nHost: x\r\n\r\n".getBytes(StandardCharsets.US_ASCII));
            s.setSoTimeout(4000);
            int n = 0;
            while (s.getInputStream().read() >= 0) n++;
            assertTrue("tells a browser nothing", n <= 20);
        } catch (IOException e) { /* or just hangs up */ }
        assertFalse(Line.isDirect());
    }

    @Test public void theNewestDoesNotWaitForTheClock() throws Exception {
        assertTrue(Sync.keep(c, figures.toString(), key, true));
        String earlier = new JSONObject(figures.toString()).put("at", Instant.now().minusSeconds(3600).toString()).toString();
        assertFalse("an old message on ntfy.sh is passed over", Sync.keep(c, earlier, key, false));
        assertTrue("on the line the order is certain", Sync.keep(c, earlier, key, true));
    }

    // ---- the sign-in to Higgsfield ----

    /** What the browser gets to see. */
    private static String visit(int port, String path) throws IOException {
        try (Socket s = new Socket(InetAddress.getLoopbackAddress(), port)) {
            s.setSoTimeout(4000);
            s.getOutputStream().write(("GET " + path + " HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n").getBytes(StandardCharsets.US_ASCII));
            return new String(s.getInputStream().readAllBytes(), StandardCharsets.UTF_8);
        }
    }

    private static final String PAGE = "https://higgsfield.ai/_clerk/oauth/authorize?client_id=x&state=";

    @Test public void handsTheSignInOnlyToThePc() throws Exception {
        try (Pc pc = new Pc(open(), key)) {
            pc.hear();
            pc.say(figures.toString());
            assertTrue(until(Line::isDirect));
            int before = posts.size(), port = SignIn.start(c, "abc");
            assertTrue("keeps the line while the browser is in front", Live.isWanted(c));
            assertTrue("nothing is known yet", visit(port, "/callback?code=c0de&state=s1").startsWith("HTTP/1.1 404"));
            for (String other : new String[] { "http://higgsfield.ai/?state=s1", "https://higgsfield.ai.example.com/?state=s1", "https://example.com/?state=s1", "https://higgsfield.ai@example.com/?state=s1", "intent://higgsfield.ai/?state=s1", "https://higgsfield.ai/" })
                assertFalse(other, SignIn.isPage(Uri.parse(other)));
            assertTrue(SignIn.isPage(Uri.parse(PAGE + "s1")));
            assertTrue("another app knocks", visit(port, "/callback?code=evil&state=guess").startsWith("HTTP/1.1 404"));
            assertTrue(visit(port, "/favicon.ico").startsWith("HTTP/1.1 404"));
            assertNull(SignIn.result);
            String page = visit(port, "/callback?code=c0de%2F1&state=s1");
            assertTrue(page, page.startsWith("HTTP/1.1 200") && page.contains("You are signed in") && page.contains("aiusage://connect/") && !page.contains("c0de"));
            JSONObject got = new JSONObject(pc.hear());
            if (got.getString("do").equals("hello")) got = new JSONObject(pc.hear()); // where the door is, which can come late
            assertEquals("sign-in", got.getString("do"));
            assertEquals("c0de/1", got.getString("answer"));
            assertEquals("s1", got.getString("state"));
            assertEquals("abc", got.getString("service"));
            assertTrue(until(() -> !SignIn.isOn()));
            assertEquals(got.getString("id"), SignIn.result);
            assertEquals("nothing of it went through ntfy.sh", before, posts.size());
            try { visit(port, "/callback?code=again&state=s1"); fail("the door is shut after one"); } catch (IOException e) { /* as it should */ }

            port = SignIn.start(c, null);
            assertNull("a new one starts afresh", SignIn.result);
            assertTrue(SignIn.isPage(Uri.parse(PAGE + "s2")));
            assertTrue(visit(port, "/callback?error=access_denied&state=s2").contains("The sign-in was cancelled."));
            assertTrue(until(() -> "!The sign-in was cancelled.".equals(SignIn.result)));
        }
        assertTrue(until(() -> !Line.isDirect()));
        int before = posts.size(), port = SignIn.start(c, null);
        SignIn.isPage(Uri.parse(PAGE + "s3"));
        assertTrue("without the PC it says why", visit(port, "/callback?code=c0de&state=s3").contains("same Wi-Fi"));
        assertEquals("and never goes another way", before, posts.size());
        SignIn.start(c, null);
        SignIn.stopNow();
        assertFalse(SignIn.isOn());
    }

    // ---- notifications ----

    private List<Notification> shown() { return shadowOf(c.getSystemService(NotificationManager.class)).getAllNotifications(); }

    private static String title(Notification n) { return String.valueOf(n.extras.get(Notification.EXTRA_TITLE)); }

    private void take(JSONObject f) throws Exception { assertTrue(Sync.keep(c, f.put("at", Instant.now().toString()).toString(), key, true)); }

    private JSONArray told(String title) throws Exception { return new JSONArray().put(new JSONObject().put("at", Instant.now().plusMillis(50).toString()).put("title", title).put("text", "It resets at 6 PM.")); }

    @Test public void saysNothingUntilTurnedOn() throws Exception {
        take(figures.put("told", told("Claude: 90% used")));
        figures.getJSONArray("tasks").getJSONObject(0).put("state", "asks");
        take(figures);
        assertTrue(shown().isEmpty());
        assertEquals("The widget is live", title(Notes.live(c)));
    }

    @Test public void showsTheTaskAndHidesItsNameOnALockedPhone() throws Exception {
        Notes.turn(c, true);
        take(figures);
        Notification n = Notes.live(c);
        assertEquals("Add a booking calendar", title(n));
        assertEquals("Step 3 of 5: Connect it to the booking form", n.extras.getString(Notification.EXTRA_TEXT));
        assertEquals("no bar, as it would hide the step", 0, n.extras.getInt(Notification.EXTRA_PROGRESS_MAX));
        NotificationChannel how = c.getSystemService(NotificationManager.class).getNotificationChannel(n.getChannelId());
        assertEquals("lower ones don't show on a locked phone", NotificationManager.IMPORTANCE_DEFAULT, how.getImportance());
        assertNull("and it makes no sound", how.getSound());
        assertTrue(n.extras.getCharSequence(Notification.EXTRA_BIG_TEXT).toString().contains("✓ Add the calendar view\n● Connect it to the booking form\n○ Test on a phone"));
        assertTrue(n.extras.getBoolean("android.requestPromotedOngoing"));
        assertEquals(Notification.VISIBILITY_PRIVATE, n.visibility);
        assertEquals("Claude is working", title(n.publicVersion));
        assertFalse(n.publicVersion.extras.toString().contains("booking"));
    }

    @Test public void saysOnceWhenItNeedsYouAndWhatRunsOut() throws Exception {
        Notes.turn(c, true);
        take(figures);
        assertTrue(shown().isEmpty());
        figures.getJSONArray("tasks").getJSONObject(0).put("state", "asks");
        take(figures);
        assertEquals("Claude needs you", title(shown().get(0)));
        c.getSystemService(NotificationManager.class).cancelAll();
        take(figures);
        assertTrue("not again for the same", shown().isEmpty());
        figures.getJSONArray("tasks").getJSONObject(0).put("state", "works");
        take(figures.put("told", told("Claude: 90% used")));
        assertEquals("Claude: 90% used", title(shown().get(0)));
        c.getSystemService(NotificationManager.class).cancelAll();
        take(figures);
        assertTrue("nor this", shown().isEmpty());
    }

    // ---- the + on the widget ----

    @Test public void countsAMessageFromTheWidget() throws Exception {
        take(figures);
        JSONArray all = figures.getJSONArray("limits");
        String id = null;
        for (int i = 0; i < all.length(); i++) if ("counter".equals(all.getJSONObject(i).optString("code"))) id = all.getJSONObject(i).getString("id");
        assertNotNull("the sample has a counter", id);
        View v = Widget.view(c, 330, 520, false, System.currentTimeMillis()).apply(c, new FrameLayout(c));
        View plus = find(v);
        assertNotNull("a + on the counter's row", plus);
        plus.performClick();
        List<Intent> sent = shadowOf(RuntimeEnvironment.getApplication()).getBroadcastIntents();
        Intent tap = sent.get(sent.size() - 1);
        assertEquals(Uri.parse("aiusage://count/" + id), tap.getData());
        new Widget().onReceive(c, tap);
        assertTrue(until(() -> posts.size() >= 1));
        JSONObject ask = openAsk(key, posts.get(0));
        assertEquals("tap", ask.getString("do"));
        assertEquals(id, ask.getString("service"));
        assertEquals(1, ask.getInt("by"));

        figures.remove("settings"); // the PC lets phones only look
        take(figures);
        assertNull("then there is no +", find(Widget.view(c, 330, 520, false, System.currentTimeMillis()).apply(c, new FrameLayout(c))));
    }

    private static View find(View v) {
        if (v.getVisibility() != View.VISIBLE) return null;
        if (v.getId() == R.id.plus) return v;
        if (v instanceof ViewGroup) for (int i = 0; i < ((ViewGroup) v).getChildCount(); i++) { View f = find(((ViewGroup) v).getChildAt(i)); if (f != null) return f; }
        return null;
    }

    // ---- updates ----

    private void publish(String version, byte[] app, String sum, String from) throws Exception {
        Updates.site = address() + "/latest";
        Updates.from = address() + "/download/";
        files.put("/latest", new JSONObject().put("tag_name", "v" + version).put("assets", new JSONArray().put(new JSONObject().put("name", "AiUsage-win-x64.zip")).put(new JSONObject().put("name", "AiUsage-Android.apk").put("browser_download_url", from + "AiUsage-Android.apk").put("digest", "sha256:" + sum))).toString().getBytes(StandardCharsets.UTF_8));
        files.put("/download/AiUsage-Android.apk", app);
        Sync.kept(c).edit().remove("lookedAt").commit();
        Updates.look(c);
    }

    private static String sum(byte[] b) throws Exception { StringBuilder s = new StringBuilder(); for (byte x : MessageDigest.getInstance("SHA-256").digest(b)) s.append(String.format("%02x", x)); return s.toString(); }

    @Test public void updatesItself() throws Exception {
        byte[] app = new byte[70000];
        Arrays.fill(app, (byte) 7);
        assertTrue(Updates.isNewer("1.10.0", "1.9.9") && !Updates.isNewer("1.4.0", "1.4.0") && !Updates.isNewer("1.3.9", "1.4.0") && !Updates.isNewer("x", "1.4.0"));
        publish(Updates.version(c), app, sum(app), address() + "/download/");
        assertNull("the same version is not an update", Updates.ready(c));
        publish("99.0.0", app, sum(app), "https://example.com/");
        assertNull("nor is a file from elsewhere", Updates.ready(c));
        publish("99.0.0", app, sum(new byte[1]), address() + "/download/");
        try { Updates.install(c); fail("a changed file is not installed"); } catch (IOException e) { assertTrue(e.getMessage().contains("GitHub")); }
        publish("99.0.0", app, sum(app), address() + "/download/");
        assertEquals("99.0.0", Updates.ready(c));
        int before = c.getPackageManager().getPackageInstaller().getMySessions().size();
        Updates.install(c);
        assertEquals(before + 1, c.getPackageManager().getPackageInstaller().getMySessions().size());

        shadowOf(c.getPackageManager()).setCanRequestPackageInstalls(true);
        MainActivity.isOpen = true;
        Updates.look(c);
        assertEquals("not while the app is open", before + 1, c.getPackageManager().getPackageInstaller().getMySessions().size());
        MainActivity.isOpen = false;
        Updates.look(c);
        int then = before + (android.os.Build.VERSION.SDK_INT >= 31 ? 2 : 1); // an older Android asks each time, so the app only offers it
        assertEquals("by itself when it isn't", then, c.getPackageManager().getPackageInstaller().getMySessions().size());
        Updates.look(c);
        assertEquals("and only once a day", then, c.getPackageManager().getPackageInstaller().getMySessions().size());
        files.clear();
        Updates.look(c); // looked today already, so it doesn't ask again
        assertEquals("99.0.0", Updates.ready(c));
    }
}
