using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace AiUsage;

/// <summary>The plain answer at the top, what a card says about itself, and the help for what is missing or broken.</summary>
public sealed partial class MainWindow
{
    private static bool _isAddingPlugin;
    private static ClaudePlugin.Result? _pluginResult;

    /// <summary>Whether everything lasts, and if not, what runs out first. The view it talks about is left in <paramref name="about"/>.</summary>
    private FrameworkElement? Answer(DateTimeOffset now, out ProviderView? about)
    {
        about = null;
        var all = _hub.Views.Where(v => v.Limits.Count > 0).Select(v => (View: v, Limit: Pace.Worst(v, now)!))
            .OrderByDescending(x => Pace.Of(x.Limit, now)).ThenByDescending(x => x.Limit.Percent).ToList();
        if (all.Count == 0) return null;
        var (view, limit) = all[0];
        var standing = Pace.Of(limit, now);

        string head, detail;
        if (Pace.Head(view, limit, now, true) is { } wrong)
        {
            about = view;
            (head, detail) = (wrong, Pace.Detail(limit, now));
            // Someone who is stopped in one app wants to know whether the other one still works.
            if (standing >= Standing.Almost && view.Link is null && _hub.Views.Find(v => v.Link is null && v != view && v.Limits.Count > 0 && Pace.Of(v, now) < Standing.Almost) is { } other)
                detail += $" {other.Name} still has {100 - other.Limits.Max(l => l.Percent):0}% left.";
        }
        else
        {
            bool isPart = _hub.Views.Any(v => v.Note == Hub.NeedsPlugin); // nothing is known about Claude yet, so don't speak for it
            head = isPart && all.Count == 1 ? $"{view.Name} is on track" : "You\u2019re on track";
            var ahead = all.SelectMany(x => x.View.Limits.Select(l => (x.View, Limit: l))).Where(x => Pace.IsAhead(x.Limit, now)).OrderByDescending(x => x.Limit.Percent).FirstOrDefault();
            if (ahead.Limit is not null) head = "You\u2019re fine for now";
            detail = ahead.Limit is not null ? Pace.Ahead(ahead.View, ahead.Limit) : limit.Percent < 1 ? "Nothing is used yet." : all.Any(x => x.Limit.ResetsAt is not null) ? "At this speed, nothing runs out before it resets." : "Nothing is about to run out.";
            if (isPart) detail += " Claude\u2019s limits aren\u2019t turned on yet.";
        }

        var icon = Ui.Icon(standing == Standing.Fine ? "\uE930" : "\uE7BA", 20, standing switch { Standing.Fine => "Good", >= Standing.Almost => "Crit", _ => "Warn" });
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 1, 11, 0);
        var words = new StackPanel { Children = { Ui.Text(head, 15, bold: true, wrap: true), Ui.Spaced(Ui.Text(detail, 12, "Ink2", wrap: true), 2) } };
        var others = all.Skip(1).Where(x => Pace.Of(x.Limit, now) > Standing.Fine).ToList();
        foreach (var (v, l) in others.Take(2)) words.Children.Add(Ui.Spaced(Ui.Text(Pace.Head(v, l, now, true) + ".", 12, "Ink2", wrap: true), 2));
        var row = Ui.Split(icon, words);
        Flip(row, GridLength.Auto);
        var box = Ui.Box(row, new Thickness(12, 10, 12, 11));
        box.Margin = new Thickness(0, 8, 0, 0);
        AutomationProperties.SetName(box, $"{head}. {detail}");
        return box;
    }

    /// <summary>A linked service that stays broken until someone does something. Shown at every size.</summary>
    private FrameworkElement Broken(ProviderView v)
    {
        var icon = Ui.Icon("\uE7BA", 14, "Warn");
        icon.Margin = new Thickness(3, 0, 14, 0);
        var fix = Fix(v);
        (fix.Margin, fix.VerticalAlignment) = (new Thickness(10, 0, 0, 0), VerticalAlignment.Center);
        var name = Ui.Split(icon, Ui.Text($"{v.Name} stopped updating", 12, wrap: true));
        Flip(name, GridLength.Auto);
        var box = Ui.Box(Ui.Split(name, fix), new Thickness(12, 8, 10, 8));
        box.Margin = new Thickness(0, 8, 0, 0);
        return box;
    }

    /// <summary>Shown until it is read once: what the line on the bars means.</summary>
    private FrameworkElement BarTip()
    {
        var ok = Ui.Button("Got it", false, () => { _settings.KnowsBars = true; _settings.Save(); Render(); });
        (ok.FontSize, ok.Padding, ok.VerticalAlignment) = (12, new Thickness(10, 4, 10, 4), VerticalAlignment.Center);
        ok.Margin = new Thickness(10, 0, 0, 0);
        var box = Ui.Box(Ui.Split(Ui.Text("The line on a bar shows how much of the time has passed. Color past the line means you\u2019re using it up early.", 12, wrap: true), ok), new Thickness(12, 8, 10, 8));
        box.Margin = new Thickness(0, 12, 0, 0);
        return box;
    }

    /// <summary>How a card stands, in two words with an icon. Nothing when all is well.</summary>
    private static FrameworkElement? Mark(Standing s)
    {
        if (s == Standing.Fine) return null;
        var icon = Ui.Icon("\uE7BA", 12, s >= Standing.Almost ? "Crit" : "Warn");
        icon.Margin = new Thickness(0, 0, 5, 0);
        return Ui.Row(icon, Ui.Text(Pace.Word(s), 12));
    }

    /// <summary>The button that solves what a linked service complains about.</summary>
    private FrameworkElement Fix(ProviderView v)
    {
        var link = v.Link!;
        bool isMine = v.IsRefused || link.Kind == LinkKind.Feed;
        Button b = null!;
        b = Ui.Button(isMine ? link.Kind == LinkKind.Higgsfield ? "Sign in again" : "Fix this" : "Try again", isMine, async () =>
        {
            if (isMine) { OpenLinks(link); return; }
            (b.IsEnabled, b.Content) = (false, "Trying\u2026");
            await _hub.ReadAgain(link);
        });
        b.FontSize = 12;
        b.Tag = "fix " + v.Id;
        AutomationProperties.SetName(b, $"{b.Content}: {v.Name}");
        b.HorizontalAlignment = HorizontalAlignment.Left;
        return Ui.Spaced(b, 8);
    }

    /// <summary>Adds the plugin that hands over Claude's limits, or says what stands in the way.</summary>
    private FrameworkElement PluginHelp()
    {
        var panel = new StackPanel();
        void Say(string s) => panel.Children.Add(Ui.Spaced(Ui.Text(s, 12, "Ink2", wrap: true), 6));
        Button Copy(string text)
        {
            Button b = null!;
            b = Ui.Button("Copy the line", true, () => b.Content = Ui.Copy(text) ? "Copied" : "Try again");
            return b;
        }
        if (_isAddingPlugin) { Say("Adding it to Claude Code. This can take a minute\u2026"); return panel; }
        if (_pluginResult == ClaudePlugin.Result.Done) { Say("Done. Start a new chat in Claude Code and send a message. Your limits appear here after the first reply."); return panel; }

        Say(_pluginResult switch
        {
            ClaudePlugin.Result.NoClaude => "The claude command isn\u2019t on this PC, so Claude Code has to add it itself. Copy this line and send it in a Claude Code chat:",
            ClaudePlugin.Result.NoGit => "Claude Code needs Git to fetch plugins, and it isn\u2019t on this PC. Install it, then press Turn on limits again.",
            ClaudePlugin.Result.Failed => "Claude Code couldn\u2019t add it. Copy this line and send it in a Claude Code chat to see why:",
            _ => Hub.NeedsPlugin,
        });
        Button main;
        if (_pluginResult is ClaudePlugin.Result.NoClaude or ClaudePlugin.Result.Failed)
        {
            var line = Ui.Text(ClaudePlugin.ChatCommand, 12, wrap: true);
            line.FontFamily = new System.Windows.Media.FontFamily("Consolas");
            panel.Children.Add(Ui.Spaced(Ui.Box(line, new Thickness(10, 7, 10, 7)), 6));
            main = Copy(ClaudePlugin.ChatCommand);
        }
        else main = Ui.Button("Turn on limits", true, AddPlugin);
        var row = Ui.Row(main);
        void Also(string text, Action click) { var b = Ui.Button(text, false, click); b.Margin = new Thickness(8, 0, 0, 0); row.Children.Add(b); }
        if (_pluginResult == ClaudePlugin.Result.NoGit) Also("Get Git", () => Ui.Open("https://git-scm.com/download/win"));
        Also("How it works", () => Ui.Open(Setup.Page + "#turn-on-claudes-limits"));
        panel.Children.Add(Ui.Spaced(row, 9));
        return panel;
    }

    private async void AddPlugin()
    {
        (_isAddingPlugin, _pluginResult) = (true, null);
        Render();
        _pluginResult = await ClaudePlugin.Add();
        _isAddingPlugin = false;
        Render();
    }

    /// <summary>For someone who has linked nothing yet: what else the widget can show.</summary>
    private FrameworkElement More()
    {
        bool hasWispr = System.IO.File.Exists(Paths.WisprFlow);
        return Offer((hasWispr ? "Wispr Flow is on this PC. Add it here, or " : "Add ") + "Higgsfield, ElevenLabs, OpenAI and others.", "Add a service", () => OpenLinks(), () => _settings.HideMore = true);
    }

    /// <summary>Until the phone is on, or the user has closed this.</summary>
    private FrameworkElement OnPhone() => Offer("See this live on your phone too.", "Show me how", () => OpenSettings("phone"), () => _settings.HidePhone = true);

    private FrameworkElement Offer(string text, string label, Action go, Action hide)
    {
        var button = Ui.Button(label, false, go);
        (button.FontSize, button.Padding, button.Margin) = (12, new Thickness(10, 4, 10, 4), new Thickness(10, 0, 0, 0));
        var close = Ui.IconButton("\uE8BB", "Hide this", () => { hide(); _settings.Save(); Render(); });
        return new StackPanel { Children = { Line(14, 10), Ui.Split(Ui.Text(text, 12, "Ink2", wrap: true), Ui.Row(button, close), new Thickness(0, 0, -8, 0)) } };
    }
}
