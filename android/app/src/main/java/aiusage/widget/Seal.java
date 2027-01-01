package aiusage.widget;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.SecureRandom;
import java.util.Arrays;
import java.util.Base64;
import java.util.zip.GZIPInputStream;
import java.util.zip.GZIPOutputStream;
import javax.crypto.Cipher;
import javax.crypto.Mac;
import javax.crypto.spec.GCMParameterSpec;
import javax.crypto.spec.SecretKeySpec;

/** Opens what the PC sealed. The other half is Phone.cs; docs/phone.md describes the format. */
final class Seal {
    private static final int LARGEST = 1 << 20; // far more than the figures ever are

    private Seal() { }

    static boolean isKey(String key) { return key != null && key.matches("[A-Za-z0-9_-]{22}"); }

    /** The address on ntfy.sh where the figures wait. It doesn't give the key away. */
    static String topic(String key) throws GeneralSecurityException { return topic(key, "topic"); }

    /** "asks-topic" is where what the phone asks for goes. */
    static String topic(String key, String use) throws GeneralSecurityException {
        StringBuilder s = new StringBuilder("aiu");
        for (byte b : derive(key, use, 16)) s.append(String.format("%02x", b));
        return s.toString();
    }

    static String open(String message, String key) throws GeneralSecurityException, IOException {
        byte[] all;
        try { all = Base64.getDecoder().decode(message); } catch (IllegalArgumentException e) { throw new GeneralSecurityException(e); }
        if (all.length < 28) throw new GeneralSecurityException("too short");
        Cipher aes = Cipher.getInstance("AES/GCM/NoPadding");
        aes.init(Cipher.DECRYPT_MODE, new SecretKeySpec(derive(key, "figures", 32), "AES"), new GCMParameterSpec(128, all, 0, 12));
        return unsqueeze(aes.doFinal(all, 12, all.length - 12));
    }

    /** What the phone asks the PC for, in the same form but with a key of its own. */
    static String close(String json, String key) throws GeneralSecurityException, IOException {
        byte[] nonce = new byte[12];
        new SecureRandom().nextBytes(nonce);
        Cipher aes = Cipher.getInstance("AES/GCM/NoPadding");
        aes.init(Cipher.ENCRYPT_MODE, new SecretKeySpec(derive(key, "asks", 32), "AES"), new GCMParameterSpec(128, nonce));
        ByteArrayOutputStream all = new ByteArrayOutputStream();
        all.write(nonce);
        all.write(aes.doFinal(squeeze(json)));
        return Base64.getEncoder().encodeToString(all.toByteArray());
    }

    static byte[] squeeze(String json) throws IOException {
        ByteArrayOutputStream small = new ByteArrayOutputStream();
        try (GZIPOutputStream zip = new GZIPOutputStream(small)) { zip.write(json.getBytes(StandardCharsets.UTF_8)); }
        return small.toByteArray();
    }

    static String unsqueeze(byte[] small) throws IOException {
        ByteArrayOutputStream text = new ByteArrayOutputStream();
        try (GZIPInputStream zip = new GZIPInputStream(new ByteArrayInputStream(small))) {
            byte[] part = new byte[8192];
            for (int n; (n = zip.read(part)) > 0; ) { text.write(part, 0, n); if (text.size() > LARGEST) throw new IOException("too large"); }
        }
        return new String(text.toByteArray(), StandardCharsets.UTF_8);
    }

    /** HKDF with SHA-256 and no salt. One round is enough for 32 bytes. */
    static byte[] derive(String key, String use, int length) throws GeneralSecurityException { return derive(key, use.getBytes(StandardCharsets.US_ASCII), length); }

    static byte[] derive(String key, byte[] use, int length) throws GeneralSecurityException {
        Mac mac = Mac.getInstance("HmacSHA256");
        mac.init(new SecretKeySpec(new byte[32], "HmacSHA256"));
        byte[] base = mac.doFinal(Base64.getUrlDecoder().decode(key));
        mac.init(new SecretKeySpec(base, "HmacSHA256"));
        mac.update(use);
        mac.update((byte) 1);
        return Arrays.copyOf(mac.doFinal(), length);
    }
}
