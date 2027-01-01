using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace AiUsage;

/// <summary>
/// Sends the figures to the user's phone. They are encrypted here with a key that only the QR code holds, and wait on
/// ntfy.sh, a free message service, until the phone fetches them. PhoneLine.cs is the other way: what the phone asks for, and
/// a line over the user's own Wi-Fi. See docs/phone.md.
/// </summary>
public static class Phone
{
    internal const string Relay = "https://ntfy.sh/";
    private const string Page = "https://101shreshth.github.io/ai-usage-widget/phone/#";
    private const int Largest = 4096; // ntfy.sh turns longer messages into files
    private static readonly TimeSpan WhenChanged = TimeSpan.FromMinutes(10), Always = TimeSpan.FromHours(1), AtWork = TimeSpan.FromMinutes(20);
    /// <summary>
    /// ntfy.sh takes 250 messages a day. Steps are sent as they happen, from a store of 100 messages that gains one every
    /// 12 minutes, so no 24 hours ever hold more than 220. On a very busy day the steps then arrive a few minutes late.
    /// That a task needs the user doesn't wait for anything, and has 20 more.
    /// </summary>
    private const int Store = 100, ForAsking = 20;
    private static readonly TimeSpan Gain = TimeSpan.FromMinutes(12), Settle = TimeSpan.FromSeconds(4), Between = TimeSpan.FromSeconds(15), BetweenDirect = TimeSpan.FromMinutes(5), BetweenAsking = TimeSpan.FromSeconds(3);
    private static double _left = Store;
    private static DateTimeOffset _leftAt, _taskChangedAt;
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private static DateTimeOffset _next;
    private static string? _last, _lastNews;
    private static HashSet<string> _lastAsking = new();
    private static bool _busy;

    /// <summary>A phone is on the line over the Wi-Fi, so the messages on ntfy.sh can wait for when it is out.</summary>
    internal static bool IsDirect;
    /// <summary>What the phones asked for lately, so that each can tell its user that it was done, or what went wrong.</summary>
    internal static readonly List<(string Id, string? Wrong, string? Open, DateTimeOffset At)> Heard = new();
    /// <summary>The Windows messages shown lately. The phone shows them too.</summary>
    internal static readonly List<(DateTimeOffset At, string Title, string Text)> Told = new();
    internal static Settings? Mine;

    public static DateTimeOffset? SentAt { get; private set; }
    public static bool Failed { get; private set; }

    public static string NewKey() => Url(RandomNumberGenerator.GetBytes(16));

    /// <summary>What the QR code opens. The part after # stays on the phone: browsers never send it.</summary>
    public static string Address(string key) => Page + key;

    /// <summary>
    /// Whether a task moved on and the phone should hear it now. It waits a few seconds first, because finishing one step
    /// and starting the next are often two changes. Cheap enough to ask every two seconds.
    /// </summary>
    public static bool HasNews(Hub hub)
    {
        if (!hub.Ready || _busy) return false;
        var now = DateTimeOffset.Now;
        if (News(hub) == _lastNews) { _taskChangedAt = default; return false; }
        if (_taskChangedAt == default) _taskChangedAt = now;
        if (!Asking(hub).IsSubsetOf(_lastAsking)) return !(now - SentAt < BetweenAsking) && !(Failed && now < _next) && Left(now) >= 1 - ForAsking;
        return now - _taskChangedAt >= Settle && !(now - SentAt < (IsDirect ? BetweenDirect : Between)) && !(Failed && now < _next) && Left(now) >= 1;
    }

    private static double Left(DateTimeOffset now)
    {
        if (_leftAt != default) _left = Math.Min(Store, _left + (now - _leftAt) / Gain);
        _leftAt = now;
        return _left;
    }

    /// <summary>The chats at work and how far each one is. A chat that stops leaves this text, so its end is sent too.</summary>
    private static string AtWorkOn(Hub hub) =>
        string.Join('\n', hub.Tasks.Where(t => t.IsWorking).Take(MostTasks).Select(t => $"{t.Path}|{t.Title}|{t.NeedsYou}|{string.Join('|', t.Steps.Select(s => $"{(int)s.State}{s.Text}"))}"));

    /// <summary>The chats that wait for the user.</summary>
    private static HashSet<string> Asking(Hub hub) => hub.Tasks.Where(t => t.IsWorking).Take(MostTasks).Where(t => t.NeedsYou).Select(t => t.Path).ToHashSet();

    /// <summary>What the phone should hear at once: a step, or that something runs out.</summary>
    private static string News(Hub hub) => AtWorkOn(hub) + "\n" + (Told.Count > 0 ? Told[^1].Title + Told[^1].At.Ticks : "");

    /// <summary>
    /// Sends when a task moved on (see HasNews), when the figures changed, at most every 10 minutes, and now and then
    /// without a change so that the phone can tell the PC is on.
    /// </summary>
    public static async Task Send(Hub hub, string? key, bool isAsked = false)
    {
        var now = DateTimeOffset.Now;
        if (key is null || Paths.ReadOnly || !hub.Ready || _busy) return;
        bool isNews = isAsked || HasNews(hub);
        if (!isNews && (now < _next || Left(now) < 1)) return;
        string figures = Json(hub, now, false), tasks = AtWorkOn(hub), news = News(hub);
        var asking = Asking(hub);
        if (!isNews && figures == _last && now - SentAt < (tasks.Length > 0 ? AtWork : Always)) return;
        _busy = true;
        try
        {
            string body = "";
            for (int cut = 0; cut <= 3 && (cut == 0 || body.Length > Largest); cut++) body = Seal(Json(hub, now, true, cut), key);
            _left = Left(now) - 1;
            await Post(body, key);
            (_last, _lastNews, _lastAsking, SentAt, Failed, _next) = (figures, news, asking, now, false, now + WhenChanged);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            (Failed, _next) = (true, now + (e is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } ? Always : TimeSpan.FromMinutes(5)));
        }
        finally { _busy = false; }
    }

    /// <summary>Tells the phones to forget the figures. A phone that is off hears it when it next looks.</summary>
    public static async Task Stop(string key)
    {
        (_last, _lastNews, _lastAsking, SentAt, Failed, _next) = (null, null, new(), null, false, default);
        Heard.Clear();
        try { await Post(Seal(Off(), key), key); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { } // the old figures are gone from ntfy.sh within 12 hours
    }

    internal static string Off() => $"{{\"version\":1,\"at\":\"{At(DateTimeOffset.Now)}\",\"off\":true}}";

    private static async Task Post(string body, string key)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, Links.At(Relay + Topic(key, "topic"))) { Content = new StringContent(body) };
        req.Headers.TryAddWithoutValidation("User-Agent", Setup.UserAgent);
        req.Headers.TryAddWithoutValidation("Firebase", "no"); // only the page asks for it, so it needs to go nowhere else
        using var res = await Links.Http.SendAsync(req);
        res.EnsureSuccessStatusCode();
    }

    /// <summary>An address on ntfy.sh. It doesn't give the key away.</summary>
    internal static string Topic(string key, string use) => "aiu" + Convert.ToHexString(Derive(key, use, 16)).ToLowerInvariant();

    private static byte[] Derive(string key, string use, int length) => Derive((key, Encoding.ASCII.GetBytes(use)), length);

    internal static byte[] Derive((string Key, byte[] Use) from, int length) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, Convert.FromBase64String(from.Key.Replace('-', '+').Replace('_', '/') + "=="), length, null, from.Use);

    private static string Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Squeezed, then encrypted with AES-256-GCM: 12 bytes of nonce, the text, 16 bytes of tag.</summary>
    private static string Seal(string json, string key)
    {
        byte[] text = Squeeze(json), all = new byte[12 + text.Length + 16];
        var nonce = all.AsSpan(0, 12);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(Derive(key, "figures", 32), 16);
        aes.Encrypt(nonce, text, all.AsSpan(12, text.Length), all.AsSpan(12 + text.Length));
        return Convert.ToBase64String(all);
    }

    internal static byte[] Squeeze(string json)
    {
        using var small = new MemoryStream();
        using (var zip = new GZipStream(small, CompressionLevel.SmallestSize)) zip.Write(Encoding.UTF8.GetBytes(json));
        return small.ToArray();
    }

    internal static string Unsqueeze(byte[] text)
    {
        using var zip = new GZipStream(new MemoryStream(text), CompressionMode.Decompress);
        using var all = new MemoryStream();
        var part = new byte[8192];
        for (int n; (n = zip.Read(part)) > 0;) { all.Write(part, 0, n); if (all.Length > 1 << 20) throw new InvalidDataException("too large"); }
        return Encoding.UTF8.GetString(all.ToArray());
    }

    /// <summary>Opens what a phone sealed, in the same form.</summary>
    internal static string Open(string message, string key, string use)
    {
        byte[] all = Convert.FromBase64String(message);
        if (all.Length < 29) throw new CryptographicException("too short");
        byte[] text = new byte[all.Length - 28];
        using var aes = new AesGcm(Derive(key, use, 32), 16);
        aes.Decrypt(all.AsSpan(0, 12), all.AsSpan(12, text.Length), all.AsSpan(12 + text.Length), text);
        return Unsqueeze(text);
    }

    private static string? At(DateTimeOffset? t) => t?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private const int MostTasks = 3; // as many as the widget shows

    private static string Cut(string s, int most) => s.Length <= most ? s : s[..(char.IsHighSurrogate(s[most - 2]) ? most - 2 : most - 1)].TrimEnd() + "\u2026";

    /// <summary>The chats on the widget: their names, their steps, and the one they are on. Nothing else from them is sent.</summary>
    private static object Tasks(Hub hub, int cut, bool isDirect)
    {
        int most = isDirect ? 200 : cut < 2 ? 20 : 7, letters = cut < 2 ? 120 : 60;
        return hub.Tasks.Take(isDirect ? 20 : MostTasks).Select((t, i) =>
        {
            // A long plan, or one that has to be short, is sent from the step before the current one.
            int from = t.Steps.Count <= most ? 0 : Math.Clamp(t.Number - 2, 0, t.Steps.Count - most);
            bool hasSteps = t.Steps.Count > 0 && (cut < 3 || i == 0);
            return new
            {
                title = Cut(t.Title, letters), app = t.App, slot = t.Slot,
                state = t.NeedsYou ? "asks" : t.IsWorking ? "works" : t.Steps.Count > 0 && !t.IsFinished ? "paused" : "done",
                doing = isDirect && t.IsWorking && t.Activity.Length > 0 ? t.Activity : null,
                started = At(t.Started), last = t.IsWorking ? null : At(t.Last),
                step = t.Steps.Count > 0 ? t.Number : (int?)null, count = t.Steps.Count > 0 ? t.Steps.Count : (int?)null, done = t.Steps.Count > 0 ? t.DoneCount : (int?)null,
                from = hasSteps && from > 0 ? from : (int?)null,
                steps = hasSteps ? t.Steps.Skip(from).Take(most).Select(s => new { text = Cut(s.Text, letters), state = s.State switch { StepState.Done => "done", StepState.Current => "now", _ => null } }) : null,
            };
        });
    }

    private static (DateTimeOffset At, int Day, int Cut, JsonElement Tokens, JsonElement? Costs) _counted;

    /// <summary>The name a phone uses for a service when it asks for something.</summary>
    internal static string Ref(LinkConfig l) => l.Id[..Math.Min(8, l.Id.Length)];

    /// <summary>
    /// Everything on the tabs, and with a time also the tasks. A higher cut leaves more out, for when it gets too long for
    /// ntfy.sh. Over the Wi-Fi there is room for all of it, and for what the phone needs to add a service.
    /// </summary>
    public static string Json(Hub hub, DateTimeOffset now, bool withTime, int cut = 0, bool isDirect = false)
    {
        object[] Limits(ProviderView v) => v.Limits.Select(l => (object)new
        {
            name = Pace.Title(l), used = Math.Round(l.Percent), resets = At(l.ResetsAt), hours = l.Length?.TotalHours, detail = l.Detail,
            state = Pace.Of(l, now) is var s && s != Standing.Fine ? s.ToString().ToLowerInvariant() : null, head = Pace.Head(v, l, now, true), runsOut = At(Pace.RunsOut(l, now)),
        }).ToArray();
        // The tokens of 30 days take a moment to add up, and they only change when the logs have been read again.
        if (_counted.At != hub.UpdatedAt || _counted.Day != now.DayOfYear || _counted.Cut != cut || _counted.Tokens.ValueKind == JsonValueKind.Undefined)
            _counted = (hub.UpdatedAt, now.DayOfYear, cut, JsonSerializer.SerializeToElement(Tokens(hub, now, cut), Options), Costs(hub, cut) is { } c ? JsonSerializer.SerializeToElement(c, Options) : null);
        bool isNew(DateTimeOffset t, double minutes) => now - t < TimeSpan.FromMinutes(minutes);
        var heard = Heard.Where(h => isNew(h.At, 10)).TakeLast(6).Select(h => new { id = h.Id, wrong = h.Wrong, open = isDirect ? h.Open : null }).ToList();
        var told = Told.Where(t => isNew(t.At, 360)).TakeLast(cut > 1 ? 1 : 3).Select(t => new { at = At(t.At), title = t.Title, text = t.Text }).ToList();
        return JsonSerializer.Serialize(new
        {
            version = 1,
            at = withTime ? At(now) : null,
            tasks = withTime || isDirect ? Tasks(hub, cut, isDirect) : null,
            moreTasks = withTime && !isDirect && hub.Tasks.Count > MostTasks ? hub.Tasks.Count - MostTasks : (int?)null,
            heard = (withTime || isDirect) && heard.Count > 0 ? heard : null,
            told = (withTime || isDirect) && told.Count > 0 ? told : null,
            push = isDirect ? null : PhonePush.About(Mine), // only the page asks for it, and it is never on the line
            settings = Mine is { PhoneOnlyLooks: false } mine ? new { alerts = mine.Alerts, tasks = mine.ShowTasks } : null,
            limits = hub.Views.Where(v => v.Tab == Tab.Overview).Select(v => new
            {
                name = v.Name, slot = v.Slot, plan = v.Plan.Length > 0 ? v.Plan : null, missing = v.Limits.Count == 0 && v.Link is null ? true : (bool?)null, limits = Limits(v),
                id = v.Link is { } link ? Ref(link) : null, code = v.Link is { } l ? KindInfo.Of(l.Kind).Code : null, budget = v.Link?.Limit, period = v.Link?.Kind == LinkKind.Counter ? v.Link.Period : null,
                value = v.Big, unit = v.BigUnit, problem = v.IsProblem ? v.Note ?? "Needs a look" : null,
            }),
            tokens = _counted.Tokens,
            services = hub.Views.Where(v => v.Tab is Tab.Credits or Tab.Api).Take(cut == 3 ? 4 : cut == 2 ? 8 : 40).Select(v => new
            {
                name = v.Name, slot = v.Slot, kind = v.Tab == Tab.Api ? "costs" : "credits", value = v.Big, unit = v.BigUnit, needsFix = v.IsProblem ? true : (bool?)null, limits = Limits(v),
                id = v.Link is { } link ? Ref(link) : null, code = v.Link is { } l ? KindInfo.Of(l.Kind).Code : null, budget = v.Link?.Limit, problem = v.IsProblem ? v.Note ?? "Needs a look" : null, refused = v.IsRefused ? true : (bool?)null,
                uses = cut < 2 && v.Uses.Count > 0 ? Uses(v, now, cut) : null,
            }),
            costs = _counted.Costs,
            kinds = isDirect && Mine?.PhoneOnlyLooks != true ? Kinds : null,
            wispr = isDirect && File.Exists(Paths.WisprFlow) && !hub.LinkList.Any(l => l.Kind == LinkKind.WisprFlow) ? true : (bool?)null,
        }, Options);
    }

    private static object Tokens(Hub hub, DateTimeOffset now, int cut)
    {
        var first = now.Date.AddDays(-29);
        var month = hub.Tokens(new DateTimeOffset(first));
        object Period(int days)
        {
            long from = new DateTimeOffset(now.Date.AddDays(1 - days)).ToUnixTimeSeconds();
            var list = month.Where(r => r.Unix >= from).ToList();
            var usd = list.Select(r => Prices.Parts(r)).Where(p => p is not null).Select(p => p!.Value).ToList();
            return new
            {
                usd = Math.Round(list.Sum(r => Prices.Cost(r) ?? 0), 2),
                models = list.GroupBy(r => Fmt.Model(r.Model)).Select(g => new { name = g.Key, tokens = g.Sum(r => r.Fresh), usd = g.All(r => Prices.Cost(r) is null) ? (double?)null : Math.Round(g.Sum(r => Prices.Cost(r) ?? 0), 2) })
                    .OrderByDescending(m => m.tokens).Take(cut == 3 ? 1 : cut == 2 ? 3 : 8),
                // New text read, text written, saved to read again, and read again: as on the Tokens tab.
                kinds = cut > 1 || list.Count == 0 ? null : new[] { (list.Sum(r => r.Input), usd.Sum(p => p.Read)), (list.Sum(r => r.Output), usd.Sum(p => p.Wrote)), (list.Sum(r => r.Write5m + r.Write1h), usd.Sum(p => p.Saved)), (list.Sum(r => r.CacheRead), usd.Sum(p => p.Again)) }
                    .Select(k => new[] { k.Item1, Math.Round(k.Item2, 2) }),
            };
        }
        return new
        {
            firstDay = first.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            series = hub.Views.Where(v => month.Any(r => r.Provider == v.Id)).Select(v =>
            {
                long[] hours = new long[24], days = new long[30];
                foreach (var r in month.Where(r => r.Provider == v.Id))
                {
                    var at = DateTimeOffset.FromUnixTimeSeconds(r.Unix).ToLocalTime();
                    days[Math.Clamp((at.Date - first).Days, 0, 29)] += r.Fresh;
                    if (at.Date == now.Date) hours[at.Hour] += r.Fresh;
                }
                return new { name = v.Name, slot = v.Slot, hours, days };
            }),
            today = Period(1), week = Period(7), month = Period(30),
        };
    }

    private static List<(string Name, string? From, double Sum)> TakeMost(IEnumerable<(string Name, string? From, double Sum)> rows, int most)
    {
        var all = rows.Where(r => r.Sum > 0).OrderByDescending(r => r.Sum).ToList();
        return all.Count <= most ? all : all.Take(most - 1).Append(($"{all.Count - most + 1} others", null, all.Skip(most - 1).Sum(r => r.Sum))).ToList();
    }

    /// <summary>The credits used on each of the last 30 days, and what used the most.</summary>
    private static object Uses(ProviderView v, DateTimeOffset now, int cut)
    {
        var first = now.Date.AddDays(-29);
        var days = new double[30];
        foreach (var u in v.Uses) if ((u.At.LocalDateTime.Date - first).Days is >= 0 and < 30 and var i) days[i] += u.Credits;
        return new
        {
            days = days.Select(d => Math.Round(d, 1)),
            top = TakeMost(v.Uses.GroupBy(u => Fmt.Model(u.Name)).Select(g => (g.Key, (string?)null, g.Sum(u => u.Credits))), cut > 0 ? 3 : 5).Select(r => new { name = r.Name, credits = Math.Round(r.Sum, 1) }),
        };
    }

    /// <summary>The money the linked APIs say was spent, for each of the last 31 days. They count their days in UTC.</summary>
    private static object? Costs(Hub hub, int cut)
    {
        var all = hub.Views.Where(v => v.Tab == Tab.Api).ToList();
        var shown = all.Where(v => v.Spend is not null).ToList();
        if (shown.Count == 0 || cut > 1) return null;
        var today = DateTime.UtcNow.Date;
        var first = today.AddDays(-30);
        object Period(DateTime from)
        {
            var recs = shown.SelectMany(v => v.Spend!.Where(r => r.Day >= from && r.Day <= today).Select(r => (v.Name, Rec: r))).ToList();
            return new
            {
                usd = Math.Round(recs.Sum(r => r.Rec.Usd), 2),
                models = TakeMost(recs.GroupBy(r => (r.Name, Model: Fmt.Model(r.Rec.Model))).Select(g => (g.Key.Model, (string?)g.Key.Name, g.Sum(r => r.Rec.Usd))), cut > 0 ? 3 : 6).Select(r => new { name = r.Name, from = r.From, usd = Math.Round(r.Sum, 2) }),
            };
        }
        var apart = all.Where(v => v.Spend is null && v.MonthUsd is not null).ToList();
        return new
        {
            firstDay = first.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            series = shown.Select(v =>
            {
                var days = new double[31];
                foreach (var r in v.Spend!) if ((r.Day - first).Days is >= 0 and < 31 and var i) days[i] += r.Usd;
                return new { name = v.Name, slot = v.Slot, days = days.Select(d => Math.Round(d, 2)) };
            }),
            month = Period(new DateTime(today.Year, today.Month, 1)), week = Period(today.AddDays(-6)), days30 = Period(today.AddDays(-29)),
            apart = apart.Count > 0 ? new { names = string.Join(" and ", apart.Select(v => v.Name)), usd = Math.Round(apart.Sum(v => v.MonthUsd!.Value), 2) } : null,
        };
    }

    /// <summary>The services a phone can add. Your own figures need a file on the PC, so they are left out.</summary>
    private static readonly object Kinds = KindInfo.All.Where(k => k.Kind != LinkKind.Feed).Select(k => new
    {
        code = k.Code, title = k.Title, about = k.About, needs = k.Needs, keys = k.NeedsKey ? k.KeyLabel.Split('|') : null, limit = k.LimitLabel.Length > 0 ? k.LimitLabel : null, page = k.KeyPage, step = k.KeyStep.Length > 0 ? k.KeyStep : null,
    }).ToArray();
}
