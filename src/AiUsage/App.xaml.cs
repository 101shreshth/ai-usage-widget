using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace AiUsage;

public partial class App : Application
{
    // One copy for each data folder, so a test copy can run beside the real one.
    private static readonly string InstanceKey = Environment.GetEnvironmentVariable("AI_USAGE_DATA") is { } data ? "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data)))[..12] : "";
    private static readonly string ShowName = "AiUsageWidget.Show" + InstanceKey, ExitName = "AiUsageWidget.Exit" + InstanceKey;

    private readonly Hub _hub = new();
    private Settings _settings = new();
    private MainWindow? _window;
    private Forms.NotifyIcon? _tray;
    private Action? _onBalloon;
    private DispatcherTimer? _timer, _watchTimer;
    private EventWaitHandle? _show, _exit;
    private DateTimeOffset _nextCheck = DateTimeOffset.Now.AddMinutes(1);
    private bool _exiting, _isUpdating;
    private string[] _args = Array.Empty<string>();

    private bool Has(string name) => _args.Contains(name);
    private string? Arg(string name) { int i = Array.IndexOf(_args, name); return i >= 0 && i + 1 < _args.Length && !_args[i + 1].StartsWith("--", StringComparison.Ordinal) ? _args[i + 1] : null; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _args = e.Args;
        _settings = Settings.Load();
        bool isLook = Has("--snapshot") || Has("--check") || Has("--status") || Has("--link-snapshot") || Has("--options-snapshot") || Has("--setup-snapshot") || Has("--phone-figures");
        Ui.Zoom = isLook ? double.Parse(Arg("--zoom") ?? "1", CultureInfo.InvariantCulture) : Math.Clamp(_settings.TextSize, 1, 1.3);
        Theme.Apply(Has("--dark") || (!Has("--light") && Theme.IsDark(_settings)));

        if (isLook)
        {
            Paths.ReadOnly = true;
            await Look();
            Shutdown();
        }
        else if (Has("--add")) await AddFromCommand();
        else if (Has("--uninstall") || Has("--install")) SetUp(Has("--uninstall"), Has("--quiet"));
        else
        {
            if (Arg("--after") is { } pid) await Task.Run(() => Setup.WaitFor(pid));
            _settings = Settings.Load(); // the copy before this one may have saved something while it closed
            if (Setup.IsPackaged && !Setup.IsInstalled && !string.Equals(_settings.RunFrom, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) SetUp(false, false);
            else await StartWidget();
        }
    }

    // ---- commands ----

    /// <summary>Commands that only look: pictures, a check that this version runs here, and a report in JSON.</summary>
    private async Task Look()
    {
        if (Arg("--check") is { } check)
        {
            var w = new MainWindow(_hub, new Settings(), null);
            w.Measure(new System.Windows.Size(404, 2000));
            File.WriteAllText(check, Setup.Version);
            return;
        }
        await _hub.Watch(true);
        await _hub.Start();
        if (Has("--status"))
        {
            string json = Status();
            if (Arg("--status") is { } file) File.WriteAllText(file, json);
            else
            {
                using var o = Console.OpenStandardOutput();
                o.Write(System.Text.Encoding.UTF8.GetBytes(json + "\n"));
            }
            return;
        }
        var s = new Settings { Compact = Has("--compact"), Days = int.Parse(Arg("--days") ?? "1", CultureInfo.InvariantCulture), SpendDays = 30 };
        if (Enum.TryParse(Arg("--tab"), true, out Tab tab)) s.Tab = tab;
        if (Arg("--width") is { } wide) s.Width = double.Parse(wide, CultureInfo.InvariantCulture);
        if (Arg("--height") is { } high) s.Height = double.Parse(high, CultureInfo.InvariantCulture);
        if (Arg("--dump") is { } dump) Dump(dump);
        Phone.Mine = s;
        if (Arg("--phone-figures") is { } phone) File.WriteAllText(phone, Phone.Json(_hub, DateTimeOffset.Now, true, 0, Has("--direct")));
        if (Has("--phone-page")) s.PhoneKey = Secret.Protect(Phone.NewKey()); // a picture never shows the real code
        if (Arg("--snapshot") is { } picture) new MainWindow(_hub, s, null).Snapshot(picture);
        if (Arg("--link-snapshot") is { } link) new LinkWindow(_hub, KindInfo.All.FirstOrDefault(k => k.Code == Arg("--kind")), _hub.LinkList.FirstOrDefault(l => l.Name == Arg("--change")), Has("--mine")).Snapshot(link);
        if (Arg("--options-snapshot") is { } options) new SettingsWindow(s, Has("--help-page") ? "help" : Has("--phone-page") || Has("--phone-off-page") ? "phone" : "").Snapshot(options);
        if (Arg("--setup-snapshot") is { } setup) new SetupWindow(Has("--goodbye")).Snapshot(setup);
    }

    /// <summary>What is set up and what is missing, for an assistant that helps with the setup. Holds no keys.</summary>
    private string Status()
    {
        bool isRunning = EventWaitHandle.TryOpenExisting(ShowName, out var open);
        open?.Dispose();
        var claude = _hub.Views.FirstOrDefault(v => v.Id == "claude");
        return JsonSerializer.Serialize(new
        {
            version = Setup.Version,
            installedVersion = Setup.InstalledVersion,
            installFolder = Setup.Folder,
            isRunning,
            startsWithWindows = AutoStart.IsOn,
            updatesItself = Settings.Load().AutoUpdate,
            showsOnPhone = Settings.Load().PhoneKey is not null,
            claudeFound = claude is not null,
            claudeLimitsWork = claude?.Limits.Count > 0,
            services = _hub.Views.Select(v => new
            {
                name = v.Name, kind = v.Link is null ? v.Id : KindInfo.Of(v.Link.Kind).Code, tab = v.Tab.ToString().ToLowerInvariant(), shows = v.Big is null ? null : $"{v.Big} {v.BigUnit}",
                limits = v.Limits.Select(l => $"{l.Label} {l.Percent:0}%"), problem = v.IsProblem || v.Id is "claude" or "codex" ? v.Note : null,
            }),
            canAdd = KindInfo.All.Select(k => k.Code),
        }, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>
    /// --add CODE links a service. Those that need a key or sign-in open the link window, so that the user types it
    /// there and nobody else sees it. A key is never taken from the command line.
    /// </summary>
    private async Task AddFromCommand()
    {
        var kind = KindInfo.All.FirstOrDefault(k => k.Code == Arg("--add"));
        if (kind is null) { Shutdown(2); return; }
        _hub.LoadLinks();
        bool isReady = kind.Kind is LinkKind.WisprFlow or LinkKind.Counter || (kind.Kind == LinkKind.Feed && Arg("--source") is not null);
        if (!isReady)
        {
            var w = new LinkWindow(_hub, kind) { WindowStartupLocation = WindowStartupLocation.CenterScreen, ClosesItself = true };
            w.Closed += (_, _) => Shutdown(w.IsAdded ? 0 : 1);
            Ui.Present(w);
            return;
        }
        string name = Arg("--name") ?? kind.DefaultName;
        if (_hub.LinkList.Any(l => l.Kind == kind.Kind && (kind.Kind == LinkKind.WisprFlow || l.Name == name))) { Shutdown(); return; }
        var link = new LinkConfig { Kind = kind.Kind, Name = name[..Math.Min(30, name.Length)], Source = Arg("--source"), Period = Arg("--period") is ("5h" or "week" or "month") and var p ? p : "day" };
        if (double.TryParse(Arg("--limit"), NumberStyles.Number, CultureInfo.InvariantCulture, out double limit) && limit > 0) link.Limit = limit;
        if ((await Links.Read(link)).IsProblem) { Shutdown(1); return; }
        await _hub.AddLink(link);
        Shutdown();
    }

    private async void SetUp(bool isRemoval, bool isQuiet)
    {
        if (isQuiet)
        {
            try
            {
                if (isRemoval) await Task.Run(() => Setup.Uninstall(false));
                else if (!Setup.IsPackaged) { Shutdown(2); return; }
                else
                {
                    bool? auto = Has("--autostart") ? true : null;
                    bool icon = !Has("--no-desktop-icon") && Setup.InstalledVersion is null;
                    await Task.Run(() => { Setup.Install(auto, icon); Setup.StartInstalled(); });
                }
                Shutdown();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception) { Shutdown(1); }
            return;
        }
        var w = new SetupWindow(isRemoval);
        w.Closed += async (_, _) =>
        {
            if (!w.RunHere) { Shutdown(); return; }
            _settings.RunFrom = Environment.ProcessPath;
            _settings.Save();
            await StartWidget();
        };
        Ui.Present(w);
    }

    // ---- the widget ----

    private async Task StartWidget()
    {
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName, out bool isFirst);
        if (!isFirst)
        {
            _show.Set();
            Shutdown();
            return;
        }
        _exit = new EventWaitHandle(false, EventResetMode.AutoReset, ExitName);
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(ShowWidget), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(_exit, (_, _) => Dispatcher.BeginInvoke(Quit), null, -1, true);

        bool isNew = _settings.FinishSetup, isUpdated = _settings.LastVersion is not null && _settings.LastVersion != Setup.Version;
        await Task.Run(() => Setup.Finish(_settings));
        if (_settings.LastVersion != Setup.Version) { _settings.LastVersion = Setup.Version; _settings.Save(); }
        ApplyLook();
        SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(ApplyLook);

        AddTray();
        OpenWindow(isUpdated ? $"Updated to version {Setup.Version}" : null);
        if (isNew) ShowWidget();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _timer.Tick += async (_, _) =>
        {
            await _hub.Refresh(false);
            if (_settings.AutoUpdate && Setup.IsPackaged && DateTimeOffset.Now >= _nextCheck && _window is not { IsInUse: true }) await CheckForUpdate(false);
        };
        _hub.Changed += () => { UpdateTray(); Alert(); _ = _phone?.Push(); _ = Phone.Send(_hub, Secret.Read(_settings.PhoneKey)); };
        Phone.Mine = _settings;
        OpenLine();
        _watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _watchTimer.Tick += async (_, _) =>
        {
            await _hub.Reload();
            await _hub.Watch(_settings.ShowTasks);
            if (_phone is not null) await _phone.Push();
            PhonePush.Look(_hub, _settings);
            if (_settings.PhoneKey is not null && Phone.HasNews(_hub)) await Phone.Send(_hub, Secret.Read(_settings.PhoneKey));
        };
        _watchTimer.Start();
        await _hub.Watch(_settings.ShowTasks);
        await _hub.Start();
        _timer.Start();
        GC.Collect(2, GCCollectionMode.Aggressive, true, true); // the first read of the logs leaves a lot behind
        if (!Setup.IsPackaged) return;
        await Task.Delay(TimeSpan.FromSeconds(10)); // the version this one replaced has closed by now
        Setup.Remove(Setup.Beside(Environment.ProcessPath!, "old"));
    }

    /// <summary>Asks the running widget to close. False when none is listening.</summary>
    public static bool AskToExit()
    {
        if (!EventWaitHandle.TryOpenExisting(ExitName, out var exit)) return false;
        using (exit) exit.Set();
        return true;
    }

    internal void Quit()
    {
        _exiting = true;
        if (_tray is not null) _tray.Visible = false;
        Shutdown();
    }

    private async Task CheckForUpdate(bool isAsked)
    {
        if (_isUpdating) return;
        _isUpdating = true;
        try
        {
            var found = await Updater.Find();
            _nextCheck = DateTimeOffset.Now.AddDays(1);
            if (found is null)
            {
                if (isAsked) Say("You have the latest version", $"AI Usage {Setup.Version}", null);
                return;
            }
            if (isAsked) Say($"Getting version {found.Version}", "The widget restarts by itself when it is ready.", null);
            await Updater.Apply(found);
            while (_window is { IsInUse: true }) await Task.Delay(5000); // not while the user is typing or dragging
            if (_exiting) return;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
                { ArgumentList = { "--after", Environment.ProcessId.ToString(CultureInfo.InvariantCulture) }, UseShellExecute = false })?.Dispose();
            Quit();
        }
        catch (Exception e) when (Updater.IsFailure(e))
        {
            _nextCheck = DateTimeOffset.Now.AddHours(3);
            if (isAsked) Say("Couldn't update", e is System.Net.Http.HttpRequestException ? "GitHub couldn't be reached. Try again later." : e.Message, () => Ui.Open(Setup.Page + "/releases/latest"));
        }
        finally { _isUpdating = false; }
    }

    private void OpenWindow(string? notice = null)
    {
        _window = new MainWindow(_hub, _settings, ShowMenu, notice);
        _window.Closed += async (_, _) =>
        {
            // The desktop owns the widget, so a restart of Windows Explorer closes it. Open it again.
            if (_exiting) return;
            await Task.Delay(4000);
            if (!_exiting) OpenWindow();
        };
        _window.Covered += ExplainCovering;
        _window.Show();
    }

    private void ShowWidget() => _window?.Present();

    // ---- what the settings window changes ----

    private void ApplyLook()
    {
#pragma warning disable WFO5001 // colors the menu
        Forms.Application.SetColorMode(_settings.Look switch { "dark" => Forms.SystemColorMode.Dark, "light" => Forms.SystemColorMode.Classic, _ => Forms.SystemColorMode.System });
#pragma warning restore WFO5001
        Theme.Apply(Theme.IsDark(_settings));
        _window?.Render();
    }

    internal void SetLook(string? look) { _settings.Look = look; _settings.Save(); ApplyLook(); }

    internal void SetTextSize(double size)
    {
        double was = Ui.Zoom;
        _settings.TextSize = Ui.Zoom = size;
        _window?.Zoom(was);
    }

    internal async void SetTasks(bool isOn)
    {
        _settings.ShowTasks = isOn;
        _settings.Save();
        await _hub.Watch(isOn);
        _window?.Render();
    }

    internal void SetOnTop(bool isOn) => _window?.SetOnTop(isOn);
    /// <summary>On makes a new code. Off tells the phones to forget the figures.</summary>
    internal async Task SetPhone(bool isOn)
    {
        string? old = Secret.Read(_settings.PhoneKey), key = isOn ? Phone.NewKey() : null;
        _settings.PhoneKey = Secret.Protect(key);
        _settings.Save();
        (_settings.Phones, _settings.PhoneHeard, _settings.PhoneSince, _settings.Pushes, _settings.PushKey) = (new(), new(), null, new(), null);
        if (_phone is not null) await _phone.Tell(Phone.Off());
        OpenLine();
        if (old is not null) await Phone.Stop(old);
        await Phone.Send(_hub, key, true);
    }

    private PhoneLine? _phone;

    /// <summary>The names of the phones that are connected over the Wi-Fi now.</summary>
    internal static List<string> PhonesOnLine() => (Current as App)?._phone?.Names.ToList() ?? new();

    /// <summary>A setting changed that the phone should know.</summary>
    internal static void TellPhone() { if (Current is App { _phone: { } phone }) _ = phone.Push(); }

    private void OpenLine()
    {
        _phone?.Dispose();
        _phone = Secret.Read(_settings.PhoneKey) is { } key && !Paths.ReadOnly ? new PhoneLine(key, _hub, _settings, Answer) : null;
    }

    private Higgsfield.Begun? _signingIn;

    /// <summary>
    /// The user signs in to Higgsfield on the phone. First this PC makes the address of the page, and the phone opens it. Then
    /// the phone hands back what the page answered. That is of use only to this PC, which keeps the sign-in.
    /// </summary>
    private async Task<string?> SignIn(PhoneAsk a, LinkConfig? link)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        if (a.Number("port") is > 1023 and < 65536 and var port)
        {
            _signingIn = await Higgsfield.Begin((int)port, limit.Token);
            a.Open = _signingIn.Page;
            return null;
        }
        if (_signingIn is not { } b || a.Text("state") != b.State || a.Text("answer") is not { Length: > 0 and < 4000 } code) return "This sign-in has ended. Try again.";
        _signingIn = null;
        var next = new LinkConfig { Kind = LinkKind.Higgsfield, Name = KindInfo.Of(LinkKind.Higgsfield).DefaultName };
        if (link?.Kind == LinkKind.Higgsfield) next.TakeFrom(link); else link = null;
        next.Key = await Higgsfield.Finish(b, code, limit.Token);
        var tried = await Links.Read(next);
        if (tried.IsRefused) return tried.Note;
        // A sign-in that worked is kept when only the reading failed. The widget says so and tries again by itself.
        if (link is null) { next.IsChanged = false; await _hub.AddLink(next); }
        else { link.TakeFrom(next); await _hub.ChangeLink(link); }
        return null;
    }

    /// <summary>Does what the user tapped on the phone. Returns what went wrong, or null.</summary>
    private async Task<string?> Answer(PhoneAsk a)
    {
        const string gone = "That service is no longer on the widget.";
        if (_settings.PhoneOnlyLooks && a.Do is not ("refresh" or "push")) return "Your PC lets phones only look. You can change that on its Phone page.";
        LinkConfig? link = a.Text("service") is { Length: > 0 } id ? _hub.LinkList.Find(l => Phone.Ref(l) == id) : null;
        switch (a.Do)
        {
            case "refresh":
                await _hub.Refresh(true);
                return null;
            case "push": return await PhonePush.Answer(a, _settings);
            case "tap":
                if (link?.Kind != LinkKind.Counter) return gone;
                await _hub.Tap(link, a.Number("by") < 0 ? -1 : 1, a.At);
                return null;
            case "set":
                if (a.Flag("alerts") is { } alerts) { _settings.Alerts = alerts; _settings.Save(); }
                if (a.Flag("tasks") is { } tasks) { _settings.ShowTasks = tasks; _settings.Save(); await _hub.Watch(tasks); _window?.Render(); }
                return null;
            case "remove":
                if (link is null) return gone;
                _hub.RemoveLink(link);
                return null;
            case "sign-in":
                if (!a.IsDirect) return "To sign in, connect your phone to the same Wi-Fi as your PC.";
                try { return await SignIn(a, link); }
                catch (LinkException e) { return e.Message; }
                catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException) { return "Couldn\u2019t reach Higgsfield. Check your PC\u2019s internet connection."; }
            case "add" or "change":
                if (a.Do == "change" && link is null) return gone;
                if (a.Do == "add" && KindInfo.All.FirstOrDefault(k => k.Code == a.Text("code")) is not { Kind: not (LinkKind.Feed or LinkKind.Higgsfield) }) return "Add this one on your PC.";
                // A key never goes through someone else's server, not even encrypted.
                if (a.Has("key") && !a.IsDirect) return "To send a key, connect your phone to the same Wi-Fi as your PC.";
                var kind = link is null ? KindInfo.All.First(k => k.Code == a.Text("code")) : KindInfo.Of(link.Kind);
                var next = new LinkConfig { Kind = kind.Kind, Name = link?.Name ?? kind.DefaultName };
                if (link is not null) next.TakeFrom(link);
                if (a.Text("name")?.Trim() is { Length: > 0 and <= 30 } name) next.Name = name;
                if (a.Has("limit")) next.Limit = a.Number("limit") is > 0 and < 1e9 and var limit ? limit : null;
                if (a.Text("period") is "5h" or "day" or "week" or "month") next.Period = a.Text("period")!;
                if (a.Text("key")?.Trim() is { Length: > 0 and < 2000 } key) next.Key = key;
                if (kind.NeedsKey && next.Key is null) return "It needs a key.";
                if (link is null || next.KeyProtected != link.KeyProtected)
                {
                    var tried = await Links.Read(next);
                    if (tried.IsProblem) return tried.Note ?? "That didn\u2019t work.";
                }
                if (link is null) { next.IsChanged = false; await _hub.AddLink(next); }
                else { link.TakeFrom(next); await _hub.ChangeLink(link); }
                return null;
            default: return "The widget on your PC is older than this app. Update it there.";
        }
    }

    internal void LookForUpdate() => _ = CheckForUpdate(true);
    internal void ResetPlace() => _window?.ResetPlace();

    /// <summary>A Windows message when something is about to run out, or is ready again.</summary>
    private void Alert()
    {
        if (!_hub.Ready) return;
        string before = JsonSerializer.Serialize(_settings.Told);
        var news = Alerts.Check(_hub.Views, _settings.Told, DateTimeOffset.Now);
        if (JsonSerializer.Serialize(_settings.Told) != before) _settings.Save();
        if (!_settings.Alerts || news.Count == 0) return;
        foreach (var n in news) { Phone.Told.Add((DateTimeOffset.Now, n.Title, n.Text)); PhonePush.Tell(_settings, n.Title, n.Text); }
        Say(news[0].Title, string.Join("\n", news.Skip(1).Select(n => n.Title + ".").Prepend(news[0].Text)), ShowWidget);
    }

    private void Say(string title, string text, Action? onClick)
    {
        _onBalloon = onClick;
        if (Links.IsTest) { File.AppendAllText(Path.Combine(Paths.Data, "said.txt"), $"{title} | {text}\n"); return; }
        _tray?.ShowBalloonTip(10000, title, text, Forms.ToolTipIcon.None);
    }

    /// <summary>Said once: the widget lives on the desktop, so open windows can hide it.</summary>
    private void ExplainCovering()
    {
        if (_settings.KnowsAboutCovering) return;
        _settings.KnowsAboutCovering = true;
        _settings.Save();
        Say("The widget is behind your windows", "It sits on the desktop. Press Win+D to see it, or click here to keep it on top.", () => _window?.SetOnTop(true));
    }

    private void AddTray()
    {
        using var stream = GetResourceStream(new Uri("pack://application:,,,/app.ico"))!.Stream;
        _tray = new Forms.NotifyIcon { Icon = new Icon(stream, Forms.SystemInformation.SmallIconSize), Text = "AI Usage", Visible = true };
        _tray.MouseClick += (_, a) => { if (a.Button == Forms.MouseButtons.Left) ShowWidget(); };
        _tray.BalloonTipClicked += (_, _) => _onBalloon?.Invoke();
        _tray.ContextMenuStrip = Menu();
    }

    private void UpdateTray()
    {
        if (_tray is null) return;
        var lines = _hub.Views.Where(v => v.Limits.Count > 0)
            .Select(v => $"{v.Name}: " + string.Join(", ", v.Limits.Select(l => $"{l.Label.ToLower(CultureInfo.CurrentCulture)} {l.Percent:0}% used")));
        string text = string.Join("\n", lines);
        _tray.Text = text.Length == 0 ? "AI Usage" : text.Length > 120 ? text[..120] : text;
    }

    private void ShowMenu() => Menu().Show(Forms.Cursor.Position);

    private Forms.ContextMenuStrip Menu()
    {
        var m = new Forms.ContextMenuStrip();
        m.Opening += (_, _) => Fill(m);
        Fill(m);
        return m;
    }

    private void Fill(Forms.ContextMenuStrip m)
    {
        m.Items.Clear();
        void Item(string text, Action run) => m.Items.Add(new Forms.ToolStripMenuItem(text, null, (_, _) => run()));

        if (_window is { IsVisible: true }) Item("Hide widget", () => _window.Hide());
        else Item("Show widget", ShowWidget);
        Item(_window?.IsSmall == true ? "Show more" : "Show less", () => _window?.ToggleSize());
        Item("Refresh now", () => _ = _hub.Refresh(true));
        m.Items.Add(new Forms.ToolStripSeparator());
        Item("Add a service\u2026", () => _window?.OpenLinks());
        Item("Show on your phone\u2026", () => _window?.OpenSettings("phone"));
        Item("Settings\u2026", () => _window?.OpenSettings());
        Item("Help", () => _window?.OpenSettings("help"));
        m.Items.Add(new Forms.ToolStripSeparator());
        Item("Exit", Quit);
    }

    /// <summary>Totals by LLM and model, to compare with the raw logs.</summary>
    private void Dump(string path)
    {
        var rows = new[] { 1, 7, 30 }.SelectMany(days => _hub.Tokens(DateTimeOffset.Now.AddDays(-days)).GroupBy(r => (r.Provider, r.Model))
            .Select(g => new
            {
                days, g.Key.Provider, g.Key.Model, replies = g.Count(), input = g.Sum(r => r.Input), output = g.Sum(r => r.Output),
                cacheRead = g.Sum(r => r.CacheRead), cacheWrite = g.Sum(r => r.Write5m + r.Write1h), usd = g.Sum(r => Prices.Cost(r) ?? 0),
            }));
        File.WriteAllText(path, JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
    }
}
