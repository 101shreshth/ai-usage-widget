package aiusage.widget;

import static org.junit.Assert.*;
import static org.robolectric.Shadows.shadowOf;

import android.appwidget.AppWidgetManager;
import android.content.Context;
import android.content.Intent;
import android.net.ConnectivityManager;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.view.View;
import android.view.ViewGroup;
import android.widget.FrameLayout;
import android.widget.RemoteViews;
import android.widget.TextView;
import java.io.BufferedReader;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.nio.file.Files;
import java.nio.file.Paths;
import java.nio.file.StandardOpenOption;
import java.io.ByteArrayOutputStream;
import java.util.zip.GZIPOutputStream;
import java.net.InetAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.net.SocketTimeoutException;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;
import java.util.Queue;
import java.util.TimeZone;
import java.util.concurrent.ConcurrentLinkedQueue;
import java.util.function.BooleanSupplier;
import javax.crypto.Cipher;
import javax.crypto.spec.GCMParameterSpec;
import javax.crypto.spec.SecretKeySpec;
import org.json.JSONObject;
import org.junit.After;
import org.junit.Assume;
import org.junit.Before;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.RuntimeEnvironment;
import org.robolectric.android.controller.ServiceController;
import org.robolectric.annotation.Config;
import org.robolectric.annotation.GraphicsMode;

/** sample.txt is a message the PC widget really sent, made from its sample data: the key, a space, and the sealed figures. */
@RunWith(RobolectricTestRunner.class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = { 31, 33, 35 }, qualifiers = "w411dp-h891dp-xhdpi")
public final class WidgetTest {
    private final Context c = RuntimeEnvironment.getApplication();
    private ServerSocket server;
    private String key, sealed;
    private volatile String answer;
    private volatile int status = 200;
    private long sentAt;
    private final Queue<String> news = new ConcurrentLinkedQueue<>();
    private volatile int connected;

    @Before public void start() throws Exception {
        TimeZone.setDefault(TimeZone.getTimeZone("Asia/Kolkata"));
        try (InputStream in = getClass().getResourceAsStream("/sample.txt")) {
            String[] parts = new String(in.readAllBytes(), StandardCharsets.US_ASCII).trim().split(" ");
            key = parts[0];
            sealed = parts[1];
        }
        sentAt = new Figures(Seal.open(sealed, key)).at;
        answer = message(sealed);
        server = new ServerSocket(0, 0, InetAddress.getLoopbackAddress());
        new Thread(() -> {
            while (!server.isClosed()) try { Socket s = server.accept(); if (!reply(s)) s.close(); } catch (IOException e) { /* closed, or the next one */ }
        }).start();
        Sync.relay = "http://127.0.0.1:" + server.getLocalPort() + "/";
    }

    @After public void stop() throws IOException { server.close(); }

    /** True when the connection stays open. */
    private boolean reply(Socket s) throws IOException {
        BufferedReader in = new BufferedReader(new InputStreamReader(s.getInputStream(), StandardCharsets.US_ASCII));
        String first = in.readLine();
        for (String line = first; line != null && !line.isEmpty(); ) line = in.readLine();
        if (first != null && first.startsWith("GET /" + topic() + "/json?since=latest ")) { stream(s); return true; }
        boolean isRight = first != null && first.startsWith("GET /" + topic() + "/json?poll=1&since=latest ");
        byte[] b = (isRight ? answer : "").getBytes(StandardCharsets.UTF_8);
        s.getOutputStream().write(("HTTP/1.1 " + (isRight ? status : 404) + " X\r\nContent-Length: " + b.length + "\r\nConnection: close\r\n\r\n").getBytes(StandardCharsets.US_ASCII));
        s.getOutputStream().write(b);
        s.getOutputStream().flush();
        return false;
    }

    /** Like ntfy.sh: the latest message at once, then each new one, for as long as the phone stays connected. */
    private void stream(Socket s) throws IOException {
        connected++;
        s.getOutputStream().write(("HTTP/1.1 200 X\r\nContent-Type: application/x-ndjson\r\nConnection: close\r\n\r\n" + answer).getBytes(StandardCharsets.UTF_8));
        s.getOutputStream().flush();
        s.setSoTimeout(50);
        new Thread(() -> {
            try (Socket open = s) {
                while (!server.isClosed()) {
                    String next = news.poll();
                    if (next != null) { open.getOutputStream().write(next.getBytes(StandardCharsets.UTF_8)); open.getOutputStream().flush(); }
                    try { if (open.getInputStream().read() < 0) break; } catch (SocketTimeoutException e) { /* still there */ }
                }
            } catch (IOException e) { /* gone */ }
            connected--;
        }).start();
    }

    private String topic() { try { return Seal.topic(key); } catch (Exception e) { throw new IllegalStateException(e); } }

    private static String message(String body) { return "{\"event\":\"open\"}\n{\"event\":\"message\",\"message\":" + JSONObject.quote(body) + "}\n"; }

    @Test public void opensWhatThePcSent() {
        Sync.connect(c, key);
        assertTrue(Sync.fetch(c));
        assertEquals(sentAt, Sync.last(c).at);
    }

    @Test public void keepsTheLastFiguresWhenSomethingIsWrong() {
        Sync.connect(c, key);
        Sync.fetch(c);
        answer = message("bm90IGZyb20gdGhlIFBDLCBidXQgbG9uZyBlbm91Z2ggdG8gbG9vayBsaWtlIGl0");
        assertTrue("a forged message is passed over", Sync.fetch(c));
        status = 503;
        assertFalse("no answer", Sync.fetch(c));
        assertEquals(sentAt, Sync.last(c).at);
        Sync.connect(c, "AAAAAAAAAAAAAAAAAAAAAA");
        assertNull("another PC's figures are gone at once", Sync.last(c));
    }

    @Test public void onlyTakesRealKeys() {
        assertTrue(Seal.isKey(key));
        for (String s : new String[] { null, "", key + "A", key.substring(1), "../../../../../../../..", "AAAAAAAAAAAAAAAAAAAAA=" }) assertFalse(Seal.isKey(s));
    }

    @Test public void aLimitIsEmptyAgainAfterItsReset() throws Exception {
        Figures f = new Figures(Seal.open(sealed, key));
        Figures.Row before = f.rows(c, sentAt).get(0), after = f.rows(c, sentAt + 6 * 3600000L).get(0);
        assertTrue(before.used > 0);
        assertEquals("0%", after.value);
        assertEquals("has reset", after.note);
    }

    @Test public void leavesOutTheTokensOfAnotherDay() throws Exception {
        Figures f = new Figures(Seal.open(sealed, key));
        assertTrue(f.rows(c, sentAt).stream().anyMatch(r -> r.name.equals("Tokens today")));
        assertFalse(f.rows(c, sentAt + 24 * 3600000L).stream().anyMatch(r -> r.name.equals("Tokens today")));
    }

    @Test public void showsTheLimitsClosestToTheirEnd() throws Exception {
        List<Figures.Row> rows = new Figures(Seal.open(sealed, key)).rows(c, sentAt), two = Figures.most(rows, 2);
        assertEquals(2, two.size());
        double least = Math.min(two.get(0).urgency, two.get(1).urgency);
        for (Figures.Row r : rows) assertTrue(two.contains(r) || r.urgency <= least);
        assertTrue(rows.indexOf(two.get(0)) < rows.indexOf(two.get(1)));
    }

    /** From one cell to a whole screen, in two text sizes: nothing may be cut off or squeezed away. */
    @Test public void fitsInEverySize() {
        Sync.connect(c, key);
        Sync.fetch(c);
        List<String> bad = new ArrayList<>();
        boolean hasTabs = false;
        for (float scale : new float[] { 1, 1.3f }) {
            RuntimeEnvironment.setFontScale(scale);
            for (int w = 110; w <= 430; w += 40) for (int h = 40; h <= 520; h += 15) {
                View v = lay(w, h, sentAt + 60000);
                ViewGroup rows = v.findViewById(R.id.rows);
                int all = 0;
                for (int i = 0; i < rows.getChildCount(); i++) all += rows.getChildAt(i).getMeasuredHeight();
                String at = w + "x" + h + " text " + scale;
                if (rows.getChildCount() == 0) bad.add(at + ": no rows");
                List<String> said = said(v);
                if (!said.contains("Add a booking calendar")) bad.add(at + ": no task");
                if (h >= 85 && !said.contains("Connect it to the booking form")) bad.add(at + ": no step");
                if (h >= 205 && limits(rows) == 0) bad.add(at + ": no limit");
                ViewGroup tabs = v.findViewById(R.id.tabs);
                if (tabs.getVisibility() == View.VISIBLE) {
                    hasTabs = true;
                    for (int i = 0; i < tabs.getChildCount(); i++) {
                        TextView t = (TextView) tabs.getChildAt(i);
                        if (t.getWidth() < t.getPaint().measureText(t.getText().toString()) || !t.hasOnClickListeners()) bad.add(at + ": tab " + t.getText());
                    }
                    if (limits(rows) < 1 || !said.contains("Read the booking code") || !said.contains("Update the help page")) bad.add(at + ": the tabs take too much room");
                } else if (scale == 1 && w >= 310 && h >= 265) bad.add(at + ": no tabs");
                if (all > rows.getHeight()) bad.add(at + ": rows need " + all + " of " + rows.getHeight());
                for (int i = 0; i < rows.getChildCount(); i++) {
                    TextView now = rows.getChildAt(i).findViewById(R.id.now), title = rows.getChildAt(i).findViewById(R.id.title);
                    if (now != null && now.getVisibility() == View.VISIBLE && now.getHeight() < now.getLayout().getHeight()) bad.add(at + ": the step is cut off below");
                    if (title != null && title.getWidth() < 40 * 2) bad.add(at + ": a task's name is squeezed");
                    if (rows.getChildAt(i).findViewById(R.id.value) == null) continue;
                    TextView value = rows.getChildAt(i).findViewById(R.id.value), name = rows.getChildAt(i).findViewById(R.id.name);
                    if (value.getWidth() < value.getPaint().measureText(value.getText().toString())) bad.add(at + ": value cut in row " + i);
                    if (name.getWidth() < 24 * 2) bad.add(at + ": name squeezed in row " + i);
                    for (int id : new int[] { R.id.detail, R.id.note }) {
                        TextView t = rows.getChildAt(i).findViewById(id);
                        if (t.getVisibility() == View.VISIBLE && t.getLayout().getEllipsisCount(0) > 0) bad.add(at + ": '" + t.getText() + "' cut in row " + i);
                    }
                }
            }
        }
        assertTrue(hasTabs);
        assertTrue(bad.size() + " sizes: " + String.join("\n", bad.subList(0, Math.min(25, bad.size()))), bad.isEmpty());
    }

    private static int limits(ViewGroup rows) {
        int n = 0;
        for (int i = 0; i < rows.getChildCount(); i++) if (rows.getChildAt(i).findViewById(R.id.value) != null) n++;
        return n;
    }

    /** Every text that can be seen, from the top. */
    private static List<String> said(View v) {
        List<String> out = new ArrayList<>();
        if (v.getVisibility() != View.VISIBLE) return out;
        if (v instanceof TextView) out.add(((TextView) v).getText().toString());
        else if (v instanceof ViewGroup) for (int i = 0; i < ((ViewGroup) v).getChildCount(); i++) out.addAll(said(((ViewGroup) v).getChildAt(i)));
        return out;
    }

    @Test public void showsTheTaskAndItsSteps() {
        Sync.connect(c, key);
        Sync.fetch(c);
        List<String> usual = said(lay(330, 160, sentAt)), large = said(lay(330, 330, sentAt));
        assertEquals("Add a booking calendar", usual.get(0));
        assertEquals("Step 3 of 5", usual.get(1));
        assertTrue("with a step before and after", usual.containsAll(List.of("Add the calendar view", "Connect it to the booking form", "Test on a phone")));
        assertTrue("every step", large.containsAll(List.of("Read the booking code", "Add the calendar view", "Connect it to the booking form", "Test on a phone", "Update the help page")));
        assertTrue("the other chat", large.contains("Speed up the search"));
    }

    @Test public void doesNotShowAnOldStepAsNew() throws Exception {
        Sync.connect(c, key);
        Sync.fetch(c);
        assertTrue(said(lay(330, 160, sentAt + 40 * 60000)).get(1).startsWith("as of "));
        assertFalse(said(lay(330, 160, sentAt + 4 * 3600000L)).contains("Add a booking calendar"));
    }

    @Test public void saysWhenItNeedsYouAndWhenItIsDone() throws Exception {
        Sync.connect(c, key);
        answer = message(seal(changed(f -> f.getJSONArray("tasks").getJSONObject(0).put("state", "asks"), 60)));
        Sync.fetch(c);
        assertEquals("Needs you", said(lay(330, 160, sentAt + 60000)).get(1));
        answer = message(seal(changed(f -> { f.getJSONArray("tasks").remove(1); f.getJSONArray("tasks").getJSONObject(0).put("state", "done").put("last", f.getString("at")); }, 120)));
        Sync.fetch(c);
        List<String> done = said(lay(330, 330, sentAt + 120000));
        assertNotEquals("Add a booking calendar", done.get(0));
        assertTrue(done.contains("Add a booking calendar") && done.stream().anyMatch(s -> s.startsWith("finished ")));
    }

    /** The service itself: connects, draws each step as it comes, rests while the screen is off, and ends when the PC turns it off. */
    @Test public void staysLiveWhileTheScreenIsOn() throws Exception {
        int id = shadowOf(AppWidgetManager.getInstance(c)).createWidget(Widget.class, R.layout.message);
        Sync.connect(c, key);
        ServiceController<Live> live = Robolectric.buildService(Live.class).create().startCommand(0, 1);
        ConnectivityManager web = c.getSystemService(ConnectivityManager.class);
        Runnable online = () -> List.copyOf(shadowOf(web).getNetworkCallbacks()).forEach(n -> n.onAvailable(web.getActiveNetwork())); // Android does this itself
        online.run();
        assertTrue("connects and takes the latest", until(() -> Sync.last(c) != null && Sync.last(c).at == sentAt && connected == 1));
        news.add("{\"event\":\"keepalive\"}\n" + message(seal(changed(f -> {
            JSONObject t = f.getJSONArray("tasks").getJSONObject(0).put("step", 4);
            t.getJSONArray("steps").getJSONObject(2).put("state", "done");
            t.getJSONArray("steps").getJSONObject(3).put("state", "now");
        }, 30))));
        assertTrue("takes a new step", until(() -> Sync.last(c).at == sentAt + 30000));
        assertEquals("Step 4 of 5", said(lay(330, 160, sentAt + 30000)).get(1));
        assertNotNull(shadowOf(AppWidgetManager.getInstance(c)).getViewFor(id));

        shadowOf(c.getSystemService(android.os.PowerManager.class)).setIsInteractive(false);
        c.sendBroadcast(new Intent(Intent.ACTION_SCREEN_OFF));
        assertTrue("rests with the screen off", until(() -> connected == 0));
        shadowOf(c.getSystemService(android.os.PowerManager.class)).setIsInteractive(true);
        c.sendBroadcast(new Intent(Intent.ACTION_SCREEN_ON));
        assertTrue(until(() -> !shadowOf(web).getNetworkCallbacks().isEmpty()));
        online.run();
        assertTrue("comes back with the screen", until(() -> connected == 1));

        news.add(message(seal("{\"version\":1,\"at\":\"" + java.time.Instant.ofEpochMilli(sentAt + 60000) + "\",\"off\":true}")));
        assertTrue("ends when turned off on the PC", until(() -> Sync.last(c).off && shadowOf(live.get()).isStoppedBySelf()));
        live.destroy();
        assertTrue(until(() -> connected == 0));
    }

    static boolean until(BooleanSupplier test) throws InterruptedException {
        for (int i = 0; i < 400; i++) {
            shadowOf(android.os.Looper.getMainLooper()).idleFor(java.time.Duration.ofMillis(20));
            if (test.getAsBoolean()) return true;
            Thread.sleep(20);
        }
        return false;
    }

    private interface Change { void make(JSONObject figures) throws Exception; }

    /** The sample figures with a change, sent some seconds later. */
    private String changed(Change what, int later) throws Exception {
        JSONObject f = new JSONObject(Seal.open(sealed, key));
        f.put("at", java.time.Instant.ofEpochMilli(sentAt + later * 1000L).toString());
        what.make(f);
        return f.toString();
    }

    /** As the PC does it in Phone.cs. */
    private String seal(String json) throws Exception {
        ByteArrayOutputStream small = new ByteArrayOutputStream();
        try (GZIPOutputStream zip = new GZIPOutputStream(small)) { zip.write(json.getBytes(StandardCharsets.UTF_8)); }
        byte[] nonce = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };
        Cipher aes = Cipher.getInstance("AES/GCM/NoPadding");
        aes.init(Cipher.ENCRYPT_MODE, new SecretKeySpec(Seal.derive(key, "figures", 32), "AES"), new GCMParameterSpec(128, nonce));
        ByteArrayOutputStream all = new ByteArrayOutputStream();
        all.write(nonce);
        all.write(aes.doFinal(small.toByteArray()));
        return java.util.Base64.getEncoder().encodeToString(all.toByteArray());
    }

    @Test public void saysWhatToDoWhenThereIsNothingToShow() {
        assertEquals("Connect it to your PC", title());
        Sync.connect(c, key);
        assertEquals("Waiting for your PC", title());
    }

    private String title() { return ((TextView) lay(300, 160, sentAt).findViewById(R.id.title)).getText().toString(); }

    /** The PC widget and this, through a server on this PC: see docs/phone.md. Only runs when given an address and a key. */
    @Test @Config(sdk = 35) public void readsTheWidgetOnThisPc() throws Exception {
        String relay = System.getProperty("aiusage.relay"), its = System.getProperty("aiusage.key");
        Assume.assumeTrue(relay != null && its != null);
        Sync.relay = relay;
        Sync.connect(c, its);
        assertTrue(Sync.fetch(c));
        Figures f = Sync.last(c);
        assertNotNull(f);
        assertFalse(f.isOld(System.currentTimeMillis()));
        for (Figures.Row r : f.rows(c, System.currentTimeMillis())) System.out.println("ROW " + r.name + " | " + r.detail + " | " + r.note + " | " + r.value + " | " + r.state);

        // With the log of the sample task, also a step while it is connected: log, PC widget, server, this, and the drawn widget.
        String log = System.getProperty("aiusage.log");
        if (log == null) return;
        long now = System.currentTimeMillis();
        int step = f.tasks(now).get(0).step;
        System.out.println("TASK before: " + said(lay(330, 160, now)).subList(0, 2));
        Thread ears = new Thread(() -> { try { Sync.listen(c, its, w -> { }, () -> { }); } catch (Exception e) { System.out.println("ended: " + e); } });
        ears.setDaemon(true);
        ears.start();
        Thread.sleep(12000);
        StringBuilder todos = new StringBuilder();
        for (int i = 0; i < f.tasks(now).get(0).count; i++) todos.append(i == 0 ? "" : ",").append("{\"content\":\"").append(f.tasks(now).get(0).steps.get(i).text).append("\",\"status\":\"").append(i < step ? "completed" : i == step ? "in_progress" : "pending").append("\"}");
        Files.write(Paths.get(log), ("{\"type\":\"assistant\",\"timestamp\":\"" + java.time.Instant.now() + "\",\"message\":{\"role\":\"assistant\",\"stop_reason\":\"tool_use\",\"content\":[{\"type\":\"tool_use\",\"id\":\"e2e\",\"name\":\"TodoWrite\",\"input\":{\"todos\":[" + todos + "]}}]}}\n").getBytes(StandardCharsets.UTF_8), StandardOpenOption.APPEND);
        long from = System.currentTimeMillis();
        for (int i = 0; i < 300 && Sync.last(c).tasks(now).get(0).step == step; i++) Thread.sleep(100);
        System.out.println("TASK after " + (System.currentTimeMillis() - from) / 1000 + " s: " + said(lay(330, 160, System.currentTimeMillis())).subList(0, 2));
        assertEquals(step + 1, Sync.last(c).tasks(now).get(0).step);

        // And straight over the network, with the PC coming to the door of this phone.
        Line.inTests = InetAddress.getLoopbackAddress();
        Line.use(c, "test", true);
        from = System.currentTimeMillis();
        assertTrue("the PC comes", until(Line::isDirect));
        System.out.println("TASK straight after " + (System.currentTimeMillis() - from) + " ms");
        assertTrue("and brings everything", until(() -> Sync.kept(c).getString("last", "").contains("\"kinds\":[{")));
        from = System.currentTimeMillis();
        String asked = Line.ask(c, new JSONObject().put("do", "set").put("alerts", false));
        assertTrue("does what it is asked", until(() -> Sync.kept(c).getString("last", "").contains(asked) && Sync.kept(c).getString("last", "").contains("\"alerts\":false")));
        System.out.println("TASK asked and done in " + (System.currentTimeMillis() - from) + " ms");
        Line.use(c, "test", false);
        Line.inTests = null;
    }

    /** Widgets may only use some kinds of views. With another one the picker says "Couldn't add widget". */
    @Test public void thePickerCanShowThePreview() {
        assertTrue(said(new RemoteViews(c.getPackageName(), R.layout.preview).apply(c, new FrameLayout(c))).contains("Plan the garden"));
    }

    /** Pictures to look at, when given a folder. */
    @Test public void draws() throws Exception {
        String out = System.getProperty("aiusage.pictures");
        Assume.assumeTrue(out != null);
        picture(out, "connect", 320, 160, sentAt);
        Sync.connect(c, key);
        Sync.fetch(c);
        int[][] sizes = { { 160, 70 }, { 160, 160 }, { 120, 160 }, { 330, 70 }, { 330, 160 }, { 330, 280 }, { 330, 330 }, { 400, 560 } };
        for (String mode : new String[] { "notnight", "night" }) {
            RuntimeEnvironment.setQualifiers("+" + mode);
            for (int[] s : sizes) picture(out, mode + "-" + s[0] + "x" + s[1], s[0], s[1], sentAt + 60000);
        }
        picture(out, "night-old", 330, 160, sentAt + 7 * 3600000L);
        RuntimeEnvironment.setQualifiers("+notnight");
        View v = View.inflate(c, R.layout.preview, null);
        save(new File(out, "preview.png"), place(v, 330, 280));
    }

    private void picture(String folder, String name, int w, int h, long now) throws Exception { save(new File(folder, name + ".png"), lay(w, h, now)); }

    private View lay(int w, int h, long now) {
        FrameLayout home = new FrameLayout(c);
        return place(Widget.view(c, w, h, false, now).apply(c, home), w, h);
    }

    private View place(View v, int w, int h) {
        float d = c.getResources().getDisplayMetrics().density;
        v.measure(View.MeasureSpec.makeMeasureSpec((int) (w * d), View.MeasureSpec.EXACTLY), View.MeasureSpec.makeMeasureSpec((int) (h * d), View.MeasureSpec.EXACTLY));
        v.layout(0, 0, v.getMeasuredWidth(), v.getMeasuredHeight());
        return v;
    }

    private static void save(File f, View v) throws Exception {
        Bitmap b = Bitmap.createBitmap(v.getWidth(), v.getHeight(), Bitmap.Config.ARGB_8888);
        v.draw(new Canvas(b));
        f.getParentFile().mkdirs();
        try (FileOutputStream o = new FileOutputStream(f)) { b.compress(Bitmap.CompressFormat.PNG, 100, o); }
    }
}
