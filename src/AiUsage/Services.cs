using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace AiUsage;

/// <summary>Services that share spending or credits. Each one is asked only for totals, through its documented address.</summary>
public static partial class Links
{
    internal static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    // AI_USAGE_TEST_SERVER sends every request to a server on this PC instead, for tests. Any other address is ignored.
    private static readonly string? TestServer =
        Uri.TryCreate(Environment.GetEnvironmentVariable("AI_USAGE_TEST_SERVER"), UriKind.Absolute, out var u) && u.IsLoopback ? u.GetLeftPart(UriPartial.Authority) : null;

    internal static bool IsTest => TestServer is not null;

    internal static string At(string url) => TestServer is null || !url.StartsWith("https://", StringComparison.Ordinal) ? url : $"{TestServer}/{url["https://".Length..]}";

    private static async Task<JsonElement> Get(string url, params (string Name, string Value)[] headers) => await Send(HttpMethod.Get, url, null, headers);

    private static async Task<JsonElement> Send(HttpMethod method, string url, object? body, params (string Name, string Value)[] headers)
    {
        using var req = new HttpRequestMessage(method, At(url));
        req.Headers.TryAddWithoutValidation("User-Agent", Setup.UserAgent);
        foreach (var (name, value) in headers) req.Headers.TryAddWithoutValidation(name, value);
        if (body is not null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var res = await Http.SendAsync(req);
        if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new LinkException("The key was refused. Check that it is the right kind of key.") { IsRefused = true };
        if (res.StatusCode == HttpStatusCode.TooManyRequests) throw new LinkException("The service asked to slow down. It will try again.");
        if (!res.IsSuccessStatusCode) throw new LinkException($"The service answered with error {(int)res.StatusCode}.");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string KeyOf(LinkConfig c) => c.Key ?? throw new LinkException("This key can't be read any more. Paste it again.") { IsRefused = true };

    internal static double? Number(JsonElement o, string name)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        return v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : null;
    }

    internal static string? Text(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static IEnumerable<JsonElement> Items(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : Enumerable.Empty<JsonElement>();

    private static string Title(string? s) => string.IsNullOrEmpty(s) ? "" : char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant().Replace('_', ' ');

    // ---- money ----

    /// <summary>The last 31 days, which always covers this month. Days are UTC, as on the services' own bills.</summary>
    private static DateTimeOffset SpendFrom => new(DateTime.UtcNow.Date.AddDays(-30), TimeSpan.Zero);

    private static void Spent(LinkConfig c, ProviderView v, List<SpendRec> spend)
    {
        v.Spend = spend;
        var month = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        Spent(c, v, spend.Where(s => s.Day >= month).Sum(s => s.Usd));
    }

    private static void Spent(LinkConfig c, ProviderView v, double usd)
    {
        (v.MonthUsd, v.Big, v.BigUnit) = (usd, Fmt.Money(usd), "this month");
        if (c.Limit is not (> 0 and var budget)) return;
        var start = new DateTimeOffset(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);
        v.Limits.Add(new LimitWindow
        {
            Label = "Budget", Percent = 100 * usd / budget, ResetsAt = start.AddMonths(1), Length = start.AddMonths(1) - start,
            Detail = $"{Fmt.Money(usd)} of {Fmt.Money(budget)}",
        });
    }

    private static async Task HiggsfieldApi(LinkConfig c, ProviderView v)
    {
        string key = KeyOf(c);
        if (!key.Contains(':')) throw new LinkException("Both the key ID and the key secret are needed.");
        var spend = new List<SpendRec>();
        for (int page = 1; page <= 10; page++)
        {
            var d = await Get($"https://api.higgsfield.ai/models/usage?start={SpendFrom:yyyy-MM-ddTHH:mm:ssZ}&end={DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}&timeframe=day&limit=100&page={page}", ("Authorization", "Key " + key));
            foreach (var day in Items(d, "time_series"))
                foreach (var r in Items(day, "results"))
                    if (DateTimeOffset.TryParse(Text(day, "bucket"), CultureInfo.InvariantCulture, out var at) && (Text(r, "currency") ?? "USD") == "USD")
                        spend.Add(new SpendRec(at.UtcDateTime.Date, Text(r, "model") ?? c.Name, Number(r, "cost") ?? 0));
            if (page * 100 >= (Number(d, "total") ?? 0)) break;
        }
        Spent(c, v, spend);
        v.Plan = "Higgsfield's estimate";
    }

    private static async Task OpenAi(LinkConfig c, ProviderView v)
    {
        var spend = new List<SpendRec>();
        string page = "";
        for (int i = 0; i < 10; i++)
        {
            var d = await Get($"https://api.openai.com/v1/organization/costs?start_time={SpendFrom.ToUnixTimeSeconds()}&bucket_width=1d&limit=31&group_by[]=line_item{page}", ("Authorization", "Bearer " + KeyOf(c)));
            foreach (var day in d.GetProperty("data").EnumerateArray())
                foreach (var r in Items(day, "results"))
                    spend.Add(new SpendRec(DateTimeOffset.FromUnixTimeSeconds((long)(Number(day, "start_time") ?? 0)).UtcDateTime.Date,
                        (Text(r, "line_item") ?? c.Name).Split(',')[0], Number(r.GetProperty("amount"), "value") ?? 0));
            if (Text(d, "next_page") is not { Length: > 0 } next) break;
            page = "&page=" + Uri.EscapeDataString(next);
        }
        Spent(c, v, spend);
    }

    private static async Task ClaudeApi(LinkConfig c, ProviderView v)
    {
        var spend = new List<SpendRec>();
        string page = "";
        for (int i = 0; i < 10; i++)
        {
            var d = await Get($"https://api.anthropic.com/v1/organizations/cost_report?starting_at={SpendFrom:yyyy-MM-ddTHH:mm:ssZ}&bucket_width=1d&limit=31&group_by[]=description{page}", ("x-api-key", KeyOf(c)), ("anthropic-version", "2023-06-01"));
            foreach (var day in d.GetProperty("data").EnumerateArray())
                foreach (var r in Items(day, "results"))
                    if (DateTimeOffset.TryParse(Text(day, "starting_at"), CultureInfo.InvariantCulture, out var at))
                        spend.Add(new SpendRec(at.UtcDateTime.Date, Text(r, "model") ?? Text(r, "description") ?? c.Name, (Number(r, "amount") ?? 0) / 100)); // in cents
            if (Text(d, "next_page") is not { Length: > 0 } next) break;
            page = "&page=" + Uri.EscapeDataString(next);
        }
        Spent(c, v, spend);
    }

    private static async Task Fal(LinkConfig c, ProviderView v)
    {
        var auth = ("Authorization", "Key " + KeyOf(c));
        double? left = null;
        LinkException? refused = null;
        try
        {
            var b = await Get("https://api.fal.ai/v1/account/billing?expand=credits", auth);
            if (b.TryGetProperty("credits", out var credits)) left = Number(credits, "current_balance");
        }
        catch (LinkException e) when (e.IsRefused) { refused = e; }

        // A key can be allowed to read the balance, the usage, or both.
        var spend = new List<SpendRec>();
        bool hasUsage = false;
        try
        {
            string cursor = "";
            for (int i = 0; i < 20; i++)
            {
                var d = await Get($"https://api.fal.ai/v1/models/usage?start={SpendFrom:yyyy-MM-ddTHH:mm:ssZ}&end={DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}&timeframe=day&timezone=UTC&expand=time_series{cursor}", auth);
                hasUsage = true;
                foreach (var day in Items(d, "time_series"))
                    foreach (var r in Items(day, "results"))
                        if (DateTimeOffset.TryParse(Text(day, "bucket"), CultureInfo.InvariantCulture, out var at))
                            spend.Add(new SpendRec(at.UtcDateTime.Date, Text(r, "endpoint_id") ?? c.Name, Number(r, "cost_total") ?? Number(r, "cost") ?? 0));
                if (Text(d, "next_cursor") is not { Length: > 0 } next) break;
                cursor = "&cursor=" + Uri.EscapeDataString(next);
            }
        }
        catch (LinkException e) when (e.IsRefused && left is not null) { }
        if (left is null && !hasUsage && refused is not null) throw refused;

        if (hasUsage) Spent(c, v, spend);
        if (left is null) return;
        if (hasUsage) v.Headline = $"{Fmt.Money(left.Value)} balance left";
        else (v.Big, v.BigUnit) = (Fmt.Money(left.Value), "left");
    }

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
        (v.MonthUsd, v.Big, v.BigUnit) = (month, Fmt.Money(month), "this month");
    }

    private static async Task DeepSeek(LinkConfig c, ProviderView v)
    {
        var d = await Get("https://api.deepseek.com/user/balance", ("Authorization", "Bearer " + KeyOf(c)));
        var parts = d.GetProperty("balance_infos").EnumerateArray()
            .Select(b => (Text(b, "currency") == "CNY" ? "¥" : "$") + (Number(b, "total_balance") ?? 0).ToString("0.00", CultureInfo.CurrentCulture));
        (v.Big, v.BigUnit) = (string.Join(" + ", parts), "left");
        if (d.TryGetProperty("is_available", out var ok) && ok.ValueKind == JsonValueKind.False)
            (v.Note, v.IsProblem) = ("Balance is too low to use the API.", true);
    }

    private static async Task Deepgram(LinkConfig c, ProviderView v)
    {
        var auth = ("Authorization", "Token " + KeyOf(c));
        double usd = 0;
        bool hasBalance = false;
        foreach (var p in Items(await Get("https://api.deepgram.com/v1/projects", auth), "projects").Take(10))
            foreach (var b in Items(await Get($"https://api.deepgram.com/v1/projects/{Uri.EscapeDataString(Text(p, "project_id") ?? "")}/balances", auth), "balances"))
                if (string.Equals(Text(b, "units"), "usd", StringComparison.OrdinalIgnoreCase)) { usd += Number(b, "amount") ?? 0; hasBalance = true; }
        if (hasBalance) (v.Big, v.BigUnit) = (Fmt.Money(usd), "left");
        else v.Headline = "No prepaid balance on this account.";
    }

    // ---- credits ----

    /// <summary>Credits left, with a bar when the user said how many the plan includes.</summary>
    internal static void CreditsLeft(LinkConfig c, ProviderView v, double left)
    {
        (v.Big, v.BigUnit) = (Fmt.Count(left), "credits left");
        if (c.Limit is > 0 and var all)
            v.Limits.Add(new LimitWindow { Label = "Used", Percent = Math.Clamp(100 * (all - left) / all, 0, 100), Detail = $"{Fmt.Count(left)} left of {Fmt.Count(all)}" });
    }

    private static async Task ElevenLabs(LinkConfig c, ProviderView v)
    {
        var d = await Get("https://api.elevenlabs.io/v1/user/subscription", ("xi-api-key", KeyOf(c)));
        double used = Number(d, "character_count") ?? 0, all = Number(d, "character_limit") ?? 0;
        v.Plan = Title(Text(d, "tier"));
        (v.Big, v.BigUnit) = (Fmt.Count(Math.Max(0, all - used)), "credits left");
        if (all > 0)
            v.Limits.Add(new LimitWindow
            {
                Label = "Used", Percent = 100 * used / all, Detail = $"{Fmt.Count(used)} of {Fmt.Count(all)}",
                ResetsAt = Number(d, "next_character_count_reset_unix") is > 0 and var at ? DateTimeOffset.FromUnixTimeSeconds((long)at) : null,
            });
    }

    private static async Task HeyGen(LinkConfig c, ProviderView v)
    {
        var d = (await Get("https://api.heygen.com/v3/users/me", ("x-api-key", KeyOf(c)))).GetProperty("data");
        if (d.TryGetProperty("wallet", out var w) && Number(w, "remaining_balance") is { } left)
        {
            if (Text(w, "currency") == "credits") CreditsLeft(c, v, left);
            else (v.Big, v.BigUnit) = (Fmt.Money(left), "left");
        }
        else if (d.TryGetProperty("usage_based", out var u) && u.ValueKind == JsonValueKind.Object)
        {
            double? now = Number(u, "spending_current_usd"), cap = Number(u, "spending_cap_usd"), all = Number(u, "included_credits"), rest = Number(u, "remaining_credits");
            if (rest is not null) (v.Big, v.BigUnit) = (Fmt.Count(rest.Value), "credits left");
            if (all is > 0 && rest is not null) v.Limits.Add(new LimitWindow { Label = "Used", Percent = 100 * (all.Value - rest.Value) / all.Value, Detail = $"{Fmt.Count(rest.Value)} left of {Fmt.Count(all.Value)}" });
            if (now is not null && cap is > 0) v.Limits.Add(new LimitWindow { Label = "Extra spending", Percent = 100 * now.Value / cap.Value, Detail = $"{Fmt.Money(now.Value)} of {Fmt.Money(cap.Value)}" });
            else if (now is not null) v.Headline = $"{Fmt.Money(now.Value)} spent on top of the plan";
        }
        else v.Headline = "This account shares no balance.";
    }

    private static async Task Runway(LinkConfig c, ProviderView v)
    {
        var headers = new[] { ("Authorization", "Bearer " + KeyOf(c)), ("X-Runway-Version", "2024-11-06") };
        CreditsLeft(c, v, Number(await Get("https://api.dev.runwayml.com/v1/organization", headers), "creditBalance") ?? 0);
        var d = await Send(HttpMethod.Post, "https://api.dev.runwayml.com/v1/organization/usage",
            new { startDate = SpendFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), beforeDate = DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }, headers);
        foreach (var day in Items(d, "results"))
            foreach (var m in Items(day, "usedCredits"))
                if (DateTimeOffset.TryParse(Text(day, "date"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
                    v.Uses.Add(new UseRec(at, Text(m, "model") ?? "Runway", Number(m, "amount") ?? 0));
    }

    /// <summary>
    /// Wispr Flow keeps its own counts in its settings file. Only the word counts and the plan are taken from it,
    /// and its database of dictated text is never opened.
    /// </summary>
    private static async Task WisprFlow(ProviderView v)
    {
        string path = Paths.WisprFlow;
        if (!File.Exists(path)) throw new LinkException("Wispr Flow wasn't found on this PC.");
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var doc = await JsonDocument.ParseAsync(fs);
        var prefs = doc.RootElement.GetProperty("prefs");
        var cache = prefs.GetProperty("cache");
        var stats = cache.GetProperty("statistics");
        double week = Number(stats, "wordsThisWeek") ?? 0, today = Number(stats, "wordsToday") ?? 0;
        v.ReadAt = File.GetLastWriteTimeUtc(path);
        // The counts start over when Flow next runs, so old ones are not this week's.
        if (v.ReadAt < DateTimeOffset.Now.AddDays(-7)) week = 0;
        if (v.ReadAt.Value.ToLocalTime().Date != DateTime.Today) today = 0;

        var plan = prefs.TryGetProperty("user", out var user) && user.TryGetProperty("subscription", out var sub) ? sub : default;
        bool isPaid = plan.ValueKind == JsonValueKind.Object && plan.TryGetProperty("isSubscribed", out var paid) && paid.ValueKind == JsonValueKind.True;
        double? daysLeft = Number(plan, "daysLeft");
        string name = Text(plan, "plan") ?? "";
        v.Plan = !isPaid ? daysLeft is > 0 ? $"Trial, {daysLeft:0} days left" : "Free"
            : name.Contains("ENTERPRISE", StringComparison.OrdinalIgnoreCase) ? "Enterprise" : name.Contains("TEAM", StringComparison.OrdinalIgnoreCase) ? "Team" : "Pro";
        (v.Big, v.BigUnit) = (Fmt.Count(week), "words this week");
        v.Headline = $"{Fmt.Count(today)} today" + (isPaid ? ". Your plan has no weekly limit." : "");
        if (!isPaid && daysLeft is not > 0 && cache.TryGetProperty("weeklyWordLimits", out var limits) && Number(limits, "soft") is > 0 and var soft)
            v.Limits.Add(new LimitWindow { Label = "Weekly words", Percent = 100 * week / soft, Detail = $"{Fmt.Count(week)} of {Fmt.Count(soft)}" });
    }
}
