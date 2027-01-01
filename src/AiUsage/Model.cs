using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AiUsage;

/// <summary>One limit that fills up and resets, such as "5-hour" or "Weekly".</summary>
public sealed class LimitWindow
{
    public string Label = "";
    public double Percent;
    public DateTimeOffset? ResetsAt;
    public TimeSpan? Length;
    public string? Detail;

    /// <summary>Share of the window's time that has gone by, 0 to 1.</summary>
    public double? Elapsed(DateTimeOffset at) =>
        ResetsAt is { } r && Length is { } l && l > TimeSpan.Zero
            ? Math.Clamp(1 - (r - at) / l, 0, 1) : null;

    /// <summary>Percent expected at reset if use carries on at the average speed so far.</summary>
    public double? Projected(DateTimeOffset at) =>
        Elapsed(at) is { } e && e >= 0.04 ? Percent / e : null;
}

public enum Tab { Overview, Credits, Api }

/// <summary>Money spent with one model on one day, UTC.</summary>
public readonly record struct SpendRec(DateTime Day, string Model, double Usd);

/// <summary>Credits used at one time. A refund is negative.</summary>
public readonly record struct UseRec(DateTimeOffset At, string Name, double Credits);

/// <summary>What one card on the widget shows.</summary>
public sealed class ProviderView
{
    public string Id = "", Name = "", Plan = "";
    public int Slot;
    public List<LimitWindow> Limits = new();
    public DateTimeOffset? ReadAt;
    public string? Headline;
    public string? Note;
    public bool IsProblem;
    /// <summary>The service refused the key or sign-in, so trying again won't help.</summary>
    public bool IsRefused;
    public LinkConfig? Link;
    public Tab Tab;
    /// <summary>The one figure that matters most, such as "32.95" with the unit "credits left".</summary>
    public string? Big, BigUnit;
    public List<UseRec> Uses = new();
    /// <summary>Daily spending, or null when the service shares none.</summary>
    public List<SpendRec>? Spend;
    public double? MonthUsd;
}

/// <summary>The tokens of one model reply.</summary>
public readonly record struct UsageRec(
    ulong Id, long Unix, string Provider, string Model,
    long Input, long Output, long CacheRead, long Write5m, long Write1h, bool Fast)
{
    public long Fresh => Input + Output + Write5m + Write1h;
}

public static class Paths
{
    // AI_USAGE_HOME and AI_USAGE_DATA point the widget at other folders, for tests and sample pictures.
    // GetFullPath turns / into \, or the installed app would not recognise its own folder.
    public static readonly string Home = Path.GetFullPath(Environment.GetEnvironmentVariable("AI_USAGE_HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    public static readonly string Claude = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") ?? Path.Combine(Home, ".claude");
    public static readonly string Codex = Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(Home, ".codex");
    public static readonly string Data = Path.GetFullPath(Environment.GetEnvironmentVariable("AI_USAGE_DATA") ?? Path.Combine(Home, ".ai-usage"));
    /// <summary>Set for commands that only look, so they never write over what the running widget saves.</summary>
    public static bool ReadOnly;
    public static string WisprFlow => Path.Combine(Environment.GetEnvironmentVariable("AI_USAGE_HOME") is null
        ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) : Path.Combine(Home, "AppData", "Roaming"), "Wispr Flow", "config.json");
    public static string ClaudeLimits => Path.Combine(Data, "claude-limits.json");
    public static string Cache => Path.Combine(Data, "history.bin");
    public static string Settings => Path.Combine(Data, "settings.json");
    public static string Links => Path.Combine(Data, "links.json");
}

public sealed class Settings
{
    public const double FirstWidth = 404;

    /// <summary>Top left corner in window coordinates, across all screens.</summary>
    public int? X { get; set; }
    public int? Y { get; set; }
    public double Width { get; set; } = FirstWidth;
    /// <summary>The height the user dragged it to. Null shows everything.</summary>
    public double? Height { get; set; }
    public bool ShowTasks { get; set; } = true;
    public bool KnowsAboutCovering { get; set; }
    public bool Compact { get; set; }
    public bool OnTop { get; set; }
    public int Days { get; set; } = 1;
    [JsonConverter(typeof(JsonStringEnumConverter))] public Tab Tab { get; set; }
    /// <summary>Days of spending to show: 7, 30, or 0 for this month.</summary>
    public int SpendDays { get; set; }
    public bool AutoUpdate { get; set; } = true;
    /// <summary>The version that ran last, to say so once after an update.</summary>
    public string? LastVersion { get; set; }
    /// <summary>The installer leaves these for the first start of the installed app. See Setup.</summary>
    public bool FinishSetup { get; set; }
    public bool? WantsAutoStart { get; set; }
    public bool WantsDesktopIcon { get; set; }
    /// <summary>A copy the user chose to run without installing.</summary>
    public string? RunFrom { get; set; }

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(Paths.Settings)) ?? new(); }
        catch { return new(); }
    }

    public void Save()
    {
        if (Paths.ReadOnly) return;
        try
        {
            Directory.CreateDirectory(Paths.Data);
            File.WriteAllText(Paths.Settings, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>
/// List prices in US dollars per million tokens, used only for the "at API prices" figure.
/// Claude: platform.claude.com pricing page, read 31 Dec 2026.
/// GPT-6.3 Astra: as quoted by several price trackers on the same day.
/// </summary>
public static class Prices
{
    private readonly record struct P(double In, double W5, double W1h, double Read, double Out);

    private static readonly (string Prefix, P Price)[] Table =
    {
        ("claude-fable-5-2", new(8, 10, 16, 0.20, 40)),
        ("claude-fable-5-1", new(10, 12.5, 20, 0.25, 50)),
        ("claude-fable-5", new(10, 12.5, 20, 1, 50)),
        ("claude-opus-5-6", new(4, 5, 8, 0.20, 20)),
        ("claude-opus-5-5", new(4, 5, 8, 0.20, 20)),
        ("claude-opus-5", new(5, 6.25, 10, 0.50, 25)),
        ("claude-opus-4-8", new(5, 6.25, 10, 0.50, 25)),
        ("claude-opus-4-7", new(5, 6.25, 10, 0.50, 25)),
        ("claude-opus-4-6", new(5, 6.25, 10, 0.50, 25)),
        ("claude-opus-4-5", new(5, 6.25, 10, 0.50, 25)),
        ("claude-sonnet-5-6", new(2, 2.5, 4, 0.10, 10)),
        ("claude-sonnet-5-5", new(2, 2.5, 4, 0.10, 10)),
        ("claude-sonnet-5", new(2, 2.5, 4, 0.20, 10)),
        ("claude-sonnet-4", new(3, 3.75, 6, 0.30, 15)),
        ("claude-haiku-4-5", new(1, 1.25, 2, 0.10, 5)),
        ("gpt-6.3-astra", new(8, 10, 10, 0.40, 40)),
    };

    /// <summary>Null when the model has no price on file.</summary>
    public static double? Cost(in UsageRec r)
    {
        P p;
        if (r.Model.StartsWith("claude-haiku-5-5", StringComparison.Ordinal))
        {
            bool isLong = r.Input + r.CacheRead + r.Write5m + r.Write1h > 100_000;
            p = isLong ? new(0.5, 0.625, 1, 0.05, 2.5) : new(0.1, 0.125, 0.2, 0.01, 0.5);
        }
        else
        {
            string model = r.Model;
            int i = Array.FindIndex(Table, t => model.StartsWith(t.Prefix, StringComparison.Ordinal));
            if (i < 0) return null;
            p = Table[i].Price;
        }
        double usd = (r.Input * p.In + r.Write5m * p.W5 + r.Write1h * p.W1h + r.CacheRead * p.Read + r.Output * p.Out) / 1e6;
        return r.Fast ? usd * 2 : usd;
    }
}

public static class Fmt
{
    public static string Tokens(double n) => n switch
    {
        >= 1e9 => (n / 1e9).ToString("0.0", CultureInfo.CurrentCulture) + "B",
        >= 1e8 => (n / 1e6).ToString("0", CultureInfo.CurrentCulture) + "M",
        >= 1e6 => (n / 1e6).ToString("0.0", CultureInfo.CurrentCulture) + "M",
        >= 1e3 => (n / 1e3).ToString("0", CultureInfo.CurrentCulture) + "K",
        _ => n.ToString("0", CultureInfo.CurrentCulture),
    };

    /// <summary>Credits, words or messages: whole when large, with cents when small.</summary>
    public static string Count(double n) => n.ToString(Math.Abs(n) >= 1000 || n == Math.Floor(n) ? "#,0" : "#,0.##", CultureInfo.CurrentCulture);

    public static string Money(double usd) =>
        "$" + usd.ToString(usd >= 100 ? "#,0" : "0.00", CultureInfo.CurrentCulture);

    public static string Span(TimeSpan t)
    {
        if (t < TimeSpan.FromMinutes(1)) return "under a minute";
        if (t.TotalHours < 1) return $"{(int)t.TotalMinutes}m";
        if (t.TotalDays < 1) return $"{(int)t.TotalHours}h {t.Minutes}m";
        return $"{(int)t.TotalDays}d {t.Hours}h";
    }

    /// <summary>A whole hour, written the way this PC writes times.</summary>
    public static string Hour(DateTime at) =>
        at.ToString(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H') ? "HH:mm" : "h tt", CultureInfo.CurrentCulture);

    /// <summary>A clock time, with the day when it is not today.</summary>
    public static string When(DateTimeOffset at, DateTimeOffset now)
    {
        var l = at.ToLocalTime();
        string time = l.ToString("t", CultureInfo.CurrentCulture);
        int days = (l.Date - now.ToLocalTime().Date).Days;
        return days switch
        {
            0 => time,
            1 => "tomorrow " + time,
            -1 => "yesterday " + time,
            > 1 and < 7 => l.ToString("ddd ", CultureInfo.CurrentCulture) + time,
            _ => l.ToString("d MMM ", CultureInfo.CurrentCulture) + time,
        };
    }

    public static string Model(string id)
    {
        if (id.StartsWith("claude-", StringComparison.Ordinal))
        {
            var parts = id["claude-".Length..].Split('-');
            var version = parts.Skip(1).TakeWhile(x => x.Length <= 2 && x.All(char.IsDigit));
            return $"{char.ToUpperInvariant(parts[0][0])}{parts[0][1..]} {string.Join('.', version)}".Trim();
        }
        if (id.StartsWith("gpt-", StringComparison.Ordinal))
        {
            var parts = id.Split('-');
            var rest = parts.Skip(2).Select(x => x.Length > 0 ? char.ToUpperInvariant(x[0]) + x[1..] : x);
            return $"GPT-{(parts.Length > 1 ? parts[1] : "")} {string.Join(' ', rest)}".Trim();
        }
        // Media services name models like "vendor/model/version". The vendor says the least.
        if (id.Count(x => x == '/') > 1) id = id[(id.IndexOf('/') + 1)..];
        return id == "codex-auto-review" ? "Codex auto-review" : id;
    }
}

public static class Pace
{
    /// <summary>The limit most likely to stop you, in one plain sentence.</summary>
    public static string? Sentence(ProviderView p, DateTimeOffset now)
    {
        var full = p.Limits.Where(l => l.Percent >= 99.5).OrderByDescending(l => l.ResetsAt).FirstOrDefault();
        if (full is not null)
            return full.ResetsAt is { } back
                ? $"{full.Label} limit reached. Back {Fmt.When(back, now)}."
                : $"{full.Label} limit reached.";

        // Measured to now, not to the last reading: no new reading means nothing more was used.
        var worst = p.Limits.Select(l => (l, est: l.Projected(now))).Where(x => x.est is not null && x.l.Percent > 0)
            .OrderByDescending(x => x.est).FirstOrDefault();
        if (worst.l is null) return null;

        double projected = worst.est!.Value;
        if (projected < 100)
            return $"{worst.l.Label}: on pace for about {projected:0}% by reset.";

        var start = worst.l.ResetsAt!.Value - worst.l.Length!.Value;
        var hit = now + (now - start) * ((100 - worst.l.Percent) / worst.l.Percent);
        return $"{worst.l.Label}: at this pace, runs out {Fmt.When(hit, now)}.";
    }
}
