using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace AiUsage;

public enum LinkKind { Counter, OpenRouter, OpenAi, ClaudeApi, DeepSeek, Feed }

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

    [JsonIgnore]
    public string? Key
    {
        get
        {
            if (KeyProtected is null) return null;
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(KeyProtected), null, DataProtectionScope.CurrentUser)); }
            catch (CryptographicException) { return null; }
            catch (FormatException) { return null; }
        }
        set => KeyProtected = string.IsNullOrEmpty(value) ? null
            : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
    }
}

public sealed record KindInfo(LinkKind Kind, string Title, string About, bool NeedsKey, string KeyLabel, string LimitLabel, string DefaultName)
{
    public static readonly KindInfo[] All =
    {
        new(LinkKind.Counter, "Message counter", "For apps that don't share usage, like Gemini, Perplexity or Grok. You tap + for each message.", false, "", "Messages allowed", "Gemini"),
        new(LinkKind.OpenRouter, "OpenRouter", "Shows spending and what is left on your key.", true, "API key", "", "OpenRouter"),
        new(LinkKind.OpenAi, "OpenAI API", "Shows this month's API spending. Codex is already covered without this.", true, "Admin key", "Monthly budget in $ (optional)", "OpenAI API"),
        new(LinkKind.ClaudeApi, "Claude API", "Shows this month's API spending. Your Claude plan is already covered without this.", true, "Admin key", "Monthly budget in $ (optional)", "Claude API"),
        new(LinkKind.DeepSeek, "DeepSeek", "Shows your remaining balance.", true, "API key", "", "DeepSeek"),
        new(LinkKind.Feed, "Usage file or address", "For anything else. Point to a JSON file, or a web address that returns JSON.", false, "", "", "My LLM"),
    };

    public static KindInfo Of(LinkKind k) => All.First(i => i.Kind == k);
}

public static class Links
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public static List<LinkConfig> Load()
    {
        try { return JsonSerializer.Deserialize<List<LinkConfig>>(File.ReadAllText(Paths.Links)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public static void Save(List<LinkConfig> links)
    {
        Directory.CreateDirectory(Paths.Data);
        File.WriteAllText(Paths.Links, JsonSerializer.Serialize(links, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Never throws: a failure becomes a readable note on the card.</summary>
    public static async Task<ProviderView> Read(LinkConfig c, List<UsageRec>? feedTokens = null)
    {
        var v = new ProviderView { Id = c.Id, Name = c.Name, Link = c, ReadAt = DateTimeOffset.Now };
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
            }
        }
        catch (LinkException e) { (v.Note, v.IsProblem) = (e.Message, true); }
        catch (HttpRequestException) { (v.Note, v.IsProblem) = ("Couldn't connect. Check your internet connection.", true); }
        catch (TaskCanceledException) { (v.Note, v.IsProblem) = ("No answer after 20 seconds. It will try again.", true); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        { (v.Note, v.IsProblem) = ("The reply wasn't in the expected format.", true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { (v.Note, v.IsProblem) = ("Couldn't open that file.", true); }
        return v;
    }

    private sealed class LinkException(string message) : Exception(message);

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

    // ---- services ----

    private static async Task<JsonElement> Get(string url, params (string Name, string Value)[] headers)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", "AiUsageWidget/1.0");
        foreach (var (name, value) in headers) req.Headers.TryAddWithoutValidation(name, value);
        using var res = await Http.SendAsync(req);
        if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new LinkException("The key was refused. Check that it is the right kind of key.");
        if (res.StatusCode == HttpStatusCode.TooManyRequests) throw new LinkException("The service asked to slow down. It will try again.");
        if (!res.IsSuccessStatusCode) throw new LinkException($"The service answered with error {(int)res.StatusCode}.");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string KeyOf(LinkConfig c) => c.Key ?? throw new LinkException("This key can't be read any more. Remove the link and add it again.");

    private static double? Number(JsonElement o, string name)
    {
        if (!o.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        return v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : null;
    }

    private static string? Text(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static async Task OpenRouter(LinkConfig c, ProviderView v)
    {
        var d = (await Get("https://openrouter.ai/api/v1/key", ("Authorization", "Bearer " + KeyOf(c)))).GetProperty("data");
        double? limit = Number(d, "limit"), left = Number(d, "limit_remaining");
        if (limit is > 0 && left is not null)
            v.Limits.Add(new LimitWindow
            {
                Label = Text(d, "limit_reset") switch { "daily" => "Daily", "weekly" => "Weekly", "monthly" => "Monthly", _ => "Key limit" },
                Percent = 100 * (limit.Value - left.Value) / limit.Value,
                Detail = $"{Fmt.Money(left.Value)} left of {Fmt.Money(limit.Value)}",
            });
        double month = Number(d, "usage_monthly") ?? Number(d, "usage") ?? 0;
        v.Headline = $"{Fmt.Money(month)} spent this month";
    }

    private static async Task DeepSeek(LinkConfig c, ProviderView v)
    {
        var d = await Get("https://api.deepseek.com/user/balance", ("Authorization", "Bearer " + KeyOf(c)));
        var parts = d.GetProperty("balance_infos").EnumerateArray()
            .Select(b => (Text(b, "currency") == "CNY" ? "¥" : "$") + (Number(b, "total_balance") ?? 0).ToString("0.00", CultureInfo.CurrentCulture));
        v.Headline = string.Join(" + ", parts) + " balance left";
        if (d.TryGetProperty("is_available", out var ok) && ok.ValueKind == JsonValueKind.False)
            (v.Note, v.IsProblem) = ("Balance is too low to use the API.", true);
    }

    private static DateTimeOffset MonthStartUtc() => new(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);

    private static void Spent(LinkConfig c, ProviderView v, double usd)
    {
        var start = MonthStartUtc();
        if (c.Limit is > 0 and var budget)
            v.Limits.Add(new LimitWindow
            {
                Label = "Budget", Percent = 100 * usd / budget, ResetsAt = start.AddMonths(1), Length = start.AddMonths(1) - start,
                Detail = $"{Fmt.Money(usd)} of {Fmt.Money(budget)}",
            });
        else v.Headline = $"{Fmt.Money(usd)} spent this month";
    }

    private static async Task OpenAi(LinkConfig c, ProviderView v)
    {
        double usd = 0;
        string url = $"https://api.openai.com/v1/organization/costs?start_time={MonthStartUtc().ToUnixTimeSeconds()}&bucket_width=1d&limit=31";
        var d = await Get(url, ("Authorization", "Bearer " + KeyOf(c)));
        foreach (var day in d.GetProperty("data").EnumerateArray())
            foreach (var r in day.GetProperty("results").EnumerateArray())
                usd += Number(r.GetProperty("amount"), "value") ?? 0;
        Spent(c, v, usd);
    }

    private static async Task ClaudeApi(LinkConfig c, ProviderView v)
    {
        double cents = 0;
        string url = $"https://api.anthropic.com/v1/organizations/cost_report?starting_at={MonthStartUtc():yyyy-MM-ddTHH:mm:ssZ}&bucket_width=1d&limit=31";
        var d = await Get(url, ("x-api-key", KeyOf(c)), ("anthropic-version", "2023-06-01"));
        foreach (var day in d.GetProperty("data").EnumerateArray())
            foreach (var r in day.GetProperty("results").EnumerateArray())
                cents += Number(r, "amount") ?? 0;
        Spent(c, v, cents / 100);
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
                    Detail = max is > 0 && used is not null ? $"{used:0.##} of {max:0.##}" : null,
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
