using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace AiUsage;

public sealed partial class MainWindow : Window
{
    // Chrome is the shadow margin and border around the content.
    private const double Chrome = 26, Shadow = 12, Narrowest = 330, Widest = 620, Shortest = 150, LowChart = 64, UsualChart = 112, TallChart = 312;

    private readonly Hub _hub;
    private readonly Settings _settings;
    private readonly Action? _menu;
    private readonly StackPanel _body = new() { Margin = new Thickness(16, 10, 16, 16) };
    private readonly StackPanel _tasks = new();
    private readonly ScrollViewer _scroll;

    /// <summary>Parts that come and go with the size: shown from this level up, or below it when negative.</summary>
    private readonly List<(FrameworkElement Part, int Level)> _parts = new(), _taskParts = new();
    private int _level;
    private ColumnChart? _chart;
    private Button? _sizeButton;
    private DesktopPin? _pin;
    private LinkWindow? _links;
    private bool _isHandling, _wasMoved;
    private string? _notice;

    /// <summary>The user put the widget down where another window then covered it.</summary>
    public event Action? Covered;

    /// <summary>The user is dragging the widget or filling in a link, so this is no time to restart it.</summary>
    public bool IsInUse => _isHandling || _links is { IsLoaded: true };

    public MainWindow(Hub hub, Settings settings, Action? menu, string? notice = null)
    {
        (_hub, _settings, _menu, _notice) = (hub, settings, menu, notice);
        Ui.Frame(this, "AI Usage", Math.Clamp(settings.Width, Narrowest, Widest));
        ShowInTaskbar = false;
        ShowActivated = false;
        _scroll = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var shell = Ui.Shell(_scroll);
        if (menu is not null) AddHandles(shell);
        Content = shell;
        Render();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (_menu is null) return;
        _pin = new DesktopPin(this);
        if (_settings.X is null || _settings.Y is null)
        {
            var area = Forms.Screen.PrimaryScreen!.WorkingArea;
            (_settings.X, _settings.Y) = (area.Right - (int)(Width * Scale), area.Top);
        }
        _pin.MoveTo(_settings.X!.Value, _settings.Y!.Value);
        Fit();
        Stay();
        _pin.Set(_settings.OnTop);

        Action tasks = () => { RenderTasks(); Fit(); };
        EventHandler screens = (_, _) => Dispatcher.BeginInvoke(() => { Fit(); Stay(); });
        _hub.Changed += OnHubChanged;
        _hub.TasksChanged += tasks;
        SystemEvents.DisplaySettingsChanged += screens;
        Closed += (_, _) =>
        {
            _hub.Changed -= OnHubChanged;
            _hub.TasksChanged -= tasks;
            SystemEvents.DisplaySettingsChanged -= screens;
        };
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(Stay, System.Windows.Threading.DispatcherPriority.Loaded); // the window itself changes size only after this event
        PreviewMouseLeftButtonDown += (_, _) => _pin.Lift();
        MouseLeftButtonDown += (_, a) => { if (a.ButtonState == MouseButtonState.Pressed) Drag(); };
        MouseRightButtonUp += (_, _) => _menu();
        Deactivated += async (_, _) =>
        {
            if (_isHandling) return;
            _pin.Settle();
            if (!_wasMoved || _settings.OnTop) return;
            _wasMoved = false;
            await Task.Delay(500);
            if (IsVisible && !IsActive && _pin.IsCovered) Covered?.Invoke();
        };
    }

    private void OnHubChanged() => Dispatcher.BeginInvoke(Render);

    // ---- place and size ----

    private void Drag()
    {
        var from = _pin!.Place;
        Handle(true);
        try { DragMove(); }
        finally { Handle(false); }
        var to = _pin.Place;
        if (to.Left == from.Left && to.Top == from.Top) return;
        (_settings.X, _settings.Y) = (to.Left, to.Top);
        _settings.Save();
        _wasMoved = true;
        Fit();
        Stay();
    }

    private void Handle(bool isOn)
    {
        _isHandling = isOn;
        _pin!.Hold(isOn);
        if (!isOn && !IsActive) Activate();
    }

    private double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    /// <summary>The free part of the screen the widget belongs to, in window coordinates.</summary>
    private System.Drawing.Rectangle Area() =>
        Forms.Screen.FromPoint(new System.Drawing.Point(_settings.X!.Value + (int)(Width * Scale / 2), _settings.Y!.Value + 40)).WorkingArea;

    /// <summary>Keeps the whole widget on its screen. When it grows too tall it slides up, and back down later.</summary>
    private void Stay()
    {
        if (_pin is null || _isHandling) return;
        var r = _pin.Place;
        var area = Area();
        int edge = (int)((Shadow - 4) * Scale);
        int left = Math.Max(area.Left - edge, Math.Min(_settings.X!.Value, area.Right + edge - r.Width));
        int top = Math.Max(area.Top - edge, Math.Min(_settings.Y!.Value, area.Bottom + edge - r.Height));
        if (left != r.Left || top != r.Top) _pin.MoveTo(left, top);
    }

    private void AddHandles(Grid shell)
    {
        var see = new FrameworkElementFactory(typeof(Border));
        see.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(1, 0, 0, 0))); // fully clear would let clicks through
        var template = new ControlTemplate(typeof(Thumb)) { VisualTree = see };

        void Add(HorizontalAlignment h, VerticalAlignment v, Cursor cursor)
        {
            bool isBottom = h == HorizontalAlignment.Stretch, isSide = v == VerticalAlignment.Stretch;
            var t = new Thumb
            {
                Template = template, HorizontalAlignment = h, VerticalAlignment = v, Cursor = cursor, Focusable = false,
                Width = isBottom ? double.NaN : isSide ? 10 : 18, Height = isSide ? double.NaN : isBottom ? 10 : 18,
                Margin = new Thickness(h == HorizontalAlignment.Left ? -4 : 0, 0, h == HorizontalAlignment.Right ? -4 : 0, isSide ? 0 : -4),
            };
            AutomationProperties.SetName(t, "Change size");
            DesktopPin.Box box = default;
            System.Drawing.Point grip = default;
            double wide = 0, high = 0, scale = 1;
            t.DragStarted += (_, _) =>
            {
                Handle(true);
                (box, grip, wide, high, scale) = (_pin!.Place, Forms.Cursor.Position, ActualWidth, ActualHeight, Scale);
            };
            t.DragDelta += (_, _) =>
            {
                var at = Forms.Cursor.Position;
                if (!isBottom)
                {
                    int dx = at.X - grip.X;
                    _settings.Width = Width = Math.Round(Math.Clamp(wide + (h == HorizontalAlignment.Left ? -dx : dx) / scale, Narrowest, Widest));
                    if (h == HorizontalAlignment.Left) _pin!.MoveTo(box.Right - (int)Math.Round(Width * scale), box.Top);
                }
                if (!isSide)
                {
                    _settings.Compact = false;
                    _settings.Height = Math.Round(Math.Max(Shortest, high + (at.Y - grip.Y) / scale));
                }
                Fit();
            };
            t.DragCompleted += (_, _) =>
            {
                Handle(false);
                var now = _pin!.Place;
                (_settings.X, _settings.Y) = (now.Left, now.Top);
                _settings.Save();
                Fit();
                Stay();
            };
            shell.Children.Add(t);
        }
        Add(HorizontalAlignment.Left, VerticalAlignment.Stretch, Cursors.SizeWE);
        Add(HorizontalAlignment.Right, VerticalAlignment.Stretch, Cursors.SizeWE);
        Add(HorizontalAlignment.Stretch, VerticalAlignment.Bottom, Cursors.SizeNS);
        Add(HorizontalAlignment.Left, VerticalAlignment.Bottom, Cursors.SizeNESW);
        Add(HorizontalAlignment.Right, VerticalAlignment.Bottom, Cursors.SizeNWSE);
    }

    /// <summary>
    /// Shows as much as the chosen height holds. 0: limits and the current step. 1: every step, and the pace.
    /// 2: the token chart. 3: the model list.
    /// </summary>
    private void Fit()
    {
        double screen = _pin is null ? double.PositiveInfinity : Area().Height / Scale - Chrome;
        double room = _settings.Compact ? 0 : Math.Min(screen, _settings.Height - Chrome ?? double.PositiveInfinity);
        var size = new Size(Width - Chrome, double.PositiveInfinity);
        if (_chart is not null) { _chart.Height = LowChart; Remeasure(_chart); }
        for (_level = 3; ; _level--)
        {
            foreach (var (part, level) in _parts.Concat(_taskParts))
            {
                part.Visibility = (level < 0 ? _level < -level : _level >= level) ? Visibility.Visible : Visibility.Collapsed;
                Remeasure(part);
            }
            _body.Measure(size);
            if (_level == 0 || _body.DesiredSize.Height <= room + 0.5) break;
        }
        // The chart takes the room that is left over.
        if (_chart is not null && _level >= 2)
            _chart.Height = Math.Clamp(LowChart + room - _body.DesiredSize.Height - 4, LowChart, _settings.Height is null ? UsualChart : TallChart);
        if (_chart is not null) Remeasure(_chart);
        _scroll.MaxHeight = _settings.Compact ? screen : Math.Max(Shortest - Chrome, room);
        if (_sizeButton is null) return;
        _sizeButton.Content = IsSmall ? "\uE70D" : "\uE70E";
        _sizeButton.ToolTip = IsSmall ? "Show details" : "Small size";
        AutomationProperties.SetName(_sizeButton, IsSmall ? "Show details" : "Small size");
    }

    /// <summary>WPF tells only the direct parent that a part changed size, and the whole content is measured here.</summary>
    private void Remeasure(UIElement part)
    {
        for (DependencyObject? e = part; e is UIElement u; e = VisualTreeHelper.GetParent(e))
        {
            u.InvalidateMeasure();
            if (e == _body) return;
        }
    }

    public bool IsSmall => _level == 0;

    public void ToggleSize()
    {
        _settings.Compact = !IsSmall;
        Fit();
        if (!_settings.Compact && IsSmall) { _settings.Height = null; Fit(); }
        _settings.Save();
    }

    public void ResetSize()
    {
        (_settings.Width, _settings.Height, _settings.Compact) = (Settings.FirstWidth, null, false);
        Width = _settings.Width;
        _settings.Save();
        Fit();
    }

    public void SetOnTop(bool on) { _settings.OnTop = on; _settings.Save(); _pin?.Set(on); }

    /// <summary>Brings the widget in front of other windows, until the user clicks somewhere else.</summary>
    public void Present()
    {
        Show();
        Stay();
        _pin?.Lift();
        Activate();
        BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(450)) { FillBehavior = FillBehavior.Stop });
    }

    public void OpenLinks()
    {
        if (_links is { IsLoaded: true }) { _links.Activate(); return; }
        _links = new LinkWindow(_hub, _settings.Tab) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
        _links.Show();
        _links.Activate();
    }

    public void Snapshot(string path) => Ui.SavePicture(this, path);

    // ---- drawing ----

    public void Render()
    {
        var now = DateTimeOffset.Now;
        string? focus = IsKeyboardFocusWithin ? (Keyboard.FocusedElement as FrameworkElement)?.Tag as string : null;
        _body.Children.Clear();
        _parts.Clear();
        _chart = null;
        _body.Children.Add(Header(now));
        if (_notice is not null) _body.Children.Add(Notice(_notice));
        _body.Children.Add(Tabs());
        RenderTasks();
        var mine = _hub.Views.Where(v => v.Tab == _settings.Tab).ToList();
        if (_settings.Tab == Tab.Overview) Overview(mine, now);
        else
        {
            foreach (var v in mine) _body.Children.Add(Card(v, now));
            if (mine.Count == 0) _body.Children.Add(Empty(_settings.Tab));
            if (_settings.Tab == Tab.Api && Spending(mine) is { } spending) { _parts.Add((spending, 2)); _body.Children.Add(spending); }
        }
        Fit();
        // Drawing again makes new buttons, so whoever uses the keyboard is put back on the same one.
        if (focus is not null) Dispatcher.BeginInvoke(() => Find(_body, focus)?.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static FrameworkElement? Find(DependencyObject from, string tag)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<FrameworkElement>())
            if (child.Tag as string == tag) return child;
            else if (Find(child, tag) is { } found) return found;
        return null;
    }

    private void Overview(List<ProviderView> mine, DateTimeOffset now)
    {
        _body.Children.Add(_tasks);
        foreach (var v in mine) _body.Children.Add(Card(v, now));
        if (mine.Count == 0)
        {
            var empty = Ui.Text(_hub.Ready ? "Claude Code and Codex weren't found on this PC. Link another service with the + button." : "Reading your usage\u2026", 13, "Ink2", wrap: true);
            empty.Margin = new Thickness(0, 14, 0, 4);
            _body.Children.Add(empty);
        }
        var others = _hub.Views.Where(v => v.Tab != Tab.Overview && (v.Big is not null || v.IsProblem)).ToList();
        if (others.Count > 0)
        {
            var list = Others(others);
            _parts.Add((list, 1));
            _body.Children.Add(list);
        }
        var tokens = Tokens(now);
        _parts.Add((tokens, 2));
        _body.Children.Add(tokens);
    }

    /// <summary>Shown after the app updated itself, until it is closed.</summary>
    private FrameworkElement Notice(string text)
    {
        void Close() { _notice = null; Render(); }
        var see = Ui.Button("What's new", false, () => { Ui.Open(Setup.Page + "/releases/latest"); Close(); });
        (see.FontSize, see.Padding) = (12, new Thickness(10, 4, 10, 4));
        var box = new Border { Child = Ui.Split(Ui.Text(text, 12), Ui.Row(see, Ui.IconButton("\uE8BB", "Close this note", Close))), CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 4, 4, 4), Margin = new Thickness(0, 6, 0, 0) };
        box.SetResourceReference(Border.BackgroundProperty, "Track");
        return box;
    }

    /// <summary>What Claude Code and Codex are working on, the current step and the ones around it.</summary>
    private void RenderTasks()
    {
        _tasks.Children.Clear();
        _taskParts.Clear();
        if (!_settings.ShowTasks || _settings.Tab != Tab.Overview) return;
        var now = DateTimeOffset.Now;
        var list = _hub.Tasks;
        if (list.Count == 0)
        {
            var none = Ui.Text("No task running right now", 12, "Ink2");
            none.Margin = new Thickness(0, 8, 0, 0);
            _taskParts.Add((none, 1));
            _tasks.Children.Add(none);
        }
        for (int i = 0; i < Math.Min(3, list.Count); i++)
        {
            var card = TaskCard(list[i], now, i == 0);
            if (i > 0 || !list[i].IsWorking) _taskParts.Add((card, 1)); // the smallest size has room for one
            _tasks.Children.Add(card);
        }
        if (list.Count > 3)
        {
            var more = Ui.Text($"{list.Count - 3} more", 11, "Ink2");
            more.Margin = new Thickness(16, 6, 0, 0);
            _taskParts.Add((more, 1));
            _tasks.Children.Add(more);
        }
        var line = Line(12, 0);
        if (!list.Any(t => t.IsWorking)) _taskParts.Add((line, 1));
        _tasks.Children.Add(line);
    }

    private FrameworkElement TaskCard(TaskView t, DateTimeOffset now, bool isFirst)
    {
        string took = now - t.Started < TimeSpan.FromMinutes(1) ? "just started" : Fmt.Span(now - t.Started);
        bool hasSteps = t.Steps.Count > 0;

        FrameworkElement state;
        if (t.NeedsYou)
        {
            var icon = Ui.Icon("\uE7BA", 12, "Warn");
            icon.Margin = new Thickness(0, 0, 5, 0);
            state = Ui.Row(icon, Ui.Text("Needs you", 12));
        }
        else if (t.IsWorking) state = Ui.Text(hasSteps ? $"Step {t.Number} of {t.Steps.Count}" : took, 12, hasSteps ? "Ink" : "Ink2");
        else state = Ui.Text((t.IsFinished ? "Finished " : $"Paused at step {t.Number} of {t.Steps.Count}, ") + Fmt.When(t.Last, now), 12, "Ink2");
        state.Margin = new Thickness(10, 0, 0, 0);

        var name = Ui.Split(Ui.Dot(t.Slot), Ui.Text(t.Title, 13, bold: true));
        Flip(name, GridLength.Auto);

        var card = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Background = Brushes.Transparent };
        card.Children.Add(Ui.Split(name, state));

        if (t.IsWorking && hasSteps)
        {
            var bar = new UniformGrid { Rows = 1, Height = 5, Margin = new Thickness(0, 8, -3, 0) };
            foreach (var s in t.Steps)
            {
                var part = new Border { CornerRadius = new CornerRadius(2.5), Margin = new Thickness(0, 0, 3, 0), Opacity = s.State == StepState.Current ? 0.5 : 1 };
                part.SetResourceReference(Border.BackgroundProperty, s.State == StepState.Pending ? "Track" : "S" + t.Slot);
                bar.Children.Add(part);
            }
            card.Children.Add(bar);
        }

        if (t.IsWorking)
        {
            var current = Ui.Split(Ui.Text(hasSteps ? t.Steps[t.Number - 1].Text : t.Activity, 12, "Ink2"), Ui.Text(hasSteps ? took : "", 11, "Ink2"));
            current.Margin = new Thickness(0, 6, 0, 0);
            card.Children.Add(current);
            if (isFirst && hasSteps)
            {
                _taskParts.Add((current, -1));
                var steps = Steps(t, took);
                _taskParts.Add((steps, 1));
                card.Children.Add(steps);
            }
        }

        var about = new List<string> { $"{t.App}: {t.Title}", $"Started {Fmt.When(t.Started, now)}" + (t.IsWorking ? $". Now: {t.Activity.ToLower(CultureInfo.CurrentCulture)}" : "") };
        about.AddRange(t.Steps.Select((s, i) => $"{i + 1}. {s.Text}" + s.State switch { StepState.Done => " (done)", StepState.Current => " (now)", _ => "" }));
        card.ToolTip = new TextBlock { Text = string.Join("\n", about) };
        AutomationProperties.SetName(card, string.Join(". ", about));
        return card;
    }

    /// <summary>Gives the left part this width and the right part the rest.</summary>
    private static void Flip(Grid split, GridLength left)
    {
        split.ColumnDefinitions[0].Width = left;
        split.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
    }

    private static StackPanel Steps(TaskView t, string took)
    {
        const int most = 8, around = 6;
        var list = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        void Row(FrameworkElement mark, string text, string ink, bool bold = false, string right = "")
        {
            mark.HorizontalAlignment = HorizontalAlignment.Left;
            mark.Margin = new Thickness(0);
            var r = Ui.Split(mark, Ui.Split(Ui.Text(text, 12, ink, bold), Ui.Text(right, 11, "Ink2")), new Thickness(0, 2, 0, 2));
            Flip(r, new GridLength(18));
            list.Children.Add(r);
        }

        bool isAll = t.Steps.Count <= most;
        int from = isAll ? 0 : Math.Clamp(t.Number - 2, 0, t.Steps.Count - around), to = isAll ? t.Steps.Count : from + around;
        if (from > 0) Row(Ui.Icon("\uE73E", 11), $"{from} earlier", "Ink2");
        for (int i = from; i < to; i++)
        {
            var s = t.Steps[i];
            if (s.State == StepState.Done) Row(Ui.Icon("\uE73E", 11), s.Text, "Ink2");
            else if (s.State == StepState.Current)
            {
                Row(Ui.Dot(t.Slot), s.Text, "Ink", true, took);
                var doing = Ui.Text(t.Activity, 11, "Ink2");
                doing.Margin = new Thickness(18, 0, 0, 3);
                list.Children.Add(doing);
            }
            else Row(Ui.Ring(), s.Text, "Ink2");
        }
        if (to < t.Steps.Count) Row(Ui.Ring(), $"{t.Steps.Count - to} more", "Ink2");
        return list;
    }

    private Grid Header(DateTimeOffset now)
    {
        var title = Ui.Text("AI usage", 15, bold: true);
        var when = Ui.Text(_hub.Ready ? "Updated " + Fmt.When(_hub.UpdatedAt, now) : "Reading your logs…", 11, "Ink2");
        when.Margin = new Thickness(8, 3, 0, 0);
        _sizeButton = Ui.IconButton("\uE70E", "Small size", ToggleSize);
        var buttons = Ui.Row(
            Ui.IconButton("\uE710", "Link a service", OpenLinks),
            Ui.IconButton("\uE72C", "Refresh now", () => _ = _hub.Refresh(true)),
            _sizeButton,
            Ui.IconButton("\uE712", "More options", () => _menu?.Invoke()));
        buttons.Margin = new Thickness(0, 0, -8, 0);
        return Ui.Split(Ui.Row(title, when), buttons);
    }

    private FrameworkElement Card(ProviderView v, DateTimeOffset now)
    {
        var name = Ui.Text(v.Name, 13, bold: true);
        var left = Ui.Row(Ui.Dot(v.Slot), name);
        if (v.Plan.Length > 0)
        {
            var plan = Ui.Text(v.Plan, 11, "Ink2");
            plan.Margin = new Thickness(7, 1, 0, 0);
            left.Children.Add(plan);
        }

        double worst = Worst(v);
        FrameworkElement right;
        if (v.Link is { Kind: LinkKind.Counter } counter)
            right = Ui.Row(Ui.IconButton("\uE738", "Take one message off", () => _ = _hub.Tap(counter, -1)), Ui.IconButton("\uE710", "Count one message", () => _ = _hub.Tap(counter, 1))) is var pair ? Shift(pair) : null!;
        else if (v.IsProblem) right = Ui.Icon("\uE7BA", 12, "Warn");
        else if (worst >= 80)
        {
            string label = worst >= 99.5 ? "Limit reached" : worst >= 95 ? "Almost out" : "Running low";
            var icon = Ui.Icon("\uE7BA", 12, worst >= 95 ? "Crit" : "Warn");
            icon.Margin = new Thickness(0, 0, 5, 0);
            right = Ui.Row(icon, Ui.Text(label, 12));
        }
        else right = new Grid();

        var card = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        card.Children.Add(Ui.Split(left, right));
        if (v.Big is not null)
        {
            var unit = Ui.Text(v.BigUnit ?? "", 12, "Ink2");
            unit.Margin = new Thickness(6, 6, 0, 0);
            var row = Ui.Row(Ui.Text(v.Big, 20, bold: true), unit);
            row.Margin = new Thickness(0, 2, 0, 0);
            card.Children.Add(row);
        }

        if (v.Limits.Count > 0)
        {
            var grid = new Grid { Margin = new Thickness(0, 7, 0, 0) };
            for (int i = 0; i < Math.Min(2, v.Limits.Count); i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < v.Limits.Count; i++)
            {
                if (i % 2 == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var m = Meter(v, v.Limits[i], now);
                m.Margin = new Thickness(i % 2 == 1 ? 9 : 0, i > 1 ? 9 : 0, i % 2 == 0 && v.Limits.Count > 1 ? 9 : 0, 0);
                Grid.SetColumn(m, i % 2);
                Grid.SetRow(m, i / 2);
                grid.Children.Add(m);
            }
            card.Children.Add(grid);
        }

        void Say(string? s, bool isProblem = false, int level = 0)
        {
            if (string.IsNullOrEmpty(s)) return;
            var t = Ui.Text(s, 12, isProblem ? "Ink" : "Ink2", wrap: true);
            t.Margin = new Thickness(0, 6, 0, 0);
            if (level > 0) _parts.Add((t, level));
            card.Children.Add(t);
        }
        Say(v.Headline);
        Say(Pace.Sentence(v, now), level: 1);
        Say(v.Note, v.IsProblem);
        if (v.Note == Hub.NeedsPlugin) card.Children.Add(PluginHelp());
        if (v.Uses.Count > 0) Uses(card, v, now);
        return card;
    }

    private static FrameworkElement PluginHelp()
    {
        var command = Ui.Text(Hub.PluginCommand, 12, wrap: true);
        command.FontFamily = new FontFamily("Consolas");
        var box = new Border { Child = command, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 6, 0, 8) };
        box.SetResourceReference(Border.BackgroundProperty, "Track");
        Button copy = null!;
        copy = Ui.Button("Copy", false, () =>
        {
            try { Clipboard.SetText(Hub.PluginCommand); copy.Content = "Copied"; }
            catch (System.Runtime.InteropServices.ExternalException) { copy.Content = "Try again"; } // another app holds the clipboard
        });
        var steps = Ui.Button("All steps", false, () => Ui.Open(Setup.Page + "#turn-on-claudes-limits"));
        steps.Margin = new Thickness(8, 0, 0, 0);
        return new StackPanel { Children = { box, Ui.Row(copy, steps) } };
    }

    /// <summary>Lines the last icon up with the right edge of the bars.</summary>
    private static FrameworkElement Shift(FrameworkElement e) { e.Margin = new Thickness(0, 0, -8, 0); return e; }

    private static FrameworkElement Meter(ProviderView v, LimitWindow l, DateTimeOffset now)
    {
        double pct = Math.Clamp(l.Percent, 0, 100);
        var track = new Grid { Height = 8, Margin = new Thickness(0, 4, 0, 4) };
        var back = new Border { CornerRadius = new CornerRadius(4) };
        back.SetResourceReference(Border.BackgroundProperty, "Track");
        track.Children.Add(back);

        var fillRow = new Grid();
        fillRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(pct, GridUnitType.Star) });
        fillRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - pct, GridUnitType.Star) });
        var fill = new Border { CornerRadius = new CornerRadius(4), MinWidth = pct > 0 ? 4 : 0 };
        fill.SetResourceReference(Border.BackgroundProperty, pct >= 95 ? "Crit" : pct >= 80 ? "Warn" : "S" + v.Slot);
        fillRow.Children.Add(fill);
        track.Children.Add(fillRow);

        // The notch marks how much of the time has passed: fill beyond it means using faster than the limit refills.
        if (l.Elapsed(now) is { } gone && gone is > 0.01 and < 0.99)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gone, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - gone, GridUnitType.Star) });
            var notch = new Border { Width = 2, Margin = new Thickness(0, -3, -1, -3), HorizontalAlignment = HorizontalAlignment.Right };
            notch.SetResourceReference(Border.BackgroundProperty, "Ink");
            row.Children.Add(notch);
            track.Children.Add(row);
        }

        string resets = l.ResetsAt is { } at ? (l.Detail is null ? "" : l.Detail + ". ") + $"Resets in {Fmt.Span(at - now)}" : l.Detail ?? "";
        var p = new StackPanel { Background = System.Windows.Media.Brushes.Transparent };
        p.Children.Add(Ui.Split(Ui.Text(l.Label, 12, "Ink2"), Ui.Text($"{l.Percent:0}%", 13, bold: true)));
        p.Children.Add(track);
        p.Children.Add(Ui.Text(resets, 11, "Ink2", wrap: l.ResetsAt is null));

        var tip = new List<string> { $"{l.Label}: {l.Percent:0.#}% used" + (l.ResetsAt is not null && l.Detail is not null ? $" ({l.Detail})" : "") };
        if (l.ResetsAt is { } r) tip.Add($"Resets {Fmt.When(r, now)}");
        if (l.Elapsed(now) is { } e) tip.Add($"The notch shows that {e:P0} of the time has passed.");
        if (v.ReadAt is { } read) tip.Add($"Reported {Fmt.When(read, now)}");
        p.ToolTip = new TextBlock { Text = string.Join("\n", tip) };
        AutomationProperties.SetName(p, $"{v.Name}, {string.Join(". ", tip)}");
        return p;
    }

    private FrameworkElement Tokens(DateTimeOffset now)
    {
        int days = _settings.Days is 1 or 7 or 30 ? _settings.Days : 1;
        var first = now.Date.AddDays(1 - days);
        var recs = _hub.Tokens(new DateTimeOffset(first));
        var shown = _hub.Views.Where(v => recs.Any(r => r.Provider == v.Id)).ToList();

        int count = days == 1 ? 24 : days;
        var sums = new double[count][];
        for (int i = 0; i < count; i++) sums[i] = new double[shown.Count];
        foreach (var r in recs)
        {
            var at = DateTimeOffset.FromUnixTimeSeconds(r.Unix).LocalDateTime;
            int i = days == 1 ? at.Hour : (at.Date - first).Days, s = shown.FindIndex(v => v.Id == r.Provider);
            if (i >= 0 && i < count && s >= 0) sums[i][s] += r.Fresh;
        }
        var c = CultureInfo.CurrentCulture;
        var buckets = sums.Select((v, i) =>
        {
            var at = days == 1 ? first.AddHours(i) : first.AddDays(i);
            return days == 1
                ? new Bucket(Fmt.Hour(at), $"{Fmt.Hour(at)} to {Fmt.Hour(at.AddHours(1))}", v)
                : new Bucket(at.ToString(days == 7 ? "ddd" : "d MMM", c), at.ToString("dddd d MMM", c), v);
        }).ToList();

        double fresh = recs.Sum(r => (double)r.Fresh), cached = recs.Sum(r => (double)r.CacheRead);
        var costs = recs.Select(r => Prices.Cost(r)).ToList();
        var sub = Ui.Text($"{Fmt.Tokens(cached)} more reused from cache. About {Fmt.Money(costs.Sum(x => x ?? 0))} at API prices.", 12, "Ink2", wrap: true);
        sub.ToolTip = new TextBlock
        {
            Text = "New tokens are what you sent plus what the AI wrote. Cached tokens are earlier parts of a chat being read again, which costs far less.\n"
                 + "The dollar figure is what this would cost at API list prices. It is not a bill: your plan covers it."
                 + (costs.Any(x => x is null) ? "\nSome models have no price on file and are left out." : ""),
        };
        var choice = Ui.Segments("days", new[] { ("Today", "1"), ("7 days", "7"), ("30 days", "30") }, days.ToString(CultureInfo.InvariantCulture),
            d => { _settings.Days = int.Parse(d, CultureInfo.InvariantCulture); if (_menu is not null) _settings.Save(); Render(); });
        return History(days == 1 ? "Today" : $"Last {days} days", choice, fresh, "new tokens", Fmt.Tokens, sub, buckets, shown, Models(recs));
    }

    /// <summary>A total, a chart of how it came about, and a table. Pointing at a column shows its figures instead.</summary>
    private FrameworkElement History(string name, UIElement choice, double total, string unitName, Func<double, string> format, FrameworkElement sub, List<Bucket> buckets, List<ProviderView> shown, FrameworkElement table)
    {
        var title = Ui.Text(name, 12, "Ink2");
        var big = Ui.Text(format(total), 26, bold: true);
        var unit = Ui.Text(unitName, 12, "Ink2");
        unit.Margin = new Thickness(7, 9, 0, 0);
        var panel = new StackPanel { Margin = new Thickness(0, 16, 0, 0), Children = { Line(0, 12), Ui.Split(title, choice), Ui.Row(big, unit), sub } };
        double Sum(int s) => buckets.Sum(b => b.Values[s]);
        if (buckets.Sum(b => b.Values.Sum()) <= 0) return panel;

        var chart = _chart = new ColumnChart { Margin = new Thickness(0, 10, 0, 0), Format = format };
        chart.Set(buckets, shown.Select(v => "S" + v.Slot).ToList());
        AutomationProperties.SetName(chart, $"{unitName}, {name}: " + string.Join(", ", shown.Select((v, s) => $"{v.Name} {format(Sum(s))}")));
        panel.Children.Add(chart);

        var values = new List<TextBlock>();
        var legend = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        for (int s = 0; s < shown.Count; s++)
        {
            var value = Ui.Text(format(Sum(s)), 12, bold: true);
            value.Margin = new Thickness(6, 0, 16, 0);
            values.Add(value);
            legend.Children.Add(Ui.Row(Ui.Dot(shown[s].Slot), Ui.Text(shown[s].Name, 12, "Ink2"), value));
        }
        panel.Children.Add(legend);
        chart.Hovered += i =>
        {
            title.Text = i < 0 ? name : buckets[i].Title;
            big.Text = format(i < 0 ? total : buckets[i].Values.Sum());
            for (int s = 0; s < values.Count; s++) values[s].Text = format(i < 0 ? Sum(s) : buckets[i].Values[s]);
        };

        _parts.Add((table, 3));
        panel.Children.Add(table);
        return panel;
    }

    private static Grid Models(List<UsageRec> recs)
    {
        var rows = recs.GroupBy(r => r.Model).Select(g => (Name: Fmt.Model(g.Key), Tokens: g.Sum(r => (double)r.Fresh), Usd: g.Select(r => Prices.Cost(r)).Aggregate((a, b) => a is null || b is null ? null : a + b)))
            .OrderByDescending(r => r.Tokens).ToList();
        if (rows.Count > 5)
        {
            var rest = rows.Skip(4).ToList();
            rows = rows.Take(4).Append(($"{rest.Count} other models", rest.Sum(r => r.Tokens), rest.Any(r => r.Usd is null) ? null : rest.Sum(r => r.Usd))).ToList();
        }

        return Table(new[] { "Model", "New tokens", "API price" }, rows.Select(r => new[] { r.Name, Fmt.Tokens(r.Tokens), r.Usd is { } usd ? Fmt.Money(usd) : "no price" }));
    }

    /// <summary>The first column takes the room that is left. The others line up on the right.</summary>
    private static Grid Table(string[] heads, IEnumerable<string[]> rows)
    {
        var g = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        for (int i = 0; i < heads.Length; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 0 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto, MinWidth = i == 0 ? 0 : 76 });
        int at = 0;
        foreach (var row in rows.Prepend(heads))
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int col = 0; col < heads.Length; col++)
            {
                var t = Ui.Text(row[col], 12, at == 0 || row[col] == "no price" ? "Ink2" : "Ink");
                t.HorizontalAlignment = col == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                t.Margin = new Thickness(col == 0 ? 0 : 12, 2, 0, 2);
                if (col == 0) t.ToolTip = row[0];
                Grid.SetRow(t, at);
                Grid.SetColumn(t, col);
                g.Children.Add(t);
            }
            at++;
        }
        return g;
    }
}
