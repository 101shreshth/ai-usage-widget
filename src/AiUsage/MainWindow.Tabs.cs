using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace AiUsage;

/// <summary>The Credits and API costs tabs, and the short list of what is on the other tabs for the Overview.</summary>
public sealed partial class MainWindow
{
    private FrameworkElement Tabs()
    {
        var tabs = Ui.Segments("tab", new[] { ("Overview", "Overview"), ("Tokens", "Tokens"), ("Credits", "Credits"), ("API costs", "Api") }, _settings.Tab.ToString(), t => Go(Enum.Parse<Tab>(t)));
        tabs.Margin = new Thickness(0, 8, 0, 2);
        return tabs;
    }

    private void Go(Tab tab)
    {
        _settings.Tab = tab;
        if (_menu is not null) _settings.Save();
        _scroll.ScrollToTop();
        Render();
    }

    private static FrameworkElement Line(double top, double bottom)
    {
        var line = new Border { Height = 1, Margin = new Thickness(0, top, 0, bottom) };
        line.SetResourceReference(Border.BackgroundProperty, "Line");
        return line;
    }

    /// <summary>One line for each service on the other tabs. A click opens its tab.</summary>
    private FrameworkElement Others(List<ProviderView> list, DateTimeOffset now)
    {
        var panel = new StackPanel { Children = { Line(14, 10), Ui.Text(list.Count > 0 ? "Tokens, credits and costs" : "Tokens", 12, "Ink2") } };
        ((FrameworkElement)panel.Children[1]).Margin = new Thickness(0, 0, 0, 4);
        FrameworkElement Open()
        {
            var open = Ui.Icon("\uE76C", 9);
            open.Margin = new Thickness(8, 1, 0, 0);
            return open;
        }
        var today = _hub.Tokens(new DateTimeOffset(now.Date));
        if (today.Count > 0 || _hub.Tokens(now.AddDays(-30)).Count > 0)
        {
            string tokens = Fmt.Tokens(today.Sum(r => (double)r.Fresh)), usd = $"{Fmt.Money(today.Sum(r => Prices.Cost(r) ?? 0))} at API prices";
            var worth = Ui.Text(usd, 12, "Ink2");
            worth.Margin = new Thickness(8, 0, 0, 0);
            var line = Ui.Row(Ui.Text(tokens, 12, bold: true), worth, Open());
            line.Margin = new Thickness(10, 0, 0, 0);
            var row = Ui.ListRow(Ui.Split(Ui.Text("Tokens today", 12), line), $"Tokens today: {tokens}, {usd}. Open Tokens", () => Go(Tab.Tokens));
            (row.Padding, row.Margin, row.Tag) = (new Thickness(8, 4, 8, 4), new Thickness(-8, 0, -8, 0), "row tokens");
            panel.Children.Add(row);
        }
        foreach (var v in list)
        {
            var standing = Pace.Of(v, now);
            var value = Ui.Row();
            if (v.IsProblem || standing > Standing.Fine)
            {
                var icon = Ui.Icon("\uE7BA", 12, !v.IsProblem && standing >= Standing.Almost ? "Crit" : "Warn");
                icon.Margin = new Thickness(0, 0, 6, 0);
                value.Children.Add(icon);
            }
            value.Children.Add(Ui.Text(v.Big ?? "Needs a look", 12, bold: v.Big is not null));
            var unit = Ui.Text(v.Big is null ? "" : v.BigUnit ?? "", 12, "Ink2");
            unit.Margin = new Thickness(5, 0, 0, 0);
            value.Children.Add(unit);

            var name = Ui.Split(Ui.Dot(v.Slot), Ui.Text(v.Name, 12));
            Flip(name, GridLength.Auto);
            value.Children.Add(Open());
            value.Margin = new Thickness(10, 0, 0, 0);
            var row = Ui.ListRow(Ui.Split(name, value), $"{v.Name}: {v.Big ?? "needs a look"} {v.BigUnit}".TrimEnd() + $". Open {(v.Tab == Tab.Api ? "API costs" : "Credits")}", () => Go(v.Tab));
            (row.Padding, row.Margin, row.Tag) = (new Thickness(8, 4, 8, 4), new Thickness(-8, 0, -8, 0), "row " + v.Id);
            panel.Children.Add(row);
        }
        return panel;
    }

    private FrameworkElement Empty(Tab tab)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 14, 0, 4) };
        panel.Children.Add(Ui.Text(tab == Tab.Credits ? "See what you have left" : "See what your API keys cost", 14, bold: true));
        var text = Ui.Text(tab == Tab.Credits
            ? "Credits on Higgsfield, ElevenLabs, HeyGen and Runway, and words dictated with Wispr Flow."
            : "Money spent each day with the Higgsfield, OpenAI, Claude and fal APIs, and what is left on OpenRouter, DeepSeek and Deepgram.", 13, "Ink2", wrap: true);
        text.Margin = new Thickness(0, 4, 0, 12);
        panel.Children.Add(text);
        var link = Ui.Button("Add a service", true, () => OpenLinks());
        var row = Ui.Row(link);
        if (tab == Tab.Credits && File.Exists(Paths.WisprFlow))
        {
            Button wispr = null!;
            wispr = Ui.Button("Add Wispr Flow", false, async () =>
            {
                wispr.IsEnabled = false;
                await _hub.AddLink(new LinkConfig { Kind = LinkKind.WisprFlow, Name = "Wispr Flow" });
            });
            wispr.ToolTip = "Found on this PC. Only word counts and your plan are read, never what you said.";
            wispr.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(wispr);
        }
        panel.Children.Add(row);
        return panel;
    }

    /// <summary>Credits used each day by one service, and what used the most. Services count credits differently, so each has its own chart.</summary>
    private void Uses(StackPanel card, ProviderView v, DateTimeOffset now)
    {
        const int days = 30;
        var first = now.Date.AddDays(1 - days);
        var c = CultureInfo.CurrentCulture;
        var sums = new double[days];
        foreach (var u in v.Uses)
            if ((u.At.LocalDateTime.Date - first).Days is >= 0 and < days and var i) sums[i] += u.Credits;
        var buckets = sums.Select((n, i) => new Bucket(first.AddDays(i).ToString("d MMM", c), first.AddDays(i).ToString("dddd d MMM", c), new[] { Math.Max(0, n) })).ToList();

        string name = $"Used in the last {days} days", total = Fmt.Count(sums.Sum());
        var title = Ui.Text(name, 12, "Ink2");
        var value = Ui.Text(total, 12, bold: true);
        var chart = new ColumnChart { Height = 84, Margin = new Thickness(0, 4, 0, 0), Format = Fmt.Count };
        chart.Set(buckets, new[] { "S" + v.Slot });
        AutomationProperties.SetName(chart, $"{v.Name}, {name.ToLower(c)}: {total}");
        chart.Hovered += i => (title.Text, value.Text) = i < 0 ? (name, total) : (buckets[i].Title, Fmt.Count(sums[i]));
        var history = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Children = { Ui.Split(title, value), chart } };
        _parts.Add((history, 3));
        card.Children.Add(history);

        var rows = v.Uses.GroupBy(u => Fmt.Model(u.Name)).Select(g => (Name: g.Key, Credits: g.Sum(u => u.Credits))).Where(r => r.Credits > 0).OrderByDescending(r => r.Credits).ToList();
        if (rows.Count > 5) rows = rows.Take(4).Append(($"{rows.Count - 4} others", rows.Skip(4).Sum(r => r.Credits))).ToList();
        var table = Table(new[] { "Used for", "Credits" }, rows.Select(r => new[] { r.Name, Fmt.Count(r.Credits) }));
        _parts.Add((table, 4));
        card.Children.Add(table);
    }

    /// <summary>Money spent each day across the linked APIs.</summary>
    private FrameworkElement? Spending(List<ProviderView> all)
    {
        var shown = all.Where(v => v.Spend is not null).ToList();
        if (shown.Count == 0) return null;
        int days = _settings.SpendDays is 7 or 30 ? _settings.SpendDays : 0;
        var today = DateTime.UtcNow.Date; // the services count their days in UTC
        var first = days == 0 ? new DateTime(today.Year, today.Month, 1) : today.AddDays(1 - days);
        int count = days == 0 ? DateTime.DaysInMonth(today.Year, today.Month) : days;
        var c = CultureInfo.CurrentCulture;

        var sums = Enumerable.Range(0, count).Select(_ => new double[shown.Count]).ToArray();
        var recs = shown.SelectMany((v, s) => v.Spend!.Where(r => r.Day >= first && r.Day < first.AddDays(count)).Select(r => (Rec: r, Series: s))).ToList();
        foreach (var (r, s) in recs) sums[(r.Day - first).Days][s] += r.Usd;
        var buckets = sums.Select((v, i) => new Bucket(first.AddDays(i).ToString(days == 7 ? "ddd" : "d MMM", c), first.AddDays(i).ToString("dddd d MMM", c), v)).ToList();

        var apart = all.Where(v => v.Spend is null && v.MonthUsd is not null).ToList();
        double total = recs.Sum(r => r.Rec.Usd) + (days == 0 ? apart.Sum(v => v.MonthUsd!.Value) : 0);
        string names = string.Join(" and ", apart.Select(v => v.Name));
        string about = apart.Count == 0 ? "" : days == 0 ? $"{names} only in the total: no daily figures are shared." : $"Without {names}: no daily figures are shared.";
        var sub = Ui.Text(about, 12, "Ink2", wrap: true);
        sub.Visibility = about.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var rows = recs.GroupBy(r => (r.Series, Model: Fmt.Model(r.Rec.Model))).Select(g => (Name: g.Key.Model, From: shown[g.Key.Series].Name, Usd: g.Sum(r => r.Rec.Usd)))
            .Where(r => r.Usd > 0).OrderByDescending(r => r.Usd).ToList();
        var cells = rows.Take(rows.Count > 6 ? 5 : 6).Select(r => new[] { r.Name, r.From, Fmt.Money(r.Usd) }).ToList();
        if (rows.Count > 6) cells.Add(new[] { $"{rows.Count - 5} others", "", Fmt.Money(rows.Skip(5).Sum(r => r.Usd)) });
        var choice = Ui.Segments("spend", new[] { ("Month", "0"), ("7 days", "7"), ("30 days", "30") }, days.ToString(CultureInfo.InvariantCulture),
            d => { _settings.SpendDays = int.Parse(d, CultureInfo.InvariantCulture); if (_menu is not null) _settings.Save(); Render(); });
        return History(days == 0 ? today.ToString("MMMM", c) : $"Last {days} days", choice, total, "spent", "What the linked services say you have spent. They count their days in UTC, so around midnight an amount can sit under the day before or after.", Fmt.Money, sub, buckets, shown, 3, null, (Table(new[] { "Model", "Service", "Spent" }, cells), 4));
    }
}
