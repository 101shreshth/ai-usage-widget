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
    private FrameworkElement? _rest;
    private bool _isCut;
    private int _chartFrom;
    private ColumnChart? _chart;
    private Button? _sizeButton;
    private DesktopPin? _pin;
    private LinkWindow? _links;
    private SettingsWindow? _options;
    private TextBlock? _when;
    private int _columns = 2;
    private bool _isHandling, _wasMoved;
    private string? _notice;

    /// <summary>The user put the widget down where another window then covered it.</summary>
    public event Action? Covered;

    /// <summary>The user is dragging the widget or filling in a link, so this is no time to restart it.</summary>
    public bool IsInUse => _isHandling || _links is { IsLoaded: true } || _options is { IsLoaded: true };

    public MainWindow(Hub hub, Settings settings, Action? menu, string? notice = null)
    {
        (_hub, _settings, _menu, _notice) = (hub, settings, menu, notice);
        Ui.Frame(this, "AI Usage", Math.Clamp(settings.Width, Narrowest, Widest), false);
        ShowInTaskbar = false;
        ShowActivated = false;
        Ui.Zoomed(_body);
        _scroll = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var shell = Ui.Shell(_scroll, false);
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
        _hub.Added += OnAdded;
        SystemEvents.DisplaySettingsChanged += screens;
        Closed += (_, _) =>
        {
            _hub.Changed -= OnHubChanged;
            _hub.TasksChanged -= tasks;
            _hub.Added -= OnAdded;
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

    /// <summary>Shows a service that was just added, or people would have to look for it.</summary>
    private void OnAdded(ProviderView v) => Dispatcher.BeginInvoke(() => Go(v.Tab));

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
                if (Columns != _columns) Render();
                else Fit();
            };
            t.DragCompleted += (_, _) =>
            {
                Handle(false);
                var now = _pin!.Place;
                (_settings.X, _settings.Y) = (now.Left, now.Top);
                // Pulled as far as there is anything to show: from now on it grows with what there is.
                if (!isSide && !_isCut && _chart is null) _settings.Height = null;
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
    /// Shows as much as the chosen height holds. 0: the answer, the limits and the current step, or the main figures of a tab.
    /// 1: a line for everything on the other tabs, or the token chart. 2: every step. 3: other tasks, the pace, the other charts. 4: lists.
    /// What is left out is never left out silently: a line at the end says so and brings it back.
    /// </summary>
    private void Fit()
    {
        double screen = _pin is null ? double.PositiveInfinity : Area().Height / Scale - Chrome;
        double room = _settings.Compact ? 0 : Math.Min(screen, _settings.Height - Chrome ?? double.PositiveInfinity);
        var size = new Size(Width - Chrome, double.PositiveInfinity);
        if (_chart is not null) { _chart.Height = LowChart; Remeasure(_chart); }
        if (_rest is not null) _rest.Margin = default;
        for (_level = 4; ; _level--)
        {
            foreach (var (part, level) in _parts.Concat(_taskParts))
            {
                part.Visibility = (level < 0 ? _level < -level : _level >= level) ? Visibility.Visible : Visibility.Collapsed;
                Remeasure(part);
            }
            if (_rest is not null)
            {
                _isCut = !_settings.Compact && _settings.Height is not null && _parts.Concat(_taskParts).Any(p => p.Item2 > _level);
                _rest.Visibility = _isCut ? Visibility.Visible : Visibility.Collapsed;
                Remeasure(_rest);
            }
            _body.Measure(size);
            if (_level == 0 || _body.DesiredSize.Height <= room + 0.5) break;
        }
        // The chart takes the room that is left over.
        double spare = room - _body.DesiredSize.Height;
        if (_chart is not null && _level >= _chartFrom)
        {
            _chart.Height = Math.Clamp(LowChart + spare / Ui.Zoom - 4, LowChart, _settings.Height is null ? UsualChart : TallChart);
            spare -= (_chart.Height - LowChart) * Ui.Zoom;
        }
        if (_chart is not null) Remeasure(_chart);
        // With parts left out, the widget still is exactly as tall as it was made, so the edge follows the hand that pulls it.
        if (_rest is not null && _isCut && spare > 1) { _rest.Margin = new Thickness(0, Math.Floor(spare - 1), 0, 0); Remeasure(_rest); }
        _scroll.MaxHeight = _settings.Compact ? screen : Math.Max(Shortest - Chrome, room);
        if (_when is not null) _when.Visibility = Width / Ui.Zoom < 385 ? Visibility.Collapsed : Visibility.Visible;
        if (_sizeButton is null) return;
        _sizeButton.Content = IsSmall ? "\uE70D" : "\uE70E";
        _sizeButton.ToolTip = IsSmall ? "Show more" : "Show less";
        AutomationProperties.SetName(_sizeButton, IsSmall ? "Show more" : "Show less");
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

    /// <summary>Said at the end when the chosen height has no room for everything.</summary>
    private FrameworkElement Rest()
    {
        var all = Ui.Button("Show all", false, () => { _settings.Height = null; _settings.Save(); Fit(); });
        (all.FontSize, all.Padding, all.Margin) = (12, new Thickness(10, 3, 10, 3), new Thickness(10, 0, 0, 0));
        return new StackPanel { Children = { Line(14, 8), Ui.Split(Ui.Text("Some parts don\u2019t fit at this size", 12, "Ink2", wrap: true), all) } };
    }

    private void ResetSize()
    {
        (_settings.Width, _settings.Height, _settings.Compact) = (Math.Min(Widest, Math.Round(Settings.FirstWidth * Ui.Zoom)), null, false);
        Width = _settings.Width;
        _settings.Save();
        Render();
    }

    /// <summary>Back to the first size, in the corner where it first appeared.</summary>
    public void ResetPlace()
    {
        ResetSize();
        var area = Forms.Screen.PrimaryScreen!.WorkingArea;
        (_settings.X, _settings.Y) = (area.Right - (int)(Width * Scale), area.Top);
        _pin!.MoveTo(_settings.X.Value, _settings.Y.Value);
        _settings.Save();
        Fit();
        Stay();
        Present();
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

    /// <summary>The window for adding services, or for changing one that is there.</summary>
    public void OpenLinks(LinkConfig? change = null)
    {
        if (_links is { IsLoaded: true })
        {
            if (change is not null) _links.Change(change);
            _links.Activate();
            return;
        }
        _links = new LinkWindow(_hub, null, change) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
        Ui.Present(_links);
    }

    public void OpenSettings(string page = "")
    {
        if (_options is { IsLoaded: true }) { _options.Show(page); _options.Activate(); return; }
        _options = new SettingsWindow(_settings, page) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
        Ui.Present(_options);
    }

    /// <summary>Draws everything again at another text size.</summary>
    public void Zoom(double was)
    {
        Ui.Zoomed(_body);
        _settings.Width = Width = Math.Clamp(Math.Round(Width * Ui.Zoom / was), Narrowest, Widest);
        if (_settings.Height is { } high) _settings.Height = Math.Round(high * Ui.Zoom / was);
        _settings.Save();
        Render();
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
            if (_settings.Tab == Tab.Tokens) _body.Children.Add(Tokens(now));
            else if (mine.Count == 0) _body.Children.Add(Empty(_settings.Tab));
            if (_settings.Tab == Tab.Api && Spending(mine) is { } spending) { _parts.Add((spending, 3)); _body.Children.Add(spending); }
        }
        _body.Children.Add(_rest = Rest());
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
        var answer = Answer(now, out var about);
        if (answer is not null) _body.Children.Add(answer);
        foreach (var v in _hub.Views.Where(v => v.IsRefused && v.Link is not null && v.Tab != Tab.Overview).Take(2)) _body.Children.Add(Broken(v));
        foreach (var v in mine) _body.Children.Add(Card(v, now, v == about));
        if (_menu is not null && !_settings.KnowsBars && mine.Any(v => v.Limits.Any(l => l.Elapsed(now) is not null))) AddPart(BarTip(), 3);
        if (mine.Count == 0)
        {
            var empty = new StackPanel { Margin = new Thickness(0, 14, 0, 4) };
            empty.Children.Add(Ui.Text(_hub.Ready ? "Nothing to show yet" : "Reading your usage\u2026", 14, bold: true));
            if (_hub.Ready)
            {
                empty.Children.Add(Ui.Spaced(Ui.Text("Claude Code and Codex appear here on their own once you have used them on this PC. Other services you add yourself.", 13, "Ink2", wrap: true), 4));
                var add = Ui.Spaced(Ui.Button("Add a service", true, () => OpenLinks()), 12);
                add.HorizontalAlignment = HorizontalAlignment.Left;
                empty.Children.Add(add);
            }
            _body.Children.Add(empty);
        }
        _body.Children.Add(_tasks);
        var others = _hub.Views.Where(v => v.Tab != Tab.Overview && (v.Big is not null || v.IsProblem)).ToList();
        if (others.Count > 0 || _hub.Tokens(now.AddDays(-30)).Count > 0) AddPart(Others(others, now), 1);
        if (_menu is not null && _hub.Ready && mine.Count > 0 && _hub.LinkList.Count == 0 && !_settings.HideMore) AddPart(More(), 2);
        else if (_menu is not null && _hub.Ready && mine.Count > 0 && _settings.PhoneKey is null && !_settings.HidePhone) AddPart(OnPhone(), 2);
    }

    /// <summary>A part that is left out when the widget is too small for it.</summary>
    private void AddPart(FrameworkElement part, int level) { _parts.Add((part, level)); _body.Children.Add(part); }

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
            if (_hub.Views.Count == 0) return;
            var none = new StackPanel { Children = { Line(14, 10), Ui.Text("Claude and Codex aren\u2019t working on anything right now", 12, "Ink2") } };
            _taskParts.Add((none, 3));
            _tasks.Children.Add(none);
            return;
        }
        var head = new StackPanel { Children = { Line(14, 10), Ui.Text("Working on", 12, "Ink2") } };
        if (!list.Any(t => t.IsWorking)) { ((TextBlock)head.Children[1]).Text = "Last worked on"; _taskParts.Add((head, 3)); }
        _tasks.Children.Add(head);
        for (int i = 0; i < Math.Min(3, list.Count); i++)
        {
            var card = TaskCard(list[i], now, i == 0);
            if (i > 0 || !list[i].IsWorking) _taskParts.Add((card, 3)); // the smallest size has room for one
            _tasks.Children.Add(card);
        }
        if (list.Count > 3)
        {
            var more = Ui.Text($"{list.Count - 3} more", 11, "Ink2");
            more.Margin = new Thickness(16, 6, 0, 0);
            _taskParts.Add((more, 3));
            _tasks.Children.Add(more);
        }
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
        card.Children.Add(Ui.Split(name, Ui.Row(state))); // in a row, or the last letter can be cut off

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
                _taskParts.Add((current, -2));
                var steps = Steps(t, took);
                _taskParts.Add((steps, 2));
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
        _when = Ui.Text(_hub.Ready ? "Updated " + Fmt.When(_hub.UpdatedAt, now) : "Reading your logs\u2026", 11, "Ink2");
        _when.Margin = new Thickness(8, 3, 0, 0);
        _sizeButton = Ui.IconButton("\uE70E", "Show less", ToggleSize);
        var plus = Ui.Icon("\uE710", 11, "Ink");
        plus.Margin = new Thickness(0, 1, 6, 0);
        var add = Ui.Button("Add", false, () => OpenLinks());
        (add.Content, add.Padding, add.Margin, add.Tag) = (Ui.Row(plus, Ui.Text("Add", 12)), new Thickness(9, 4, 10, 4), new Thickness(0, 0, 4, 0), "Add a service");
        add.ToolTip = "Add a service";
        AutomationProperties.SetName(add, "Add a service");
        var buttons = Ui.Row(add, Ui.IconButton("\uE72C", "Refresh now", () => _ = _hub.Refresh(true)), _sizeButton, Ui.IconButton("\uE713", "Settings and help", () => OpenSettings()));
        buttons.Margin = new Thickness(0, 0, -8, 0);
        return Ui.Split(Ui.Row(Ui.Text("AI usage", 15, bold: true), _when), buttons);
    }

    /// <param name="isTold">The answer at the top already says how this one stands.</param>
    private FrameworkElement Card(ProviderView v, DateTimeOffset now, bool isTold = false)
    {
        var left = new DockPanel { Children = { Ui.Dot(v.Slot), Ui.Text(v.Name, 13, bold: true) } }; // shortens the words when there is no room
        if (v.Plan.Length > 0)
        {
            var plan = Ui.Text(v.Plan, 11, "Ink2");
            plan.Margin = new Thickness(7, 1, 0, 0);
            left.Children.Add(plan);
        }

        var right = Ui.Row();
        if (v.IsProblem) right.Children.Add(Ui.Icon("\uE7BA", 12, "Warn"));
        else if (Mark(Pace.Of(v, now)) is { } mark) right.Children.Add(mark);
        if (v.Link is { } link)
        {
            if (link.Kind == LinkKind.Counter)
            {
                right.Children.Add(Ui.IconButton("\uE738", "Take one message off", () => _ = _hub.Tap(link, -1)));
                right.Children.Add(Ui.IconButton("\uE710", "Count one message", () => _ = _hub.Tap(link, 1)));
            }
            var change = Ui.IconButton("\uE70F", "Change or remove " + v.Name, () => OpenLinks(link));
            change.FontSize = 12;
            right.Children.Add(change);
            right.Margin = new Thickness(0, 0, -8, 0); // lines the last icon up with the right edge of the bars
        }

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
            int wide = _columns = Columns;
            var grid = new Grid { Margin = new Thickness(0, 7, 0, 0) };
            for (int i = 0; i < Math.Min(wide, v.Limits.Count); i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < v.Limits.Count; i++)
            {
                int column = i % wide;
                if (column == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var m = Meter(v, v.Limits[i], now);
                m.Margin = new Thickness(column > 0 ? 9 : 0, i >= wide ? 9 : 0, wide > 1 && column == 0 && v.Limits.Count > 1 ? 9 : 0, 0);
                Grid.SetColumn(m, column);
                Grid.SetRow(m, i / wide);
                grid.Children.Add(m);
            }
            card.Children.Add(grid);
        }

        void Say(string? s, bool isProblem = false, int level = 0)
        {
            if (string.IsNullOrEmpty(s)) return;
            var t = Ui.Spaced(Ui.Text(s, 12, isProblem ? "Ink" : "Ink2", wrap: true), 6);
            if (level > 0) _parts.Add((t, level));
            card.Children.Add(t);
        }
        Say(v.Headline);
        if (!v.IsProblem && !isTold) Say(Pace.Sentence(v, now), level: 3);
        if (v.Note == Hub.NeedsPlugin) card.Children.Add(PluginHelp());
        else Say(v.Note, v.IsProblem);
        if (v.IsProblem && v.Link is not null) card.Children.Add(Fix(v));
        if (v.Uses.Count > 0) Uses(card, v, now);
        return card;
    }

    /// <summary>Two limits stand side by side when there is room for their words.</summary>
    private int Columns => (Width - Chrome - 32 * Ui.Zoom) / Ui.Zoom < 262 ? 1 : 2;

    internal static FrameworkElement Meter(ProviderView v, LimitWindow l, DateTimeOffset now)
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
        fill.SetResourceReference(Border.BackgroundProperty, Pace.Of(l, now) switch { >= Standing.Almost => "Crit", Standing.Fine => "S" + v.Slot, _ => "Warn" });
        fillRow.Children.Add(fill);
        track.Children.Add(fillRow);

        // The line marks how much of the time has passed: fill beyond it means using faster than the limit refills.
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

        string resets = l.ResetsAt is { } at ? (l.Detail is null ? "" : l.Detail + ". ") + (at - now < TimeSpan.FromDays(1) ? $"Resets in {Fmt.Span(at - now)}" : $"Resets {Fmt.When(at, now)}") : l.Detail ?? "";
        var p = new StackPanel { Background = System.Windows.Media.Brushes.Transparent };
        var used = Ui.Text("used", 12, "Ink2");
        used.Margin = new Thickness(4, 0, 0, 0);
        p.Children.Add(Ui.Split(Ui.Text(Pace.Title(l), 12, "Ink2"), Ui.Row(Ui.Text($"{l.Percent:0}%", 13, bold: true), used)));
        p.Children.Add(track);
        p.Children.Add(Ui.Text(resets, 11, "Ink2", wrap: l.ResetsAt is null));

        var tip = new List<string> { $"{Pace.Title(l)}: {l.Percent:0.#}% used, {Math.Max(0, 100 - l.Percent):0.#}% left" + (l.ResetsAt is not null && l.Detail is not null ? $" ({l.Detail})" : "") };
        if (l.ResetsAt is { } r) tip.Add($"Resets {Fmt.At(r, now)}, in {Fmt.Span(r - now)}");
        if (l.Elapsed(now) is { } e) tip.Add($"The line shows that {100 * e:0}% of the time has passed");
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

        double fresh = recs.Sum(r => (double)r.Fresh);
        var costs = recs.Select(r => Prices.Cost(r)).ToList();
        var usd = new double[count];
        foreach (var (r, cost) in recs.Zip(costs))
        {
            var at = DateTimeOffset.FromUnixTimeSeconds(r.Unix).LocalDateTime;
            int i = days == 1 ? at.Hour : (at.Date - first).Days;
            if (i >= 0 && i < count) usd[i] += cost ?? 0;
        }
        var money = Ui.Text(Fmt.Money(costs.Sum(x => x ?? 0)), 20, bold: true);
        var at2 = Ui.Text("at API prices", 12, "Ink2");
        at2.Margin = new Thickness(7, 5, 0, 0);
        var sub = new StackPanel { Children = { Ui.Spaced(Ui.Row(money, at2), 2), Ui.Text("What the same use would cost if you paid for each token. This is not a bill.", 12, "Ink2", wrap: true) } };
        string about = "Tokens are the pieces of text an AI reads and writes. 1,000 tokens are about 750 words.\n"
            + "Earlier parts of a chat that were read again are not in this total. They cost far less and have their own line below.\n"
            + "The dollar figure uses the list prices for paying per use (the API), including what was read again. A plan like Claude Max or ChatGPT Plus already covers it."
            + (costs.Any(x => x is null) ? "\nSome models have no price on file and are left out." : "");
        var choice = Ui.Segments("days", new[] { ("Today", "1"), ("7 days", "7"), ("30 days", "30") }, days.ToString(CultureInfo.InvariantCulture),
            d => { _settings.Days = int.Parse(d, CultureInfo.InvariantCulture); if (_menu is not null) _settings.Save(); Render(); });
        return History(days == 1 ? "Today" : $"Last {days} days", choice, fresh, "tokens", about, Fmt.Tokens, sub, buckets, shown, 1,
            i => money.Text = Fmt.Money(i < 0 ? usd.Sum() : usd[i]), (Models(recs), 3), (Kinds(recs), 4));
    }

    /// <summary>A total, a chart of how it came about, and a table. Pointing at a column shows its figures instead.</summary>
    private FrameworkElement History(string name, UIElement choice, double total, string unitName, string about, Func<double, string> format, FrameworkElement sub, List<Bucket> buckets, List<ProviderView> shown, int from, Action<int>? hovered, params (FrameworkElement Table, int Level)[] tables)
    {
        var title = Ui.Text(name, 12, "Ink2");
        var big = Ui.Text(format(total), 26, bold: true);
        var unit = Ui.Text(unitName, 12, "Ink2");
        unit.Margin = new Thickness(7, 9, 2, 0);
        var info = Ui.Info(about);
        info.Margin = new Thickness(0, 9, 0, 0);
        var panel = new StackPanel { Margin = new Thickness(0, 16, 0, 0), Children = { Ui.Split(title, choice), Ui.Row(big, unit, info), sub } };
        if (_settings.Tab != Tab.Tokens) panel.Children.Insert(0, Line(0, 12));
        double Sum(int s) => buckets.Sum(b => b.Values[s]);
        if (buckets.Sum(b => b.Values.Sum()) <= 0) return panel;

        var chart = _chart = new ColumnChart { Margin = new Thickness(0, 10, 0, 0), Format = format };
        chart.Set(buckets, shown.Select(v => "S" + v.Slot).ToList());
        AutomationProperties.SetName(chart, $"{unitName}, {name}: " + string.Join(", ", shown.Select((v, s) => $"{v.Name} {format(Sum(s))}")));
        var graph = new StackPanel { Children = { chart } };
        _chartFrom = from;
        _parts.Add((graph, from));
        panel.Children.Add(graph);

        var values = new List<TextBlock>();
        var legend = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        for (int s = 0; s < shown.Count; s++)
        {
            var value = Ui.Text(format(Sum(s)), 12, bold: true);
            value.Margin = new Thickness(6, 0, 16, 0);
            values.Add(value);
            legend.Children.Add(Ui.Row(Ui.Dot(shown[s].Slot), Ui.Text(shown[s].Name, 12, "Ink2"), value));
        }
        graph.Children.Add(legend);
        chart.Hovered += i =>
        {
            title.Text = i < 0 ? name : buckets[i].Title;
            big.Text = format(i < 0 ? total : buckets[i].Values.Sum());
            for (int s = 0; s < values.Count; s++) values[s].Text = format(i < 0 ? Sum(s) : buckets[i].Values[s]);
            hovered?.Invoke(i);
        };

        foreach (var (table, level) in tables)
        {
            _parts.Add((table, level));
            panel.Children.Add(table);
        }
        return panel;
    }

    /// <summary>What the tokens were, and where the money would go.</summary>
    private static Grid Kinds(List<UsageRec> recs)
    {
        var usd = recs.Select(r => Prices.Parts(r)).Where(p => p is not null).Select(p => p!.Value).ToList();
        string[] Row(string name, double tokens, double cost) => new[] { name, Fmt.Tokens(tokens), Fmt.Money(cost) };
        return Table(new[] { "What they were", "Tokens", "At API prices" }, new[]
        {
            Row("New text it read", recs.Sum(r => (double)r.Input), usd.Sum(p => p.Read)),
            Row("Text it wrote", recs.Sum(r => (double)r.Output), usd.Sum(p => p.Wrote)),
            Row("Saved to read again", recs.Sum(r => (double)(r.Write5m + r.Write1h)), usd.Sum(p => p.Saved)),
            Row("Read again", recs.Sum(r => (double)r.CacheRead), usd.Sum(p => p.Again)),
        });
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

        return Table(new[] { "Model", "Tokens", "At API prices" }, rows.Select(r => new[] { r.Name, Fmt.Tokens(r.Tokens), r.Usd is { } usd ? Fmt.Money(usd) : "no price" }));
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
