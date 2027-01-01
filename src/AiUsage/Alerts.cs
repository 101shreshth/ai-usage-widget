using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace AiUsage;

/// <summary>What was last said about one limit.</summary>
public sealed class Said
{
    [JsonConverter(typeof(JsonStringEnumConverter))] public Standing Level { get; set; }
    public double Percent { get; set; }
    public DateTimeOffset? ResetsAt { get; set; }
}

/// <summary>Decides when a limit, credits or a budget is worth a message. Each thing is said once until it starts over.</summary>
public static class Alerts
{
    /// <summary>Early in a window the speed changes a lot, so a fast start is not worth an interruption.</summary>
    private const double WorthIt = 70;

    /// <param name="told">What has been said before. Brought up to date here.</param>
    public static List<(string Title, string Text)> Check(List<ProviderView> views, Dictionary<string, Said> told, DateTimeOffset now)
    {
        var say = new List<(string, string)>();
        foreach (var v in views.Where(v => !v.IsProblem))
        {
            LimitWindow? news = null;
            bool isBack = false;
            foreach (var l in v.Limits)
            {
                string key = $"{v.Id} {l.Label}";
                if (told.TryGetValue(key, out var last) && HasStartedOver(l, last))
                {
                    isBack |= last.Level == Standing.Out;
                    told.Remove(key);
                    last = null;
                }
                var level = Pace.Of(l, now);
                if (level == Standing.Fast && l.Percent < WorthIt) level = Standing.Fine;
                if (level > (last?.Level ?? Standing.Fine))
                {
                    if (news is null || level > Pace.Of(news, now)) news = l;
                    told[key] = new Said { Level = level, Percent = l.Percent, ResetsAt = l.ResetsAt };
                }
                else if (last is not null) last.Percent = Math.Max(last.Percent, l.Percent);
            }
            if (news is not null) say.Add((Pace.Head(v, news, now, true)!, Pace.Detail(news, now)));
            else if (isBack && Pace.Of(v, now) < Standing.Out) say.Add(($"{v.Name} is ready again", "The limit has started over."));
        }
        foreach (string gone in told.Keys.Where(k => !views.Any(v => k.StartsWith(v.Id + " ", StringComparison.Ordinal))).ToList()) told.Remove(gone);
        return say;
    }

    private static bool HasStartedOver(LimitWindow l, Said last) =>
        l.ResetsAt is { } now && last.ResetsAt is { } then ? now - then > TimeSpan.FromHours(1) : l.Percent < last.Percent - 20; // the reported time moves by a second or so
}
