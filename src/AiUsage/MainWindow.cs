using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace AiUsage;

public sealed class MainWindow : Window
{
    private readonly Hub _hub;
    private readonly Settings _settings;
    private readonly Action? _menu;
    private readonly StackPanel _body = new() { Margin = new Thickness(16, 10, 16, 16) };
    private DesktopPin? _pin;
    private LinkWindow? _links;

    public MainWindow(Hub hub, Settings settings, Action? menu)
    {
        (_hub, _settings, _menu) = (hub, settings, menu);
        Ui.Frame(this, "AI Usage", 404);
        ShowInTaskbar = false;
        ShowActivated = false;
        Content = Ui.Shell(new ScrollViewer
        {
            Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
            MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 60),
        });
        Render();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (_menu is null) return;
        Place();
        _pin = new DesktopPin(this);
        _pin.Set(_settings.OnTop);
        _hub.Changed += OnHubChanged;
        Closed += (_, _) => _hub.Changed -= OnHubChanged;
        MouseLeftButtonDown += (_, a) =>
        {
            if (a.ButtonState != MouseButtonState.Pressed) return;
            DragMove();
            (_settings.Left, _settings.Top) = (Left, Top);
            _settings.Save();
        };
        MouseRightButtonUp += (_, _) => _menu();
    }

    private void OnHubChanged() => Dispatcher.BeginInvoke(Render);

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        var all = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        bool isOnScreen = _settings.Left is { } l && _settings.Top is { } t && all.Contains(new Point(l + Width / 2, t + 30));
        Left = isOnScreen ? _settings.Left!.Value : area.Right - Width - 8;
        Top = isOnScreen ? _settings.Top!.Value : area.Top + 8;
    }

    public void SetCompact(bool on) { _settings.Compact = on; _settings.Save(); Render(); }

    public void SetOnTop(bool on) { _settings.OnTop = on; _settings.Save(); _pin?.Set(on); }

    /// <summary>A short blink, so the user can spot the widget when they open it again.</summary>
    public void Flash() => BeginAnimation(OpacityProperty,
        new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(450)) { FillBehavior = FillBehavior.Stop });

    public void OpenLinks()
    {
        if (_links is { IsLoaded: true }) { _links.Activate(); return; }
        _links = new LinkWindow(_hub) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
        _links.Show();
        _links.Activate();
    }

    public void Snapshot(string path) => Ui.SavePicture(this, path);

    // ---- drawing ----

    public void Render()
    {
        var now = DateTimeOffset.Now;
        _body.Children.Clear();
        _body.Children.Add(Header(now));
        foreach (var v in _hub.Views) _body.Children.Add(Card(v, now));
        if (_hub.Views.Count == 0)
        {
            var empty = Ui.Text(_hub.Ready ? "No LLMs found on this PC yet. Link one with the + button." : "Reading your usage…", 13, "Ink2", wrap: true);
            empty.Margin = new Thickness(0, 14, 0, 4);
            _body.Children.Add(empty);
        }
        if (!_settings.Compact) _body.Children.Add(Tokens(now));
    }

    private Grid Header(DateTimeOffset now)
    {
        var title = Ui.Text("AI usage", 15, bold: true);
        var when = Ui.Text(_hub.Ready ? "Updated " + Fmt.When(_hub.UpdatedAt, now) : "Reading your logs…", 11, "Ink2");
        when.Margin = new Thickness(8, 3, 0, 0);
        var buttons = Ui.Row(
            Ui.IconButton("\uE710", "Link an LLM", OpenLinks),
            Ui.IconButton("\uE72C", "Refresh now", () => _ = _hub.Refresh(true)),
            Ui.IconButton(_settings.Compact ? "\uE70D" : "\uE70E", _settings.Compact ? "Show details" : "Small size", () => SetCompact(!_settings.Compact)),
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

        double worst = v.Limits.Count > 0 ? v.Limits.Max(l => l.Percent) : 0;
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

        void Line(string? s, bool isProblem = false)
        {
            if (string.IsNullOrEmpty(s)) return;
            var t = Ui.Text(s, 12, isProblem ? "Ink" : "Ink2", wrap: true);
            t.Margin = new Thickness(0, 6, 0, 0);
            card.Children.Add(t);
        }
        Line(v.Headline);
        if (!_settings.Compact) Line(Pace.Sentence(v, now));
        Line(v.Note, v.IsProblem);
        return card;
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

        var panel = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        var line = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 12) };
        line.SetResourceReference(Border.BackgroundProperty, "Line");
        panel.Children.Add(line);

        string name = days == 1 ? "Today" : $"Last {days} days";
        var title = Ui.Text(name, 12, "Ink2");
        panel.Children.Add(Ui.Split(title, Ui.Segments("days", new[] { ("Today", "1"), ("7 days", "7"), ("30 days", "30") }, days.ToString(CultureInfo.InvariantCulture),
            d => { _settings.Days = int.Parse(d, CultureInfo.InvariantCulture); if (_menu is not null) _settings.Save(); Render(); })));

        double fresh = recs.Sum(r => (double)r.Fresh), cached = recs.Sum(r => (double)r.CacheRead);
        var big = Ui.Text(Fmt.Tokens(fresh), 26, bold: true);
        var unit = Ui.Text("new tokens", 12, "Ink2");
        unit.Margin = new Thickness(7, 9, 0, 0);
        panel.Children.Add(Ui.Row(big, unit));

        var costs = recs.Select(r => Prices.Cost(r)).ToList();
        double usd = costs.Sum(x => x ?? 0);
        var sub = Ui.Text($"{Fmt.Tokens(cached)} more reused from cache. About {Fmt.Money(usd)} at API prices.", 12, "Ink2", wrap: true);
        sub.ToolTip = new TextBlock
        {
            Text = "New tokens are what you sent plus what the AI wrote. Cached tokens are earlier parts of a chat being read again, which costs far less.\n"
                 + "The dollar figure is what this would cost at API list prices. It is not a bill: your plan covers it."
                 + (costs.Any(x => x is null) ? "\nSome models have no price on file and are left out." : ""),
        };
        panel.Children.Add(sub);
        if (recs.Count == 0) return panel;

        var chart = new ColumnChart { Margin = new Thickness(0, 10, 0, 0) };
        chart.Set(buckets, shown.Select(v => "S" + v.Slot).ToList());
        AutomationProperties.SetName(chart, $"New tokens, {name}: " + string.Join(", ", shown.Select((v, s) => $"{v.Name} {Fmt.Tokens(sums.Sum(b => b[s]))}")));
        panel.Children.Add(chart);

        var values = new List<TextBlock>();
        var legend = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        for (int s = 0; s < shown.Count; s++)
        {
            var value = Ui.Text(Fmt.Tokens(sums.Sum(b => b[s])), 12, bold: true);
            value.Margin = new Thickness(6, 0, 16, 0);
            values.Add(value);
            legend.Children.Add(Ui.Row(Ui.Dot(shown[s].Slot), Ui.Text(shown[s].Name, 12, "Ink2"), value));
        }
        panel.Children.Add(legend);
        chart.Hovered += i =>
        {
            title.Text = i < 0 ? name : buckets[i].Title;
            big.Text = Fmt.Tokens(i < 0 ? fresh : buckets[i].Values.Sum());
            for (int s = 0; s < values.Count; s++) values[s].Text = Fmt.Tokens(i < 0 ? sums.Sum(b => b[s]) : buckets[i].Values[s]);
        };

        panel.Children.Add(Models(recs));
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

        var g = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
        void Cell(string s, int row, int col, string ink)
        {
            var t = Ui.Text(s, 12, ink);
            t.HorizontalAlignment = col == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            t.Margin = new Thickness(0, 2, 0, 2);
            Grid.SetRow(t, row);
            Grid.SetColumn(t, col);
            g.Children.Add(t);
        }
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Cell("Model", 0, 0, "Ink2");
        Cell("New tokens", 0, 1, "Ink2");
        Cell("API price", 0, 2, "Ink2");
        for (int i = 0; i < rows.Count; i++)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Cell(rows[i].Name, i + 1, 0, "Ink");
            Cell(Fmt.Tokens(rows[i].Tokens), i + 1, 1, "Ink");
            Cell(rows[i].Usd is { } usd ? Fmt.Money(usd) : "no price", i + 1, 2, rows[i].Usd is null ? "Ink2" : "Ink");
        }
        return g;
    }
}
