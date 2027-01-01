using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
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
    private static readonly string InstanceName = "AiUsageWidget.Show" + (Environment.GetEnvironmentVariable("AI_USAGE_DATA") is { } data ? "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data)))[..12] : "");

    private readonly Hub _hub = new();
    private Settings _settings = new();
    private MainWindow? _window;
    private Forms.NotifyIcon? _tray;
    private DispatcherTimer? _timer, _watchTimer;
    private EventWaitHandle? _show;
    private bool _exiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? Arg(string name) { int i = Array.IndexOf(e.Args, name); return i >= 0 && i + 1 < e.Args.Length ? e.Args[i + 1] : null; }

        Theme.Apply(e.Args.Contains("--dark") || (!e.Args.Contains("--light") && Theme.SystemIsDark));

        if (Arg("--snapshot") is { } picture)
        {
            var s = new Settings { Compact = e.Args.Contains("--compact"), Days = int.Parse(Arg("--days") ?? "1", CultureInfo.InvariantCulture) };
            if (Arg("--width") is { } wide) s.Width = double.Parse(wide, CultureInfo.InvariantCulture);
            if (Arg("--height") is { } high) s.Height = double.Parse(high, CultureInfo.InvariantCulture);
            await _hub.Watch(true);
            await _hub.Start();
            if (Arg("--dump") is { } dump) Dump(dump);
            new MainWindow(_hub, s, null).Snapshot(picture);
            if (Arg("--link-snapshot") is { } link) new LinkWindow(_hub).Snapshot(link);
            Shutdown();
            return;
        }

        _show = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName, out bool isFirst);
        if (!isFirst)
        {
            _show.Set();
            Shutdown();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(ShowWidget), null, -1, false);

        _settings = Settings.Load();
#pragma warning disable WFO5001 // follows the Windows light or dark setting
        Forms.Application.SetColorMode(Forms.SystemColorMode.System);
#pragma warning restore WFO5001
        SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(() => { Theme.Apply(Theme.SystemIsDark); _window?.Render(); });

        AddTray();
        OpenWindow();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _timer.Tick += async (_, _) => await _hub.Refresh(false);
        _hub.Changed += UpdateTray;
        _watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _watchTimer.Tick += async (_, _) => await _hub.Watch(_settings.ShowTasks);
        _watchTimer.Start();
        await _hub.Watch(_settings.ShowTasks);
        await _hub.Start();
        _timer.Start();
    }

    private void OpenWindow()
    {
        _window = new MainWindow(_hub, _settings, ShowMenu);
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

    /// <summary>Said once: the widget lives on the desktop, so open windows can hide it.</summary>
    private void ExplainCovering()
    {
        if (_settings.KnowsAboutCovering) return;
        _settings.KnowsAboutCovering = true;
        _settings.Save();
        _tray?.ShowBalloonTip(10000, "The widget is behind your windows", "It sits on the desktop. Press Win+D to see it, or click here to keep it on top.", Forms.ToolTipIcon.None);
    }

    private void AddTray()
    {
        using var stream = GetResourceStream(new Uri("pack://application:,,,/app.ico"))!.Stream;
        _tray = new Forms.NotifyIcon { Icon = new Icon(stream, Forms.SystemInformation.SmallIconSize), Text = "AI Usage", Visible = true };
        _tray.MouseClick += (_, a) => { if (a.Button == Forms.MouseButtons.Left) ShowWidget(); };
        _tray.BalloonTipClicked += (_, _) => _window?.SetOnTop(true);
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
        Item("Link an LLM…", () => _window?.OpenLinks());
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
        Item("Exit", () =>
        {
            _exiting = true;
            if (_tray is not null) _tray.Visible = false;
            Shutdown();
        });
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
