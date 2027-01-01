using System;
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
        Theme.Apply(Has("--dark") || (!Has("--light") && Theme.SystemIsDark));

        if (Has("--snapshot") || Has("--check") || Has("--status"))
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
            _settings = Settings.Load();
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
        if (Arg("--snapshot") is { } picture) new MainWindow(_hub, s, null).Snapshot(picture);
        if (Arg("--link-snapshot") is { } link) new LinkWindow(_hub, s.Tab, KindInfo.All.FirstOrDefault(k => k.Code == Arg("--kind"))).Snapshot(link);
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
            var w = new LinkWindow(_hub, kind.Tab, kind) { WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowInTaskbar = true };
            w.Closed += (_, _) => Shutdown(w.IsAdded ? 0 : 1);
            w.Show();
            w.Activate();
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
        w.Show();
        w.Activate();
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
#pragma warning disable WFO5001 // follows the Windows light or dark setting
        Forms.Application.SetColorMode(Forms.SystemColorMode.System);
#pragma warning restore WFO5001
        SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(() => { Theme.Apply(Theme.SystemIsDark); _window?.Render(); });

        AddTray();
        OpenWindow(isUpdated ? $"Updated to version {Setup.Version}" : null);
        if (isNew) ShowWidget();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _timer.Tick += async (_, _) =>
        {
            await _hub.Refresh(false);
            if (_settings.AutoUpdate && Setup.IsPackaged && DateTimeOffset.Now >= _nextCheck && _window is not { IsInUse: true }) await CheckForUpdate(false);
        };
        _hub.Changed += UpdateTray;
        _watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _watchTimer.Tick += async (_, _) =>
        {
            await _hub.Reload();
            await _hub.Watch(_settings.ShowTasks);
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

    private void Quit()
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

    private void Say(string title, string text, Action? onClick)
    {
        _onBalloon = onClick;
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
            .Select(v => $"{v.Name}: " + string.Join(", ", v.Limits.Select(l => $"{l.Label} {l.Percent:0}%")));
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
        void Item(string text, Action run, bool? on = null) =>
            m.Items.Add(new Forms.ToolStripMenuItem(text, null, (_, _) => run()) { Checked = on ?? false });

        if (_window is { IsVisible: true }) Item("Hide widget", () => _window.Hide());
        else Item("Show widget", ShowWidget);
        Item("Refresh now", () => _ = _hub.Refresh(true));
        Item("Link a service…", () => _window?.OpenLinks());
        m.Items.Add(new Forms.ToolStripSeparator());
        Item("Small size", () => _window?.ToggleSize(), _window?.IsSmall);
        Item("Reset size", () => _window?.ResetSize());
        Item("Show current tasks", async () =>
        {
            _settings.ShowTasks = !_settings.ShowTasks;
            _settings.Save();
            await _hub.Watch(_settings.ShowTasks);
            _window?.Render();
        }, _settings.ShowTasks);
        Item("Keep on top of other windows", () => _window?.SetOnTop(!_settings.OnTop), _settings.OnTop);
        Item("Start with Windows", () => AutoStart.IsOn = !AutoStart.IsOn, AutoStart.IsOn);
        m.Items.Add(new Forms.ToolStripSeparator());
        if (Setup.IsPackaged)
        {
            Item("Update automatically", () => { _settings.AutoUpdate = !_settings.AutoUpdate; _settings.Save(); }, _settings.AutoUpdate);
            Item("Check for updates", () => _ = CheckForUpdate(true));
        }
        Item($"About version {Setup.Version}", () => Ui.Open(Setup.Page));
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
