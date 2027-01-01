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

public enum Tab { Overview, Tokens, Credits, Api }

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
    /// <summary>The one figure that matters most, such as "412.5" with the unit "credits left".</summary>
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
    /// <summary>Say so when a limit, credits or a budget is about to run out.</summary>
    public bool Alerts { get; set; } = true;
    /// <summary>What has been said already, so that nothing is said twice. See Alerts.</summary>
    public Dictionary<string, Said> Told { get; set; } = new();
    /// <summary>"light", "dark", or null to follow Windows.</summary>
    public string? Look { get; set; }
    /// <summary>1 is the usual size.</summary>
    public double TextSize { get; set; } = 1;
    /// <summary>The user has read what the line on a bar means.</summary>
    public bool KnowsBars { get; set; }
    /// <summary>The user closed the suggestions for more services.</summary>
    public bool HideMore { get; set; }
    /// <summary>The offer to see this on a phone was closed.</summary>
    public bool HidePhone { get; set; }
    /// <summary>A phone sees everything but can change nothing here.</summary>
    public bool PhoneOnlyLooks { get; set; }
    /// <summary>The key in the QR code for the phone, encrypted. Null when the phone is off. See Phone.</summary>
    public string? PhoneKey { get; set; }
    /// <summary>The phones that said where they are on the Wi-Fi. See PhoneLine.</summary>
    public List<PhoneAt> Phones { get; set; } = new();
    /// <summary>What they asked for and was done, so that nothing is done twice, and the last message read on ntfy.sh.</summary>
    public List<string> PhoneHeard { get; set; } = new();
    public string? PhoneSince { get; set; }
    /// <summary>The phones that get notifications while their page is closed, and the PC's key for that, encrypted. See PhonePush.</summary>
    public List<PushTo> Pushes { get; set; } = new();
    public string? PushKey { get; set; }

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
    public static double? Cost(in UsageRec r) => Parts(r) is { } p ? p.Read + p.Wrote + p.Saved + p.Again : null;

    /// <summary>What each kind of token would cost: new text read, text written, text saved for reuse, and text read again.</summary>
    public static (double Read, double Wrote, double Saved, double Again)? Parts(in UsageRec r)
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
        double k = (r.Fast ? 2 : 1) / 1e6;
        return (r.Input * p.In * k, r.Output * p.Out * k, (r.Write5m * p.W5 + r.Write1h * p.W1h) * k, r.CacheRead * p.Read * k);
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

    /// <summary>The same, to follow words such as "resets": "at 14:00", "tomorrow 14:00".</summary>
    public static string At(DateTimeOffset at, DateTimeOffset now) => at.ToLocalTime().Date == now.ToLocalTime().Date ? "at " + When(at, now) : When(at, now);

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

/// <summary>How a limit stands, from nothing to do to nothing left.</summary>
public enum Standing { Fine, Low, Fast, Almost, Out }

/// <summary>Turns percentages into what a person wants to know: does it last, and if not, until when.</summary>
public static class Pace
{
    /// <summary>Below this share used, a fast start says little about how it ends.</summary>
    private const double Enough = 40;

    /// <summary>When the limit is used up if use carries on at the average speed so far, or null when it lasts until the reset.</summary>
    public static DateTimeOffset? RunsOut(LimitWindow l, DateTimeOffset now)
    {
        // Measured to now, not to the last reading: no new reading means nothing more was used.
        if (l.Percent is < Enough or >= 99.5 || l.Projected(now) is not >= 100) return null;
        var start = l.ResetsAt!.Value - l.Length!.Value;
        return now + (now - start) * ((100 - l.Percent) / l.Percent);
    }

    public static Standing Of(LimitWindow l, DateTimeOffset now) =>
        l.Percent >= 99.5 ? Standing.Out : l.Percent >= 95 ? Standing.Almost : RunsOut(l, now) is not null ? Standing.Fast
        : l.Percent >= 80 && l.Elapsed(now) is null ? Standing.Low : Standing.Fine;

    /// <summary>Used up faster than the time passes, but with too much left to raise an alarm.</summary>
    public static bool IsAhead(LimitWindow l, DateTimeOffset now) => Of(l, now) == Standing.Fine && l.Percent >= 5 && l.Elapsed(now) is { } e && l.Percent > e * 100;

    /// <summary>For a limit that <see cref="IsAhead"/>.</summary>
    public static string Ahead(ProviderView v, LimitWindow l) => $"{v.Name}{(v.Name.EndsWith('s') ? "\u2019" : "\u2019s")} {Name(l)} is going fast, but {100 - l.Percent:0}% is left.";

    /// <summary>The limit most likely to stop you.</summary>
    public static LimitWindow? Worst(ProviderView v, DateTimeOffset now) => v.Limits.OrderByDescending(l => Of(l, now)).ThenByDescending(l => l.Percent).FirstOrDefault();

    public static Standing Of(ProviderView v, DateTimeOffset now) => Worst(v, now) is { } l ? Of(l, now) : Standing.Fine;

    public static string Word(Standing s) => s switch
    {
        Standing.Out => "Used up", Standing.Almost => "Almost used up", Standing.Fast => "Runs out early", Standing.Low => "Running low", _ => "On track",
    };

    /// <summary>What stands above a bar: "Weekly limit", "Credits", "Monthly budget", or the name a usage file gave.</summary>
    public static string Title(LimitWindow l) => l.Label switch
    {
        "Used" => "Credits", "Budget" => "Monthly budget",
        _ => l.Length is not null && !l.Label.Contains(' ') ? l.Label + " limit" : l.Label,
    };

    private static string Name(LimitWindow l)
    {
        string s = l.Label == "Budget" ? "budget" : Title(l).ToLower(CultureInfo.CurrentCulture);
        return s is "credits" or "budget" || s.EndsWith("limit", StringComparison.Ordinal) ? s : s + " limit";
    }

    /// <summary>What is wrong in a few words, such as "Claude’s weekly limit is used up". Null when nothing is.</summary>
    public static string? Head(ProviderView v, LimitWindow l, DateTimeOffset now, bool withName)
    {
        string name = Name(l), be = name == "credits" ? "are" : "is";
        string who = !withName ? "The " + name : name is "credits" or "budget" ? $"{v.Name} {name}" : $"{v.Name}{(v.Name.EndsWith('s') ? "’" : "’s")} {name}";
        return Of(l, now) switch
        {
            Standing.Out => $"{who} {be} used up", Standing.Almost => $"{who} {be} almost used up",
            Standing.Fast => $"{who} may run out early", Standing.Low => $"{who} {be} running low", _ => null,
        };
    }

    /// <summary>The sentence after the head: until when, or from when again.</summary>
    public static string Detail(LimitWindow l, DateTimeOffset now)
    {
        bool isMany = Name(l) == "credits", isBudget = l.Label == "Budget";
        string left = $"{Math.Max(1, 100 - l.Percent):0}% is left.", reset = l.ResetsAt is { } r ? Fmt.At(r, now) : "";
        string starts = reset.Length == 0 ? "" : isBudget ? $" A new month starts {reset}." : isMany ? $" They start over {reset}." : $" It resets {reset}.";
        return Of(l, now) switch
        {
            Standing.Out => isBudget ? $"{l.Detail} spent.{starts}" : reset.Length > 0 ? $"You can go on {reset}." : isMany ? "None are left." : "Nothing is left.",
            Standing.Fast => $"At this speed it is used up {Fmt.At(RunsOut(l, now)!.Value, now)}, {Fmt.Span(l.ResetsAt!.Value - RunsOut(l, now)!.Value)} before {(isBudget ? "the month ends" : isMany ? "they start over" : "it resets")}.",
            _ => left + starts,
        };
    }

    /// <summary>For a card: how its worst limit stands, or null when there is nothing worth saying.</summary>
    public static string? Sentence(ProviderView v, DateTimeOffset now)
    {
        if (Worst(v, now) is not { } l) return null;
        if (Head(v, l, now, false) is { } head) return l.ResetsAt is null ? null : $"{head}. {Detail(l, now)}";
        return l.Percent >= 80 && l.ResetsAt is not null && !IsAhead(l, now) ? $"At this speed, the {Name(l)} lasts until it resets." : null;
    }
}
