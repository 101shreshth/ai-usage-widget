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
    private DateTime _linksSavedAt;
    private bool _busy;

    /// <summary>Colors for links, in order. Claude has 1 and Codex has 2.</summary>
    private static readonly int[] Colors = { 3, 4, 5, 6, 7, 0, 1, 2 };

    public const string NeedsPlugin = "See how much of your 5-hour and weekly limits is left. This adds a small plugin to Claude Code.";

    public List<LinkConfig> LinkList { get; private set; } = new();
    public List<ProviderView> Views { get; private set; } = new();
    public bool Ready { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<TaskView> Tasks { get; private set; } = Array.Empty<TaskView>();

    public event Action? Changed;
    /// <summary>A service was added, here or by a command, and its figures have been read.</summary>
    public event Action<ProviderView>? Added;
    public event Action? TasksChanged;

    public Hub() => Higgsfield.Renewed = SaveChanged;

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
        LoadLinks();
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
            await Task.WhenAll(LinkList.Where(l => due || IsLocal(l)).ToList().Select(ReadLink));
            if (due) _linksReadAt = DateTimeOffset.Now;
            SaveChanged();
            Ready = true;
            UpdatedAt = DateTimeOffset.Now;
            Build();
        }
        finally { _busy = false; }
        Changed?.Invoke();
    }

    private static bool IsLocal(LinkConfig l) =>
        l.Kind is LinkKind.Counter or LinkKind.WisprFlow || (l.Kind == LinkKind.Feed && l.Source?.StartsWith("http", StringComparison.OrdinalIgnoreCase) != true);

    private async Task ReadLink(LinkConfig link)
    {
        var tokens = new List<UsageRec>();
        var v = await Links.Read(link, tokens);
        // A short break in the connection should not wipe the last good figures.
        if (v.IsProblem && v.Big is null && _linkViews.TryGetValue(link.Id, out var old) && (old.Big is not null || old.Limits.Count > 0))
        {
            (old.Note, old.IsProblem, old.IsRefused) = (v.Note, true, v.IsRefused);
            return;
        }
        _linkViews[link.Id] = v;
        _linkTokens[link.Id] = tokens;
    }

    private void SaveChanged()
    {
        if (!LinkList.Any(l => l.IsChanged)) return;
        Sync();
        foreach (var l in LinkList) l.IsChanged = false;
        Save();
    }

    private void Save()
    {
        if (Paths.ReadOnly) return;
        Links.Save(LinkList);
        _linksSavedAt = File.GetLastWriteTimeUtc(Paths.Links);
    }

    /// <summary>
    /// Takes over what another copy of this app changed, such as the --add command. Links that are already here stay
    /// the same objects, because one of them may be in the middle of renewing its sign-in. Their contents come from the
    /// file, or this copy would later save an old sign-in over a renewed one.
    /// </summary>
    private bool Sync()
    {
        if (!File.Exists(Paths.Links) || File.GetLastWriteTimeUtc(Paths.Links) is var at && at == _linksSavedAt || Links.TryLoad() is not { } file) return false;
        _linksSavedAt = at;
        var ids = file.Select(l => l.Id).ToHashSet();
        int before = LinkList.Count;
        foreach (var l in LinkList.Where(l => !ids.Contains(l.Id)).ToList()) Forget(l);
        bool isChanged = LinkList.Count != before;
        foreach (var l in file)
            if (LinkList.Find(x => x.Id == l.Id) is not { } mine) { LinkList.Add(l); isChanged = true; }
            else if (!mine.IsChanged && mine.TakeFrom(l)) { _linkViews.Remove(l.Id); isChanged = true; }
        return isChanged;
    }

    private void Forget(LinkConfig link)
    {
        LinkList.RemoveAll(l => l.Id == link.Id);
        _linkViews.Remove(link.Id);
        _linkTokens.Remove(link.Id);
    }

    public async Task Reload()
    {
        var known = LinkList.Select(l => l.Id).ToHashSet();
        if (!Ready || !Sync()) return;
        Build();
        Changed?.Invoke();
        var fresh = LinkList.Where(l => !_linkViews.ContainsKey(l.Id)).ToList();
        var added = fresh.Where(l => !known.Contains(l.Id)).ToList();
        await Task.WhenAll(fresh.Select(ReadLink));
        SaveChanged();
        Build();
        Changed?.Invoke();
        if (added.Count > 0 && ViewOf(added[^1]) is { } v) Added?.Invoke(v);
    }

    /// <summary>Reads only the list of links, for a window that opens by itself.</summary>
    public void LoadLinks()
    {
        LinkList = Links.Load();
        if (File.Exists(Paths.Links)) _linksSavedAt = File.GetLastWriteTimeUtc(Paths.Links);
    }

    public async Task AddLink(LinkConfig link)
    {
        Sync();
        LinkList.Add(link);
        Save();
        await ReadAgain(link);
        if (ViewOf(link) is { } v) Added?.Invoke(v);
    }

    /// <summary>Saves a link the user edited, and reads it again.</summary>
    public async Task ChangeLink(LinkConfig link)
    {
        link.IsChanged = true; // what the user just typed wins over the file
        Sync();
        link.IsChanged = false;
        Save();
        _linkViews.Remove(link.Id);
        await ReadAgain(link);
    }

    public async Task ReadAgain(LinkConfig link)
    {
        await ReadLink(link);
        SaveChanged();
        Build();
        Changed?.Invoke();
    }

    public ProviderView? ViewOf(LinkConfig link) => Views.Find(v => v.Id == link.Id);

    public void RemoveLink(LinkConfig link)
    {
        Sync();
        Forget(link);
        Save();
        Build();
        Changed?.Invoke();
    }

    /// <param name="at">When, if the phone counted it while this PC was off.</param>
    public async Task Tap(LinkConfig link, int change, DateTimeOffset? at = null)
    {
        Sync();
        if (change > 0) link.Taps.Add((at ?? DateTimeOffset.Now).ToUnixTimeSeconds());
        else if (link.Taps.Count > 0) link.Taps.RemoveAt(link.Taps.Count - 1);
        long old = DateTimeOffset.Now.AddDays(-40).ToUnixTimeSeconds();
        link.Taps.RemoveAll(t => t < old);
        Save();
        await ReadAgain(link);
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
        int count = 0;
        foreach (var link in LinkList)
        {
            var v = _linkViews.TryGetValue(link.Id, out var known) ? known : new ProviderView { Id = link.Id, Name = link.Name, Link = link, Tab = KindInfo.Of(link.Kind).Tab, Headline = "Reading…" };
            // The first six have a color to themselves. After that, a color is only unique within its tab.
            var used = views.Where(x => x.Tab == v.Tab).Select(x => x.Slot).ToHashSet();
            v.Slot = count < 6 ? Colors[count] : Colors.FirstOrDefault(s => !used.Contains(s), -1);
            count++;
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
        if (v.Limits.Count == 0) v.Note = NeedsPlugin;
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
