using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace AiUsage;

/// <summary>Adds and removes linked services. A link is checked before it is saved.</summary>
public sealed class LinkWindow : Window
{
    private const string ExampleFeed = """
        {
          "plan": "Free",
          "text": "Any short line you want on the card",
          "limits": [
            { "label": "Daily", "used": 40, "limit": 100, "hours": 24, "resetsAt": "2027-01-02T00:00:00Z" }
          ],
          "tokens": [
            { "time": "2027-01-01T09:30:00Z", "model": "my-model", "input": 1200, "output": 350, "cached": 0 }
          ]
        }
        """;

    private readonly Hub _hub;
    private readonly StackPanel _body = new() { Margin = new Thickness(20, 14, 20, 20) };
    private KindInfo _kind;
    private string _period = "day";
    private CancellationTokenSource? _signIn;

    public bool IsAdded { get; private set; }

    public LinkWindow(Hub hub, Tab tab, KindInfo? kind = null)
    {
        _hub = hub;
        _kind = kind ?? KindInfo.All.First(k => k.Tab == (tab == Tab.Api ? Tab.Api : Tab.Credits));
        Ui.Frame(this, "Link a service", 484);
        Content = Ui.Shell(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 60) });
        MouseLeftButtonDown += (_, a) => { if (a.ButtonState == MouseButtonState.Pressed) DragMove(); };
        KeyDown += (_, a) => { if (a.Key == Key.Escape) Close(); };
        Closed += (_, _) => _signIn?.Cancel();
        Render();
    }

    public void Snapshot(string path) => Ui.SavePicture(this, path);

    private static T Spaced<T>(T t, double top) where T : FrameworkElement { t.Margin = new Thickness(0, top, 0, 0); return t; }

    private void Render()
    {
        _signIn?.Cancel();
        _body.Children.Clear();
        _body.Children.Add(Ui.Split(Ui.Text("Link a service", 16, bold: true), Ui.IconButton("\uE8BB", "Close", Close), new Thickness(0, 0, -8, 0)));
        _body.Children.Add(Spaced(Ui.Text("Claude Code and Codex are found on their own. Add anything else here.", 13, "Ink2", wrap: true), 2));

        _body.Children.Add(Spaced(Ui.Segments("group", new[] { ("Credits", "Credits"), ("API costs", "Api"), ("Anything else", "Overview") }, _kind.Tab.ToString(),
            g => Pick(KindInfo.All.First(k => k.Tab.ToString() == g))), 12));
        var choices = new UniformGrid { Columns = 2, Margin = new Thickness(0, 10, -6, 0) };
        foreach (var k in KindInfo.All.Where(k => k.Tab == _kind.Tab))
        {
            var r = new RadioButton { Content = Ui.Text(k.Title, 13, bold: true), GroupName = "kind", IsChecked = k == _kind, Style = (Style)FindResource("Choice"), Margin = new Thickness(0, 0, 6, 6) };
            AutomationProperties.SetName(r, $"{k.Title}. {k.About}");
            r.Checked += (_, _) => Pick(k);
            choices.Children.Add(r);
        }
        _body.Children.Add(choices);
        _body.Children.Add(Spaced(Ui.Text(_kind.About, 13, wrap: true), 6));
        Form();
        Linked();
    }

    private void Pick(KindInfo k) { _kind = k; Render(); }

    private void Linked()
    {
        if (_hub.LinkList.Count == 0) return;
        var line = Spaced(new Border { Height = 1 }, 18);
        line.SetResourceReference(Border.BackgroundProperty, "Line");
        _body.Children.Add(line);
        _body.Children.Add(Spaced(Ui.Text("Linked now", 12, "Ink2"), 12));
        foreach (var link in _hub.LinkList.ToList())
        {
            Button remove = null!;
            remove = Ui.Button("Remove", false, () =>
            {
                // The second click removes it: a sign-in or a count can't be brought back.
                if (remove.Content is "Remove") { remove.Content = "Remove for good"; return; }
                _hub.RemoveLink(link);
                Render();
            });
            AutomationProperties.SetName(remove, "Remove " + link.Name);
            string title = KindInfo.Of(link.Kind).Title;
            var kind = Ui.Text(title == link.Name ? "" : title, 12, "Ink2");
            kind.Margin = new Thickness(8, 1, 0, 0);
            _body.Children.Add(Ui.Split(Ui.Row(Ui.Text(link.Name, 13, bold: true), kind), remove, new Thickness(0, 8, 0, 0)));
        }
    }

    private T Field<T>(string label, T box) where T : Control
    {
        box.Style = (Style)FindResource("Field");
        box.SetResourceReference(box is PasswordBox ? PasswordBox.CaretBrushProperty : TextBox.CaretBrushProperty, "Ink");
        AutomationProperties.SetName(box, label);
        _body.Children.Add(Spaced(Ui.Text(label, 12, "Ink2"), 10));
        _body.Children.Add(Spaced(box, 4));
        return box;
    }

    private void Note(string s) => _body.Children.Add(Spaced(Ui.Text(s, 12, "Ink2", wrap: true), 10));

    private void Form()
    {
        var name = Field("Name on the widget", new TextBox { Text = _kind.DefaultName, MaxLength = 30 });
        // Higgsfield hands out a key in two parts.
        var keys = _kind.NeedsKey ? _kind.KeyLabel.Split('|').Select(label => (Label: label, Box: Field(label, new PasswordBox()))).ToList() : new();
        var source = _kind.Kind == LinkKind.Feed ? Field("File path or web address", new TextBox()) : null;
        var limit = _kind.LimitLabel.Length > 0 ? Field(_kind.LimitLabel, new TextBox { Text = _kind.Kind == LinkKind.Counter ? "100" : "", MaxLength = 9 }) : null;

        if (_kind.Kind == LinkKind.Counter)
        {
            _body.Children.Add(Spaced(Ui.Text("Starts over every", 12, "Ink2"), 10));
            _body.Children.Add(Spaced(Ui.Segments("period", new[] { ("5 hours", "5h"), ("Day", "day"), ("Week", "week"), ("Month", "month") }, _period, p => _period = p), 4));
        }
        if (_kind.NeedsKey) Note("The key is encrypted for your Windows account and is sent only to this service.");
        if (_kind.Kind == LinkKind.Higgsfield)
            Note("Your browser opens Higgsfield's sign-in page, so this app never sees your password. Higgsfield offers apps one kind of access, which could also create things. This app only ever reads your credits.");
        if (source is not null)
        {
            var example = Ui.Button("Make an example file", false, () =>
            {
                string path = Path.Combine(Paths.Data, "example-feed.json");
                Directory.CreateDirectory(Paths.Data);
                if (!File.Exists(path)) File.WriteAllText(path, ExampleFeed);
                source.Text = path;
            });
            example.HorizontalAlignment = HorizontalAlignment.Left;
            _body.Children.Add(Spaced(example, 8));
        }

        var problem = Spaced(Ui.Text("", 12, wrap: true), 10);
        problem.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Assertive);
        void Say(string s) { problem.Text = s; problem.Visibility = Visibility.Visible; }
        _body.Children.Add(problem);

        string label = _kind.Kind == LinkKind.Higgsfield ? "Sign in with Higgsfield" : "Add to widget";
        Button add = null!;
        add = Ui.Button(label, true, async () =>
        {
            var link = new LinkConfig { Kind = _kind.Kind, Name = name.Text.Trim(), Period = _period, Source = source?.Text.Trim().Trim('"') };
            if (link.Name.Length == 0) { Say("Give it a name."); return; }
            if (keys.FirstOrDefault(k => k.Box.Password.Trim().Length == 0) is { Box: not null } missing) { Say($"Paste your {char.ToLowerInvariant(missing.Label[0])}{missing.Label[1..]} first."); return; }
            if (keys.Count > 0) link.Key = string.Join(":", keys.Select(k => k.Box.Password.Trim()));
            if (source is not null && link.Source!.Length == 0) { Say("Enter a file path or web address."); return; }
            if (limit is { Text.Length: > 0 })
            {
                if (!double.TryParse(limit.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out double n) || n <= 0) { Say("The limit must be a number above zero."); return; }
                link.Limit = n;
            }

            add.IsEnabled = false;
            string? wrong = null;
            if (_kind.Kind == LinkKind.Higgsfield)
            {
                add.Content = "Waiting for your browser…";
                Say("Finish signing in on the page that opened. This window adds the account when you are done.");
                using var wait = _signIn = new CancellationTokenSource(TimeSpan.FromMinutes(10));
                try { link.Key = await Higgsfield.SignIn(wait.Token); }
                catch (Exception e) when (e is LinkException or System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or IOException
                    or InvalidOperationException or KeyNotFoundException or System.ComponentModel.Win32Exception or System.Net.Sockets.SocketException)
                {
                    if (_signIn != wait || !IsLoaded) return; // the user moved on
                    wrong = e is LinkException ? e.Message : e is OperationCanceledException ? "The sign-in took too long. Try again." : "Couldn't reach Higgsfield. Check your internet connection.";
                }
                _signIn = null;
                Activate();
            }
            if (wrong is null)
            {
                add.Content = "Checking…";
                var result = await Links.Read(link);
                if (!IsLoaded) return;
                // A sign-in that worked is kept when only the reading failed. The widget says so and tries again by itself.
                if (result.IsProblem && (result.IsRefused || _kind.Kind != LinkKind.Higgsfield)) wrong = result.Note ?? "That didn't work.";
            }
            if (wrong is not null)
            {
                Say(wrong);
                (add.IsEnabled, add.Content) = (true, label);
                return;
            }
            link.IsChanged = false;
            await _hub.AddLink(link);
            IsAdded = true;
            Close();
        });
        add.IsDefault = true;
        var row = Ui.Row(add);
        if (_kind.KeyPage is { } page)
        {
            var get = Ui.Button("Get a key", false, () => Ui.Open(page));
            get.ToolTip = page;
            get.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(get);
        }
        _body.Children.Add(Spaced(row, 16));
    }
}
