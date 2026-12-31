using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace AiUsage;

/// <summary>Adds and removes linked LLMs. A link is checked before it is saved.</summary>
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
    private KindInfo _kind = KindInfo.All[0];
    private string _period = "day";

    public LinkWindow(Hub hub)
    {
        _hub = hub;
        Ui.Frame(this, "Link an LLM", 484);
        Content = Ui.Shell(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 60) });
        MouseLeftButtonDown += (_, a) => { if (a.ButtonState == MouseButtonState.Pressed) DragMove(); };
        KeyDown += (_, a) => { if (a.Key == Key.Escape) Close(); };
        Render();
    }

    public void Snapshot(string path) => Ui.SavePicture(this, path);

    private static TextBlock Spaced(TextBlock t, double top) { t.Margin = new Thickness(0, top, 0, 0); return t; }

    private void Render()
    {
        _body.Children.Clear();
        _body.Children.Add(Ui.Split(Ui.Text("Link an LLM", 16, bold: true), Ui.IconButton("\uE8BB", "Close", Close), new Thickness(0, 0, -8, 0)));
        _body.Children.Add(Spaced(Ui.Text("Claude Code and Codex are found on their own. Add anything else here.", 13, "Ink2", wrap: true), 2));

        foreach (var link in _hub.LinkList.ToList())
        {
            var remove = Ui.Button("Remove", false, () => { _hub.RemoveLink(link); Render(); });
            AutomationProperties.SetName(remove, "Remove " + link.Name);
            var kind = Ui.Text(KindInfo.Of(link.Kind).Title, 12, "Ink2");
            kind.Margin = new Thickness(8, 1, 0, 0);
            _body.Children.Add(Ui.Split(Ui.Row(Ui.Text(link.Name, 13, bold: true), kind), remove, new Thickness(0, 10, 0, 0)));
        }

        var choices = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var k in KindInfo.All)
        {
            var text = new StackPanel { Children = { Ui.Text(k.Title, 13, bold: true), Ui.Text(k.About, 12, "Ink2", wrap: true) } };
            var r = new RadioButton { Content = text, GroupName = "kind", IsChecked = k == _kind, Style = (Style)FindResource("Choice"), Margin = new Thickness(0, 0, 0, 6) };
            AutomationProperties.SetName(r, $"{k.Title}. {k.About}");
            r.Checked += (_, _) => { _kind = k; Render(); };
            choices.Children.Add(r);
        }
        _body.Children.Add(choices);
        Form();
    }

    private T Field<T>(string label, T box) where T : Control
    {
        box.Style = (Style)FindResource("Field");
        box.SetResourceReference(box is PasswordBox ? PasswordBox.CaretBrushProperty : TextBox.CaretBrushProperty, "Ink");
        AutomationProperties.SetName(box, label);
        var t = Spaced(Ui.Text(label, 12, "Ink2"), 8);
        _body.Children.Add(t);
        box.Margin = new Thickness(0, 4, 0, 0);
        _body.Children.Add(box);
        return box;
    }

    private void Form()
    {
        var name = Field("Name", new TextBox { Text = _kind.DefaultName, MaxLength = 30 });
        var key = _kind.NeedsKey ? Field(_kind.KeyLabel, new PasswordBox()) : null;
        var source = _kind.Kind == LinkKind.Feed ? Field("File path or web address", new TextBox()) : null;
        var limit = _kind.LimitLabel.Length > 0 ? Field(_kind.LimitLabel, new TextBox { Text = _kind.Kind == LinkKind.Counter ? "100" : "", MaxLength = 9 }) : null;

        if (_kind.Kind == LinkKind.Counter)
        {
            _body.Children.Add(Spaced(Ui.Text("Starts over every", 12, "Ink2"), 8));
            var period = Ui.Segments("period", new[] { ("5 hours", "5h"), ("Day", "day"), ("Week", "week"), ("Month", "month") }, _period, p => _period = p);
            period.Margin = new Thickness(0, 4, 0, 0);
            _body.Children.Add(period);
        }
        if (_kind.NeedsKey)
            _body.Children.Add(Spaced(Ui.Text("The key is encrypted for your Windows account and is sent only to this service.", 12, "Ink2", wrap: true), 8));
        if (source is not null)
        {
            var example = Ui.Button("Make an example file", false, () =>
            {
                string path = System.IO.Path.Combine(Paths.Data, "example-feed.json");
                Directory.CreateDirectory(Paths.Data);
                if (!File.Exists(path)) File.WriteAllText(path, ExampleFeed);
                source.Text = path;
            });
            example.HorizontalAlignment = HorizontalAlignment.Left;
            example.Margin = new Thickness(0, 8, 0, 0);
            _body.Children.Add(example);
        }

        var problem = Spaced(Ui.Text("", 12, wrap: true), 10);
        problem.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Assertive);
        void Say(string s) { problem.Text = s; problem.Visibility = Visibility.Visible; }
        _body.Children.Add(problem);

        Button add = null!;
        add = Ui.Button("Add to widget", true, async () =>
        {
            var link = new LinkConfig { Kind = _kind.Kind, Name = name.Text.Trim(), Period = _period, Source = source?.Text.Trim().Trim('"') };
            if (link.Name.Length == 0) { Say("Give it a name."); return; }
            if (key is not null)
            {
                if (key.Password.Trim().Length == 0) { Say($"Paste your {_kind.KeyLabel.ToLowerInvariant()} first."); return; }
                link.Key = key.Password.Trim();
            }
            if (source is not null && link.Source!.Length == 0) { Say("Enter a file path or web address."); return; }
            if (limit is { Text.Length: > 0 })
            {
                if (!double.TryParse(limit.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out double n) || n <= 0) { Say("The limit must be a number above zero."); return; }
                link.Limit = n;
            }

            add.IsEnabled = false;
            add.Content = "Checking…";
            var result = await Links.Read(link);
            if (result.IsProblem)
            {
                Say(result.Note ?? "That didn't work.");
                add.IsEnabled = true;
                add.Content = "Add to widget";
                return;
            }
            await _hub.AddLink(link);
            Close();
        });
        add.Margin = new Thickness(0, 14, 0, 0);
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.IsDefault = true;
        _body.Children.Add(add);
    }
}
