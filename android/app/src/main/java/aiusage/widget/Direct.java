package aiusage.widget;

import java.io.ByteArrayOutputStream;
import java.io.DataInputStream;
import java.io.IOException;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.SecureRandom;
import java.util.Arrays;
import java.util.HashSet;
import java.util.Set;
import java.util.function.Consumer;
import javax.crypto.Cipher;
import javax.crypto.spec.GCMParameterSpec;
import javax.crypto.spec.SecretKeySpec;
import org.json.JSONException;
import org.json.JSONObject;

/**
 * A door on the phone's own Wi-Fi address, through which the PC comes. What it sends then doesn't pass through anyone's
 * server, and there is no limit to how often. Only who knows the key in the code gets in. The other half is PhoneLine.cs.
 */
final class Direct {
    private static final byte[] HELLO = "AIU1".getBytes(StandardCharsets.US_ASCII);
    private static final int LARGEST = 1 << 20, MOST = 4, PATIENCE = 45000; // the PC gives a sign of life every 15 seconds

    private final String key, hi;
    private final ServerSocket door;
    private final Consumer<Boolean> changed;
    private final Consumer<String> heard;
    private final Set<Socket> guests = new HashSet<>();
    private volatile Talk talk;

    /** changed: whether the PC is on the line now. heard: the figures. Both are called on other threads. */
    Direct(String key, String phone, InetAddress at, int port, Consumer<Boolean> changed, Consumer<String> heard) throws IOException {
        this.key = key;
        this.changed = changed;
        this.heard = heard;
        hi = "{\"phone\":\"" + phone + "\"}";
        door = open(at, port);
        new Thread(this::wait_, "door").start();
    }

    /** The same port as last time, so that the PC finds it again without being told. One that was just shut is free a moment later. */
    private static ServerSocket open(InetAddress at, int port) throws IOException {
        int last = 0;
        for (int p : port > 0 ? new int[] { port, port, port, port, 0 } : new int[] { 0 }) {
            if (p > 0 && p == last) try { Thread.sleep(30); } catch (InterruptedException e) { /* then without waiting */ }
            last = p;
            ServerSocket s = new ServerSocket();
            try { s.setReuseAddress(true); s.bind(new InetSocketAddress(at, p), MOST); return s; }
            catch (IOException e) { s.close(); if (p == 0) throw e; }
        }
        throw new IOException("no port");
    }

    int port() { return door.getLocalPort(); }

    InetAddress at() { return door.getInetAddress(); }

    boolean isOpen() { return talk != null; }

    /** False when the PC isn't on the line. */
    boolean send(JSONObject o) {
        Talk t = talk;
        if (t == null) return false;
        try { t.write(o.toString()); return true; } catch (IOException | GeneralSecurityException e) { t.close(); return false; }
    }

    void close() {
        try { door.close(); } catch (IOException e) { /* closed already */ }
        synchronized (guests) { for (Socket s : guests) try { s.close(); } catch (IOException e) { /* gone */ } }
    }

    private void wait_() {
        while (!door.isClosed()) {
            try {
                Socket s = door.accept();
                synchronized (guests) {
                    if (guests.size() >= MOST || door.isClosed()) { s.close(); continue; }
                    guests.add(s);
                }
                new Thread(() -> receive(s), "guest").start();
            } catch (IOException e) { /* closed, or the next one */ }
        }
    }

    private void receive(Socket s) {
        Talk mine = null;
        try (Socket open = s) {
            open.setTcpNoDelay(true);
            open.setSoTimeout(5000); // whoever comes has to prove quickly that it is the PC
            Talk t = new Talk(open);
            t.write(hi);
            for (String said; ; ) {
                said = t.read(); // fails unless it was sealed with the key
                if (mine == null) {
                    mine = t;
                    open.setSoTimeout(PATIENCE);
                    Talk old = talk;
                    talk = t;
                    if (old != null) old.close();
                    changed.accept(true);
                }
                if (said.startsWith("{\"ping\"")) t.write(said); else heard.accept(said);
            }
        } catch (IOException | GeneralSecurityException | RuntimeException e) { /* gone, or not the PC */ }
        synchronized (guests) { guests.remove(s); }
        if (mine != null && talk == mine) { talk = null; changed.accept(false); }
    }

    /** One connection: two fresh keys, one for each direction, and every message numbered so that none can be repeated or left out. */
    private final class Talk {
        private final Socket wire;
        private final DataInputStream in;
        private final SecretKeySpec mine, its;
        private long sent, read;

        Talk(Socket s) throws IOException, GeneralSecurityException {
            wire = s;
            in = new DataInputStream(s.getInputStream());
            byte[] my = new byte[16], pc = new byte[16], start = new byte[4];
            new SecureRandom().nextBytes(my);
            s.getOutputStream().write(ByteBuffer.allocate(20).put(HELLO).put(my).array());
            in.readFully(start);
            if (!Arrays.equals(start, HELLO)) throw new IOException("not the PC");
            in.readFully(pc);
            mine = half("phone to pc ", my, pc);
            its = half("pc to phone ", my, pc);
        }

        private SecretKeySpec half(String use, byte[] my, byte[] pc) throws GeneralSecurityException {
            byte[] u = use.getBytes(StandardCharsets.US_ASCII);
            return new SecretKeySpec(Seal.derive(key, ByteBuffer.allocate(u.length + 32).put(u).put(my).put(pc).array(), 32), "AES");
        }

        private byte[] run(int mode, SecretKeySpec k, long number, byte[] text) throws GeneralSecurityException {
            Cipher aes = Cipher.getInstance("AES/GCM/NoPadding");
            aes.init(mode, k, new GCMParameterSpec(128, ByteBuffer.allocate(12).putInt(0).putLong(number).array()));
            return aes.doFinal(text);
        }

        synchronized void write(String json) throws IOException, GeneralSecurityException {
            byte[] b = run(Cipher.ENCRYPT_MODE, mine, sent++, Seal.squeeze(json));
            ByteArrayOutputStream all = new ByteArrayOutputStream(b.length + 4);
            all.write(ByteBuffer.allocate(4).putInt(b.length).array());
            all.write(b);
            wire.getOutputStream().write(all.toByteArray());
            wire.getOutputStream().flush();
        }

        String read() throws IOException, GeneralSecurityException {
            int length = in.readInt();
            if (length < 17 || length > LARGEST) throw new IOException("length");
            byte[] b = new byte[length];
            in.readFully(b);
            return Seal.unsqueeze(run(Cipher.DECRYPT_MODE, its, read++, b));
        }

        void close() { try { wire.close(); } catch (IOException e) { /* gone */ } }
    }

    static boolean isNews(String json) { try { return new JSONObject(json).has("version"); } catch (JSONException e) { return false; } }
}
