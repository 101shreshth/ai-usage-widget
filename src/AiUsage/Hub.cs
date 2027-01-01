using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace AiUsage;

/// <summary>Collects every source and turns it into the cards and totals the widget draws.</summary>
public sealed class Hub
{
    private static readonly TimeSpan LinkEvery = TimeSpan.FromMinutes(10);

    private readonly UsageStore _store = new();
    private readonly TaskWatch _watch = new();
    private bool _isWatching;
    private readonly Dictionary<string, ProviderView> _linkViews = new();
    private readonly Dictionary<string, List<UsageRec>> _linkTokens = new();
    private DateTimeOffset _linksReadAt;
    private bool _busy;

    public List<LinkConfig> LinkList { get; private set; } = new();
    public List<ProviderView> Views { get; private set; } = new();
    public bool Ready { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<TaskView> Tasks { get; private set; } = Array.Empty<TaskView>();

    public event Action? Changed;
    public event Action? TasksChanged;

    /// <summary>Looks at what Claude Code and Codex are doing. Cheap enough to run every two seconds.</summary>
    public async Task Watch(bool isOn)
    {
        if (_isWatching) return;
        _isWatching = true;
        try
        {
            var found = isOn ? await Task.Run(() => _watch.Read(DateTimeOffset.Now)) : Array.Empty<TaskView>();
            bool isSame = found.Count == Tasks.Count && found.Zip(Tasks).All(p =>
                p.First with { Last = default, Steps = p.Second.Steps } == p.Second with { Last = default } && p.First.Steps.SequenceEqual(p.Second.Steps));
            Tasks = found;
            if (!isSame) TasksChanged?.Invoke();
        }
        finally { _isWatching = false; }
    }

    public async Task Start()
    {
        LinkList = Links.Load();
        await Task.Run(_store.Load);
        Build();
        Changed?.Invoke();
        await Refresh(true);
    }

    public async Task Refresh(bool everything)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            await Task.Run(_store.Scan);
            bool due = everything || DateTimeOffset.Now - _linksReadAt >= LinkEvery;
            foreach (var link in LinkList.ToList())
            {
                bool isLocal = link.Kind == LinkKind.Counter || (link.Kind == LinkKind.Feed && link.Source?.StartsWith("http", StringComparison.OrdinalIgnoreCase) != true);
                if (due || isLocal) await ReadLink(link);
            }
            if (due) _linksReadAt = DateTimeOffset.Now;
            Ready = true;
            UpdatedAt = DateTimeOffset.Now;
            Build();
        }
        finally { _busy = false; }
        Changed?.Invoke();
    }

    private async Task ReadLink(LinkConfig link)
    {
        var tokens = new List<UsageRec>();
        _linkViews[link.Id] = await Links.Read(link, tokens);
        _linkTokens[link.Id] = tokens;
    }

    public async Task AddLink(LinkConfig link)
    {
        LinkList.Add(link);
        Links.Save(LinkList);
        await ReadLink(link);
        Build();
        Changed?.Invoke();
    }

    public void RemoveLink(LinkConfig link)
    {
        LinkList.Remove(link);
        _linkViews.Remove(link.Id);
        _linkTokens.Remove(link.Id);
        Links.Save(LinkList);
        Build();
        Changed?.Invoke();
    }

    public async Task Tap(LinkConfig link, int change)
    {
        if (change > 0) link.Taps.Add(DateTimeOffset.Now.ToUnixTimeSeconds());
        else if (link.Taps.Count > 0) link.Taps.RemoveAt(link.Taps.Count - 1);
        long old = DateTimeOffset.Now.AddDays(-40).ToUnixTimeSeconds();
        link.Taps.RemoveAll(t => t < old);
        Links.Save(LinkList);
        await ReadLink(link);
        Build();
        Changed?.Invoke();
    }

    public List<UsageRec> Tokens(DateTimeOffset from)
    {
        var all = _store.Since(from);
        long unix = from.ToUnixTimeSeconds();
        foreach (var link in LinkList)
            if (_linkTokens.TryGetValue(link.Id, out var t)) all.AddRange(t.Where(r => r.Unix >= unix));
        return all;
    }

    private void Build()
    {
        var views = new List<ProviderView>();
        var now = DateTimeOffset.Now;
        if (Claude(now) is { } claude) views.Add(claude);
        if (Codex(now) is { } codex) views.Add(codex);
        int slot = 3;
        foreach (var link in LinkList)
        {
            var v = _linkViews.TryGetValue(link.Id, out var known) ? known : new ProviderView { Id = link.Id, Name = link.Name, Link = link, Headline = "Reading…" };
            v.Slot = slot <= 7 ? slot : slot == 8 ? 0 : -1;
            slot++;
            views.Add(v);
        }
        Views = views;
    }

    private ProviderView? Claude(DateTimeOffset now)
    {
        bool hasFile = File.Exists(Paths.ClaudeLimits);
        if (!hasFile && !_store.HasClaudeLogs && Ready) return null;
        var v = new ProviderView { Id = "claude", Name = "Claude", Slot = 1 };
        if (hasFile)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ClaudeLimits));
                v.ReadAt = doc.RootElement.GetProperty("measuredAt").GetDateTimeOffset();
                foreach (var l in doc.RootElement.GetProperty("limits").EnumerateArray())
                {
                    string kind = l.GetProperty("kind").GetString() ?? "";
                    var (label, length) = kind switch
                    {
                        "five_hour" => ("5-hour", TimeSpan.FromHours(5)),
                        "seven_day" => ("Weekly", TimeSpan.FromDays(7)),
                        _ => (kind.Replace('_', ' '), (TimeSpan?)null),
                    };
                    v.Limits.Add(new LimitWindow
                    {
                        Label = label, Length = length, Percent = l.GetProperty("percentUsed").GetDouble(),
                        ResetsAt = l.TryGetProperty("resetsAt", out var r) && r.TryGetDateTimeOffset(out var at) ? at : null,
                    });
                }
            }
            // The file can be half written for a moment; the next refresh reads it whole.
            catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { v.Limits.Clear(); }
        }
        Expire(v, now, "Claude");
        if (v.Limits.Count == 0) v.Note = "To see your limits, install the usage-bridge plugin (steps are in the README), then send a message in Claude Code.";
        return v;
    }

    private ProviderView? Codex(DateTimeOffset now)
    {
        if (_store.Codex is null && !_store.HasCodexLogs) return null;
        var v = new ProviderView { Id = "codex", Name = "ChatGPT Codex", Slot = 2 };
        if (_store.Codex is { } c)
        {
            v.ReadAt = DateTimeOffset.FromUnixTimeSeconds(c.Unix);
            v.Plan = c.Plan.Length > 0 ? char.ToUpperInvariant(c.Plan[0]) + c.Plan[1..] : "";
            foreach (var (percent, minutes, resets) in c.Windows)
                v.Limits.Add(new LimitWindow
                {
                    Label = minutes switch { 300 => "5-hour", 10080 => "Weekly", >= 1440 => $"{minutes / 1440}-day", _ => $"{minutes / 60}-hour" },
                    Percent = percent, Length = TimeSpan.FromMinutes(minutes),
                    ResetsAt = resets > 0 ? DateTimeOffset.FromUnixTimeSeconds(resets) : null,
                });
        }
        Expire(v, now, "Codex");
        if (v.Limits.Count == 0) v.Note = "Limits appear after your next Codex message.";
        return v;
    }

    /// <summary>A limit whose reset time has passed is empty again, whatever the last reading said.</summary>
    private static void Expire(ProviderView v, DateTimeOffset now, string app)
    {
        foreach (var l in v.Limits.Where(l => l.ResetsAt <= now))
        {
            l.Percent = 0;
            l.ResetsAt = null;
            l.Detail = $"Reset. Updates when you next use {app}";
        }
    }
}
