using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace AiUsage;

public enum LinkKind { Counter, OpenRouter, OpenAi, ClaudeApi, DeepSeek, Feed, Higgsfield, HiggsfieldApi, WisprFlow, ElevenLabs, HeyGen, Runway, Fal, Deepgram }

/// <summary>An LLM the user linked by hand. Keys are encrypted for this Windows user only.</summary>
public sealed class LinkConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    [JsonConverter(typeof(JsonStringEnumConverter))] public LinkKind Kind { get; set; }
    public string Name { get; set; } = "";
    public string? KeyProtected { get; set; }
    public string? Source { get; set; }
    public double? Limit { get; set; }
    public string Period { get; set; } = "day";
    public List<long> Taps { get; set; } = new();

    /// <summary>Copies everything but the identity. True when the figures have to be read again.</summary>
    public bool TakeFrom(LinkConfig o)
    {
        bool isNew = (Name, KeyProtected, Source, Limit, Period) != (o.Name, o.KeyProtected, o.Source, o.Limit, o.Period) || !Taps.SequenceEqual(o.Taps);
        (Name, KeyProtected, Source, Limit, Period, Taps) = (o.Name, o.KeyProtected, o.Source, o.Limit, o.Period, o.Taps.ToList());
        return isNew;
    }

    /// <summary>Set when reading renewed a sign-in, so that the new one gets saved.</summary>
    [JsonIgnore] public bool IsChanged { get; set; }

    [JsonIgnore]
    public string? Key
    {
        get => Secret.Read(KeyProtected);
        set => KeyProtected = Secret.Protect(value);
    }
}

/// <summary>Text that only this Windows account on this PC can read back.</summary>
public static class Secret
{
    public static string? Protect(string? text) => string.IsNullOrEmpty(text) ? null
        : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser));

    public static string? Read(string? kept)
    {
        if (kept is null) return null;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(kept), null, DataProtectionScope.CurrentUser)); }
        catch (CryptographicException) { return null; }
        catch (FormatException) { return null; }
    }
}

/// <param name="Code">The name used on the command line.</param>
/// <param name="KeyPage">Where the service hands out its keys.</param>
/// <param name="KeyStep">What to do on that page, in one or two sentences.</param>
/// <param name="Words">Other words people may search for.</param>
public sealed record KindInfo(LinkKind Kind, string Code, Tab Tab, string Title, string About, string KeyLabel = "", string LimitLabel = "", string? Name = null, string? KeyPage = null, string KeyStep = "", string Words = "")
{
    private const string Budget = "Monthly budget in $", PlanCredits = "Credits your plan gives each month";

    public static readonly KindInfo[] All =
    {
        new(LinkKind.Higgsfield, "higgsfield", Tab.Credits, "Higgsfield", "Credits left on your plan, and what used them", LimitLabel: PlanCredits, Words: "video image soul cinema"),
        new(LinkKind.WisprFlow, "wispr-flow", Tab.Credits, "Wispr Flow", "Words dictated this week", Words: "whisper dictation voice typing"),
        new(LinkKind.ElevenLabs, "elevenlabs", Tab.Credits, "ElevenLabs", "Credits used and left, and when they start over", "API key", KeyPage: "https://elevenlabs.io/app/settings/api-keys",
            KeyStep: "Create an API key. If you restrict it, allow User: Read.", Words: "eleven labs voice speech audio"),
        new(LinkKind.HeyGen, "heygen", Tab.Credits, "HeyGen", "Credits or balance left", "API key", KeyPage: "https://platform.heygen.com/api-keys", KeyStep: "Create an API key.", Words: "avatar video"),
        new(LinkKind.Runway, "runway", Tab.Credits, "Runway API", "Credits left, and which models used them", "API key", PlanCredits, KeyPage: "https://dev.runwayml.com",
            KeyStep: "Open your project, then API Keys, and create one. You need the Admin or Developer role.", Words: "runwayml gen video"),

        new(LinkKind.HiggsfieldApi, "higgsfield-api", Tab.Api, "Higgsfield API", "Money spent each day. Separate from your plan\u2019s credits", "Key ID|Key secret", Budget, KeyPage: "https://console.higgsfield.ai",
            KeyStep: "Sign in and create an API key. It has two parts: an ID and a secret.", Words: "video image"),
        new(LinkKind.OpenAi, "openai-api", Tab.Api, "OpenAI API", "Money spent each day with your API keys", "Admin key", Budget, KeyPage: "https://platform.openai.com/settings/organization/admin-keys",
            KeyStep: "Create an admin key. An ordinary API key can\u2019t see costs. Only an owner of the organization can make one.", Words: "chatgpt gpt codex"),
        new(LinkKind.ClaudeApi, "claude-api", Tab.Api, "Claude API", "Money spent each day with your API keys", "Admin key", Budget, KeyPage: "https://platform.claude.com/settings/admin-keys",
            KeyStep: "Create an admin key. An ordinary API key can\u2019t see costs. You need the admin role in an organization. Accounts for one person can\u2019t make this key until they set one up.", Words: "anthropic console"),
        new(LinkKind.Fal, "fal", Tab.Api, "fal", "Money spent each day, and the balance left", "API key", Budget, KeyPage: "https://fal.ai/dashboard/keys",
            KeyStep: "Create a key and choose the BILLING preset. Other keys can\u2019t see costs.", Words: "fal.ai flux image video"),
        new(LinkKind.OpenRouter, "openrouter", Tab.Api, "OpenRouter", "Money spent this month, and what is left on your key", "API key", KeyPage: "https://openrouter.ai/settings/keys", KeyStep: "Use the key whose spending you want to see, or create one.", Words: "open router"),
        new(LinkKind.DeepSeek, "deepseek", Tab.Api, "DeepSeek", "Balance left", "API key", KeyPage: "https://platform.deepseek.com/api_keys", KeyStep: "Create an API key.", Words: "deep seek"),
        new(LinkKind.Deepgram, "deepgram", Tab.Api, "Deepgram", "Balance left", "API key", KeyPage: "https://console.deepgram.com", KeyStep: "Open API Keys and create one with the Admin or Owner role. Member keys can\u2019t see the balance.", Words: "deep gram voice speech"),

        new(LinkKind.Counter, "counter", Tab.Overview, "Message counter", "For Gemini, Grok, Perplexity and others: tap + for each message", LimitLabel: "Messages allowed", Name: "Gemini",
            Words: "gemini google grok xai perplexity copilot microsoft cursor mistral meta llama poe manus kimi qwen notebooklm windsurf midjourney suno"),
        new(LinkKind.Feed, "feed", Tab.Overview, "Your own figures", "For developers: from a JSON file or web address", Name: "My service", Words: "json custom script developer url"),
    };

    public bool NeedsKey => KeyLabel.Length > 0;
    public string DefaultName => Name ?? Title;
    /// <summary>What the user has to have at hand.</summary>
    public string Needs => NeedsKey ? KeyLabel == "Admin key" ? "Admin key" : "API key" : Kind switch { LinkKind.Higgsfield => "Sign in", LinkKind.WisprFlow => "One click", LinkKind.Counter => "By hand", _ => "" };
    public static KindInfo Of(LinkKind k) => All.First(i => i.Kind == k);

    /// <summary>True when every word typed starts a word of the title, the description or the search words.</summary>
    public bool Matches(string typed)
    {
        var mine = $"{Title} {About} {Words}".Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return typed.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(t => mine.Any(m => m.StartsWith(t, StringComparison.CurrentCultureIgnoreCase)))
            || Title.Replace(" ", "").StartsWith(typed.Replace(" ", ""), StringComparison.CurrentCultureIgnoreCase);
    }
}

/// <summary>A failure the user can read and act on.</summary>
public sealed class LinkException(string message) : Exception(message)
{
    /// <summary>The key or sign-in was turned down, as opposed to the service being unreachable.</summary>
    public bool IsRefused { get; init; }
}

public static partial class Links
{
    public static List<LinkConfig> Load() => TryLoad() ?? new();

    /// <summary>Null when the file can't be read just now.</summary>
    public static List<LinkConfig>? TryLoad()
    {
        try { return JsonSerializer.Deserialize<List<LinkConfig>>(File.ReadAllText(Paths.Links)); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public static void Save(List<LinkConfig> links)
    {
        Directory.CreateDirectory(Paths.Data);
        string next = Paths.Links + ".tmp"; // written whole before it takes the old one's place
        File.WriteAllText(next, JsonSerializer.Serialize(links, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(next, Paths.Links, true);
    }

    /// <summary>Never throws: a failure becomes a readable note on the card.</summary>
    public static async Task<ProviderView> Read(LinkConfig c, List<UsageRec>? feedTokens = null)
    {
        var v = new ProviderView { Id = c.Id, Name = c.Name, Link = c, Tab = KindInfo.Of(c.Kind).Tab, ReadAt = DateTimeOffset.Now };
        try
        {
            switch (c.Kind)
            {
                case LinkKind.Counter: Counter(c, v); break;
                case LinkKind.OpenRouter: await OpenRouter(c, v); break;
                case LinkKind.OpenAi: await OpenAi(c, v); break;
                case LinkKind.ClaudeApi: await ClaudeApi(c, v); break;
                case LinkKind.DeepSeek: await DeepSeek(c, v); break;
                case LinkKind.Feed: await Feed(c, v, feedTokens); break;
                case LinkKind.Higgsfield: await Higgsfield.Read(c, v); break;
                case LinkKind.HiggsfieldApi: await HiggsfieldApi(c, v); break;
                case LinkKind.WisprFlow: await WisprFlow(v); break;
                case LinkKind.ElevenLabs: await ElevenLabs(c, v); break;
                case LinkKind.HeyGen: await HeyGen(c, v); break;
                case LinkKind.Runway: await Runway(c, v); break;
                case LinkKind.Fal: await Fal(c, v); break;
                case LinkKind.Deepgram: await Deepgram(c, v); break;
            }
        }
        catch (LinkException e) { (v.Note, v.IsProblem, v.IsRefused) = (e.Message, true, e.IsRefused); }
        catch (HttpRequestException) { (v.Note, v.IsProblem) = ("Couldn't connect. Check your internet connection.", true); }
        catch (OperationCanceledException) { (v.Note, v.IsProblem) = ("No answer after 20 seconds. It will try again.", true); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        { (v.Note, v.IsProblem) = ("The reply wasn't in the expected format.", true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { (v.Note, v.IsProblem) = ("Couldn't open that file.", true); }
        return v;
    }

    // ---- counter ----

    public static TimeSpan LengthOf(string period) => period switch
    {
        "5h" => TimeSpan.FromHours(5), "week" => TimeSpan.FromDays(7), "month" => TimeSpan.FromDays(30), _ => TimeSpan.FromDays(1),
    };

    private static void Counter(LinkConfig c, ProviderView v)
    {
        var now = DateTimeOffset.Now;
        var length = LengthOf(c.Period);
        DateTimeOffset start;
        if (c.Period == "5h")
        {
            // A new five-hour window opens with the first message after the last one closed.
            start = now;
            DateTimeOffset? open = null;
            foreach (long t in c.Taps.Order())
            {
                var at = DateTimeOffset.FromUnixTimeSeconds(t);
                if (open is null || at >= open + length) open = at;
            }
            if (open is { } o && now < o + length) start = o;
        }
        else
        {
            var today = now.Date;
            var day = c.Period switch
            {
                "week" => today.AddDays(-(((int)today.DayOfWeek + 6) % 7)),
                "month" => new DateTime(today.Year, today.Month, 1),
                _ => today,
            };
            start = new DateTimeOffset(day);
            length = (c.Period == "month" ? new DateTimeOffset(day.AddMonths(1)) : new DateTimeOffset(day + length)) - start;
        }
        int used = c.Taps.Count(t => t >= start.ToUnixTimeSeconds());
        string label = c.Period switch { "5h" => "5-hour", "week" => "Weekly", "month" => "Monthly", _ => "Daily" };
        if (c.Limit is > 0 and var limit)
            v.Limits.Add(new LimitWindow { Label = label, Percent = 100.0 * used / limit, ResetsAt = start + length, Length = length, Detail = $"{used} of {limit:0}" });
        else
            v.Headline = $"{used} messages, {label.ToLowerInvariant()} count";
        v.Plan = "Counted by you";
    }

    // ---- open format, so any tool can join in ----

    private static async Task Feed(LinkConfig c, ProviderView v, List<UsageRec>? tokens)
    {
        string source = c.Source ?? throw new LinkException("No file or address is set.");
        JsonElement d;
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            if (uri!.Scheme == "http" && !uri.IsLoopback) throw new LinkException("Use an https address, or one on this PC.");
            d = await Get(source);
        }
        else
        {
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(source));
            d = doc.RootElement.Clone();
            v.ReadAt = File.GetLastWriteTimeUtc(source);
        }
        v.Plan = Text(d, "plan") ?? "";
        v.Headline = Text(d, "text");
        if (d.TryGetProperty("credits", out var credits) && Number(credits, "left") is { } left)
        {
            string unit = Text(credits, "unit") ?? "credits";
            bool isMoney = unit == "$";
            (v.Big, v.BigUnit) = (isMoney ? Fmt.Money(left) : Fmt.Count(left), isMoney ? "left" : unit + " left");
            v.Tab = Tab.Credits;
        }
        foreach (var u in Items(d, "uses"))
            if (DateTimeOffset.TryParse(Text(u, "time"), CultureInfo.InvariantCulture, out var at))
                v.Uses.Add(new UseRec(at, Text(u, "name") ?? c.Name, Number(u, "credits") ?? 0));
        if (d.TryGetProperty("spend", out _))
        {
            Spent(c, v, Items(d, "spend").Where(s => DateTimeOffset.TryParse(Text(s, "time"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _))
                .Select(s => new SpendRec(DateTimeOffset.Parse(Text(s, "time")!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).UtcDateTime.Date, Text(s, "model") ?? c.Name, Number(s, "usd") ?? 0))
                .Where(s => s.Day >= SpendFrom.UtcDateTime.Date).ToList());
            v.Tab = Tab.Api;
        }
        v.Tab = Text(d, "tab") switch { "overview" => Tab.Overview, "credits" => Tab.Credits, "api" => Tab.Api, _ => v.Tab };
        if (d.TryGetProperty("limits", out var limits))
            foreach (var l in limits.EnumerateArray())
            {
                double? used = Number(l, "used"), max = Number(l, "limit");
                double? pct = Number(l, "percent") ?? (max is > 0 && used is not null ? 100 * used / max : null);
                if (pct is null) continue;
                v.Limits.Add(new LimitWindow
                {
                    Label = Text(l, "label") ?? "Limit", Percent = pct.Value,
                    ResetsAt = DateTimeOffset.TryParse(Text(l, "resetsAt"), out var at) ? at : null,
                    Length = Number(l, "hours") is { } h ? TimeSpan.FromHours(h) : null,
                    Detail = max is > 0 && used is not null ? $"{Fmt.Count(used.Value)} of {Fmt.Count(max.Value)}" : null,
                });
            }
        if (tokens is not null && d.TryGetProperty("tokens", out var list))
        {
            ulong n = 0;
            foreach (var t in list.EnumerateArray())
                if (DateTimeOffset.TryParse(Text(t, "time"), out var at))
                    tokens.Add(new UsageRec(++n, at.ToUnixTimeSeconds(), c.Id, Text(t, "model") ?? c.Name, (long)(Number(t, "input") ?? 0),
                        (long)(Number(t, "output") ?? 0), (long)(Number(t, "cached") ?? 0), 0, 0, false));
        }
    }
}
