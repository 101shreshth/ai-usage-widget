using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;

namespace AiUsage;

/// <summary>A phone that hears from this PC while its page is closed.</summary>
public sealed class PushTo
{
    /// <summary>Made from the address, so that the page knows itself in the list.</summary>
    public string Id { get; set; } = "";
    /// <summary>The address and its two keys, encrypted for this Windows account.</summary>
    public string? Where { get; set; }
    /// <summary>Also each step of the task, and not only what needs the user.</summary>
    public bool Steps { get; set; }
}

/// <summary>
/// Notifications for the page on an iPhone, which has no app of its own here. This is Web Push: the page gets an address from
/// the maker of its browser, for an iPhone from Apple, and the PC posts there. The text is encrypted for that one page
/// (RFC 8291), so Apple sees only that something came, and when. No account with Apple is needed. See docs/phone.md.
/// </summary>
public static class PhonePush
{
    private const int MostPhones = 6, Padded = 640;
    /// <summary>A phone names the address itself, so only those of the browser makers are taken.</summary>
    private static readonly string[] Hosts = { "web.push.apple.com", "fcm.googleapis.com", "updates.push.services.mozilla.com" }, Families = { ".push.apple.com", ".push.services.mozilla.com", ".notify.windows.com" };
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(4), Between = TimeSpan.FromSeconds(15), JwtLasts = TimeSpan.FromHours(12);
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly Dictionary<string, (string Token, DateTimeOffset Until)> Tokens = new();

    private sealed record Address(string Endpoint, string Key, string Auth);

    // ---- the phones ----

    /// <summary>What the page needs to turn this on, and the phones that did.</summary>
    internal static object? About(Settings? s) => s?.PhoneKey is null || Paths.ReadOnly ? null : new { key = PublicKey(s), to = s.Pushes.Select(p => p.Id) };

    /// <summary>A phone turns its notifications on or off. Returns what went wrong, or null.</summary>
    internal static async Task<string?> Answer(PhoneAsk a, Settings s)
    {
        if (a.Text("off") is { } gone) { s.Pushes.RemoveAll(p => p.Id == gone); s.Save(); return null; }
        const string odd = "This browser can\u2019t get notifications from your PC.";
        if (a.Text("endpoint") is not { Length: < 1000 } endpoint || !IsKnown(endpoint) || Bytes(a.Text("p256dh")) is not { Length: 65 } key || key[0] != 4 || Bytes(a.Text("auth")) is not { Length: 16 } || !IsPoint(key)) return odd;
        string id = Id(endpoint);
        bool isNew = s.Pushes.RemoveAll(p => p.Id == id) == 0;
        var to = new PushTo { Id = id, Steps = a.Flag("steps") == true, Where = Secret.Protect(JsonSerializer.Serialize(new Address(endpoint, a.Text("p256dh")!, a.Text("auth")!))) };
        // The first one shows the user that it works, and that the address is real.
        if (isNew && !await Post(to, s, "Notifications are on", "This phone now hears when Claude or Codex needs you, and before something runs out.", "on", TimeSpan.FromMinutes(10))) return "The notification didn\u2019t get through. Try again in a minute.";
        s.Pushes.Add(to);
        if (s.Pushes.Count > MostPhones) s.Pushes.RemoveAt(0);
        s.Save();
        return null;
    }

    internal static bool IsKnown(string endpoint) => Uri.TryCreate(endpoint, UriKind.Absolute, out var u) && u.Scheme == "https" && u.IsDefaultPort && u.UserInfo.Length == 0
        && (Hosts.Contains(u.Host) || Families.Any(f => u.Host.EndsWith(f, StringComparison.Ordinal)));

    internal static string Id(string endpoint) => Url(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint))[..6]);

    // ---- what is worth a notification ----

    private static Dictionary<string, string>? _asking;
    private static string? _step, _path;
    private static DateTimeOffset _changedAt, _sentAt;

    /// <summary>Something runs out, or is ready again.</summary>
    internal static void Tell(Settings s, string title, string text) { foreach (var p in s.Pushes.ToList()) _ = Post(p, s, title, text, null, TimeSpan.FromHours(12)); }

    /// <summary>Called every two seconds. Sends when a chat starts to wait for the user, and the steps to phones that want them.</summary>
    internal static void Look(Hub hub, Settings s)
    {
        if (!hub.Ready) return;
        var now = DateTimeOffset.Now;
        var asking = hub.Tasks.Where(t => t.NeedsYou).GroupBy(t => t.Path).ToDictionary(g => g.Key, g => g.First().Title);
        foreach (var t in hub.Tasks.Where(t => t.NeedsYou && _asking?.ContainsKey(t.Path) == false))
            foreach (var p in s.Pushes.ToList()) _ = Post(p, s, t.App + " needs you", t.Title, "task", TimeSpan.FromHours(4));
        bool isFirst = _asking is null;
        _asking = asking;

        var task = hub.Tasks.FirstOrDefault(t => t.IsWorking && t.Steps.Count > 0) ?? hub.Tasks.FirstOrDefault(t => t.Path == _path && t.IsFinished && t.Steps.Count > 0);
        if (task is null || task.NeedsYou) return;
        string step = task.Path + "\n" + Step(task);
        if (isFirst) (_step, _path) = (step, task.IsWorking ? task.Path : null);
        if (step == _step) { _changedAt = default; return; }
        if (_changedAt == default) _changedAt = now;
        // Finishing one step and starting the next are often two changes.
        if (now - _changedAt < Settle || now - _sentAt < Between) return;
        (_step, _path, _changedAt, _sentAt) = (step, task.IsWorking ? task.Path : null, default, now);
        foreach (var p in s.Pushes.Where(p => p.Steps).ToList()) _ = Post(p, s, task.Title, Step(task), "task", TimeSpan.FromMinutes(30));
    }

    private static string Step(TaskView t) => t.IsFinished ? $"Finished, all {t.Steps.Count} steps" : $"Step {t.Number} of {t.Steps.Count}: {t.Steps[Math.Clamp(t.Number - 1, 0, t.Steps.Count - 1)].Text}";

    // ---- sending ----

    /// <param name="tag">A newer one with the same tag takes its place. The phone gets only the last if it was off.</param>
    private static async Task<bool> Post(PushTo to, Settings s, string title, string text, string? tag, TimeSpan keep)
    {
        if (Secret.Read(to.Where) is not { } where || JsonSerializer.Deserialize<Address>(where) is not { } at || Bytes(at.Key) is not { } key || Bytes(at.Auth) is not { } auth) { Forget(to, s); return false; }
        string json = JsonSerializer.Serialize(new { title = Cut(title, 120), text = Cut(text, 200), tag }, Plain);
        for (int time = 0; time < 3; time++)
        {
            if (time > 0) await Task.Delay(TimeSpan.FromSeconds(Links.IsTest ? 1 : 15));
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, Links.At(at.Endpoint)) { Content = new ByteArrayContent(Seal(Encoding.UTF8.GetBytes(json), key, auth)) };
                req.Content.Headers.TryAddWithoutValidation("Content-Encoding", "aes128gcm");
                req.Content.Headers.TryAddWithoutValidation("Content-Type", "application/octet-stream");
                req.Headers.TryAddWithoutValidation("Authorization", Sign(new Uri(at.Endpoint), s));
                req.Headers.TryAddWithoutValidation("TTL", ((int)keep.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture));
                req.Headers.TryAddWithoutValidation("Urgency", "high");
                if (tag is not null) req.Headers.TryAddWithoutValidation("Topic", tag);
                using var res = await Links.Http.SendAsync(req);
                if (res.IsSuccessStatusCode) return true;
                // The user turned it off on the phone, or removed the page.
                if (res.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound) { Forget(to, s); return false; }
                if (res.StatusCode != HttpStatusCode.TooManyRequests && (int)res.StatusCode < 500) return false;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }
        }
        return false;
    }

    private static void Forget(PushTo to, Settings s) { if (s.Pushes.Remove(to)) s.Save(); }

    /// <summary>Encrypts for one page, as RFC 8291 says. Always the same length, so that it doesn't give the text away.</summary>
    internal static byte[] Seal(byte[] text, byte[] key, byte[] auth, ECDiffieHellman? own = null, byte[]? salt = null, int padded = Padded)
    {
        using var mine = own ?? ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using var its = Its(key);
        byte[] from = Point(mine.ExportParameters(false)), shared = mine.DeriveRawSecretAgreement(its.PublicKey);
        salt ??= RandomNumberGenerator.GetBytes(16);
        byte[] both = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, auth, Encoding.ASCII.GetBytes("WebPush: info\0").Concat(key).Concat(from).ToArray());
        byte[] secret = HKDF.DeriveKey(HashAlgorithmName.SHA256, both, 16, salt, Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"));
        byte[] nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, both, 12, salt, Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"));
        byte[] open = new byte[Math.Max(padded, text.Length + 1)], all = new byte[86 + open.Length + 16];
        text.CopyTo(open, 0);
        open[text.Length] = 2; // the end of the text, and of the last part
        salt.CopyTo(all, 0);
        (all[18], all[20]) = (16, 65); // parts of 4096 bytes, and a key of 65
        from.CopyTo(all, 21);
        using var aes = new AesGcm(secret, 16);
        aes.Encrypt(nonce, open, all.AsSpan(86, open.Length), all.AsSpan(86 + open.Length));
        return all;
    }

    private static ECDiffieHellman Its(byte[] key) => ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = key[1..33], Y = key[33..65] } });

    /// <summary>Windows says that the curve isn't supported when a point isn't on it.</summary>
    private static bool IsPoint(byte[] key) { try { using var its = Its(key); return true; } catch (Exception e) when (e is CryptographicException or PlatformNotSupportedException) { return false; } }

    /// <summary>Shows that this comes from the PC that the page chose (RFC 8292). One is used for half a day, as Apple asks not to make them often.</summary>
    private static string Sign(Uri to, Settings s)
    {
        string origin = to.GetLeftPart(UriPartial.Authority), key = PublicKey(s);
        var now = DateTimeOffset.UtcNow;
        if (!Tokens.TryGetValue(origin + key, out var kept) || kept.Until < now.AddHours(1) || kept.Until > now + JwtLasts)
        {
            string text = Url(Encoding.ASCII.GetBytes("{\"typ\":\"JWT\",\"alg\":\"ES256\"}")) + "." + Url(JsonSerializer.SerializeToUtf8Bytes(new { aud = origin, exp = (now + JwtLasts).ToUnixTimeSeconds(), sub = "https://github.com/" + Setup.Repo }, Plain));
            using var sign = ECDsa.Create();
            sign.ImportPkcs8PrivateKey(Convert.FromBase64String(Secret.Read(s.PushKey)!), out _);
            Tokens[origin + key] = kept = (text + "." + Url(sign.SignData(Encoding.ASCII.GetBytes(text), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)), now + JwtLasts);
        }
        return $"vapid t={kept.Token}, k={key}";
    }

    private static (string? Kept, string Key) _public;

    /// <summary>The PC's own key for this. Made when the phone is turned on, and gone when it is turned off.</summary>
    private static string PublicKey(Settings s)
    {
        if (s.PushKey is not null && _public.Kept == s.PushKey) return _public.Key;
        using var pair = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        if (Secret.Read(s.PushKey) is { } old) pair.ImportPkcs8PrivateKey(Convert.FromBase64String(old), out _);
        else { s.PushKey = Secret.Protect(Convert.ToBase64String(pair.ExportPkcs8PrivateKey())); s.Pushes.Clear(); s.Save(); }
        _public = (s.PushKey, Url(Point(pair.ExportParameters(false))));
        return _public.Key;
    }

    private static byte[] Point(ECParameters p) => new byte[] { 4 }.Concat(p.Q.X!).Concat(p.Q.Y!).ToArray();
    private static string Cut(string s, int most) => s.Length <= most ? s : s[..(char.IsHighSurrogate(s[most - 2]) ? most - 2 : most - 1)].TrimEnd() + "\u2026";
    private static string Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static byte[]? Bytes(string? s)
    {
        if (s is null || s.Length > 200) return null;
        try { return Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/').TrimEnd('=') + new string('=', (4 - s.TrimEnd('=').Length % 4) % 4)); } catch (FormatException) { return null; }
    }
}
