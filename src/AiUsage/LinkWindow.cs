using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace AiUsage;

/// <summary>
/// Adds, changes and removes services, one step at a time: a list to search, a page with the steps for one service, and
/// a page that shows its first figures. A link is checked before it is saved.
/// </summary>
public sealed class LinkWindow : Window
{
    private const double ListHeight = 430;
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
    private CancellationTokenSource? _signIn;
    private TextBlock _problem = null!;
    private bool _isMine;
    private string _typed = "";

    public bool IsAdded { get; private set; }
    /// <summary>Closes a few seconds after a service was added, for a window that a command opened.</summary>
    public bool ClosesItself { get; init; }

    public LinkWindow(Hub hub, KindInfo? kind = null, LinkConfig? change = null, bool isMine = false)
    {
        (_hub, _isMine) = (hub, isMine);
        Ui.Frame(this, "Add a service", 460);
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"));
        Content = Ui.Shell(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 60) / Ui.Zoom });
        MouseLeftButtonDown += (_, a) => { if (a.ButtonState == MouseButtonState.Pressed) DragMove(); };
        KeyDown += (_, a) => { if (a.Key == Key.Escape) Close(); };
        Closed += (_, _) => _signIn?.Cancel();
        if (change is not null) Change(change);
        else if (kind is not null) Form(kind);
        else List();
    }

    public void Snapshot(string path) => Ui.SavePicture(this, path);

    // ---- building blocks ----

    private T Add<T>(T part, double top = 0) where T : FrameworkElement { _body.Children.Add(Ui.Spaced(part, top)); return part; }

    private void Start(string title, Action? back)
    {
        _signIn?.Cancel();
        _signIn = null;
        _body.Children.Clear();
        Title = title;
        var head = Ui.Row();
        if (back is not null) { var b = Ui.IconButton("\uE72B", "Back", back); b.Margin = new Thickness(-8, 0, 4, 0); head.Children.Add(b); }
        head.Children.Add(Ui.Text(title, 16, bold: true));
        _body.Children.Add(Ui.Split(head, Ui.IconButton("\uE8BB", "Close", Close), new Thickness(0, 0, -8, 0)));
        _problem = Ui.Text("", 12, wrap: true);
        AutomationProperties.SetLiveSetting(_problem, AutomationLiveSetting.Assertive);
    }

    private void Say(string s, bool isWrong = true)
    {
        _problem.Text = s;
        var icon = Ui.Icon("\uE7BA", 13, "Warn");
        icon.Margin = new Thickness(0, 1, 8, 0);
        icon.VerticalAlignment = VerticalAlignment.Top;
        if (_problem.Parent is Panel old) old.Children.Remove(_problem);
        var row = Ui.Split(isWrong ? icon : new Grid(), _problem);
        (row.ColumnDefinitions[0].Width, row.ColumnDefinitions[1].Width) = (GridLength.Auto, new GridLength(1, GridUnitType.Star));
        _place.Child = Ui.Box(row, new Thickness(11, 8, 11, 9));
        _place.Visibility = Visibility.Visible;
    }

    private Border _place = new();

    private void Place() { _place = new Border { Visibility = Visibility.Collapsed }; Add(_place, 12); }

    /// <summary>A numbered step with what to do and the controls for it.</summary>
    private void Step(int number, string text, params FrameworkElement[] parts)
    {
        var circle = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 10, 0), Child = Ui.Text(number.ToString(CultureInfo.CurrentCulture), 12, bold: true) };
        ((TextBlock)circle.Child).HorizontalAlignment = HorizontalAlignment.Center;
        circle.SetResourceReference(Border.BackgroundProperty, "Track");
        var right = new StackPanel { Children = { Ui.Spaced(Ui.Text(text, 13, wrap: true), 2) } };
        foreach (var p in parts) right.Children.Add(p);
        var row = Ui.Split(circle, right);
        (row.ColumnDefinitions[0].Width, row.ColumnDefinitions[1].Width) = (GridLength.Auto, new GridLength(1, GridUnitType.Star));
        Add(row, 16);
    }

    private T Styled<T>(T box, string label) where T : Control
    {
        box.Style = (Style)FindResource("Field");
        box.SetResourceReference(box is PasswordBox ? PasswordBox.CaretBrushProperty : System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "Ink");
        AutomationProperties.SetName(box, label);
        return box;
    }

    private static Button AtLeft(Button b) { b.HorizontalAlignment = HorizontalAlignment.Left; return b; }

    private static void Labelled(Panel to, string label, FrameworkElement box, double top = 12)
    {
        to.Children.Add(Ui.Spaced(Ui.Text(label, 12, "Ink2"), top));
        to.Children.Add(Ui.Spaced(box, 4));
    }

    private (string Label, PasswordBox Box) KeyBox(Panel to, string label, double top)
    {
        var box = Styled(new PasswordBox(), label);
        var paste = Ui.Button("Paste", false, () =>
        {
            try { box.Password = Clipboard.GetText().Trim(); box.Focus(); }
            catch (System.Runtime.InteropServices.ExternalException) { } // another app holds the clipboard
        });
        AutomationProperties.SetName(paste, $"Paste the {label}");
        paste.Margin = new Thickness(8, 0, 0, 0);
        Labelled(to, label, Ui.Split(box, paste), top);
        return (label, box);
    }

    // ---- the list ----

    private void List()
    {
        if (_hub.LinkList.Count == 0) _isMine = false;
        Start(_isMine ? "Your services" : "Add a service", null);
        if (_hub.LinkList.Count > 0)
            Add(Ui.Segments("list", new[] { ("Add new", ""), ($"On your widget ({_hub.LinkList.Count})", "mine") }, _isMine ? "mine" : "", p => { _isMine = p.Length > 0; List(); }), 10);

        var rows = new StackPanel { Margin = new Thickness(10, 0, 10, 0) };
        var scroll = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Height = _isMine ? double.NaN : ListHeight, MaxHeight = ListHeight + 60 };
        if (_isMine)
        {
            foreach (var link in _hub.LinkList.ToList()) rows.Children.Add(Mine(link));
            _body.Children.Add(scroll);
            scroll.Margin = new Thickness(-10, 10, -10, 0);
            Add(Ui.Text("Click one to rename it, replace its key or remove it. Claude Code and Codex are here on their own.", 12, "Ink2", wrap: true), 12);
            return;
        }
        var search = Styled(new TextBox { Text = _typed, MaxLength = 30 }, "Search for a service");
        var hint = Ui.Text("Search, for example Gemini or Runway", 13, "Ink2");
        (hint.Margin, hint.IsHitTestVisible) = (new Thickness(11, 0, 0, 0), false);
        Add(new Grid { Children = { search, hint } }, 10);
        _body.Children.Add(scroll);
        scroll.Margin = new Thickness(-10, 8, -10, 0);
        void Show()
        {
            _typed = search.Text;
            hint.Visibility = _typed.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Choices(rows, _typed.Trim());
            scroll.ScrollToTop();
        }
        search.TextChanged += (_, _) => Show();
        search.KeyDown += (_, a) => { if (a.Key == Key.Enter && rows.Children.OfType<Button>().FirstOrDefault() is { } first) first.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); };
        Show();
        Dispatcher.BeginInvoke(() => search.Focus(), DispatcherPriority.Loaded);
    }

    private void Choices(StackPanel rows, string typed)
    {
        rows.Children.Clear();
        void Head(string s) => rows.Children.Add(Ui.Spaced(Ui.Text(s, 12, "Ink2"), rows.Children.Count == 0 ? 4 : 14));
        void Row(KindInfo k, string? title = null, string? about = null) => rows.Children.Add(Choice(title ?? k.Title, about ?? k.About, k.Needs, () => Form(k, title)));

        if (typed.Length == 0)
        {
            bool hasWispr = File.Exists(Paths.WisprFlow) && _hub.LinkList.All(l => l.Kind != LinkKind.WisprFlow);
            if (hasWispr) { Head("Found on this PC"); Row(KindInfo.Of(LinkKind.WisprFlow)); }
            foreach (var (tab, title) in new[] { (Tab.Credits, "Credits and plans"), (Tab.Api, "API costs"), (Tab.Overview, "Anything else") })
            {
                Head(title);
                foreach (var k in KindInfo.All.Where(k => k.Tab == tab && !(hasWispr && k.Kind == LinkKind.WisprFlow))) Row(k);
            }
            return;
        }

        string low = typed.ToLowerInvariant();
        bool IsStart(string word) => word.StartsWith(low, StringComparison.Ordinal) && low.Length > 1;
        if (IsStart("claude") || IsStart("codex") || IsStart("chatgpt") || low.StartsWith("claude ", StringComparison.Ordinal))
            rows.Children.Add(Ui.Spaced(Ui.Text("Claude Code and ChatGPT Codex need nothing here. They appear on the widget once you have used them on this PC.", 12, "Ink2", wrap: true), 6));
        var hits = KindInfo.All.Where(k => k.Kind != LinkKind.Counter && k.Matches(typed)).OrderByDescending(k => k.Title.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase)).ToList();
        foreach (var k in hits) Row(k);
        if (hits.Any(k => k.Title.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase))) return;

        // Apps that share nothing can still be counted by hand.
        var counter = KindInfo.Of(LinkKind.Counter);
        string? known = counter.Words.Split(' ').FirstOrDefault(w => w.StartsWith(low, StringComparison.Ordinal));
        string name = known is not null ? CultureInfo.CurrentCulture.TextInfo.ToTitleCase(known) : char.ToUpper(typed[0], CultureInfo.CurrentCulture) + typed[1..];
        if (hits.Count > 0) Head("Or count it yourself");
        else rows.Children.Add(Ui.Spaced(Ui.Text($"The widget can\u2019t read {name} by itself. You can count your messages by hand.", 12, "Ink2", wrap: true), 6));
        Row(counter, name, "Tap + on the widget for each message you send");
    }

    private static Button Choice(string title, string about, string needs, Action click)
    {
        var open = Ui.Icon("\uE76C", 10);
        open.Margin = new Thickness(8, 1, 0, 0);
        var right = Ui.Row(Ui.Text(needs, 12, "Ink2"), open);
        right.Margin = new Thickness(12, 0, 0, 0);
        return Ui.ListRow(Ui.Split(new StackPanel { Children = { Ui.Text(title, 13, bold: true), Ui.Spaced(Ui.Text(about, 12, "Ink2"), 1) } }, right), $"{title}. {about}", click);
    }

    private Button Mine(LinkConfig link)
    {
        var v = _hub.ViewOf(link);
        string about = v is null ? KindInfo.Of(link.Kind).Title : v.IsProblem ? v.Note ?? "Needs a look" : v.Big is not null ? $"{v.Big} {v.BigUnit}" : v.Limits.Count > 0 ? v.Limits[0].Detail ?? $"{v.Limits[0].Percent:0}% used" : v.Headline ?? "";
        return Choice(link.Name, about, v?.IsProblem == true ? "Fix" : "Change", () => Change(link));
    }

    // ---- one service ----

    private void Form(KindInfo k, string? name = null)
    {
        Start(name is null && k.Kind == LinkKind.Counter ? "Count messages yourself" : k.Kind == LinkKind.Feed ? "Add your own figures" : $"Add {name ?? k.Title}", List);
        Add(Ui.Text(k.Kind switch
        {
            LinkKind.Counter => $"{name ?? "Some apps"} {(name is null ? "don" : "doesn")}\u2019t tell other apps how much you have used. Tap + on the widget for each message you send, and it keeps track of the limit.",
            LinkKind.WisprFlow => "Shows how many words you dictated this week, read from the app on this PC. What you said is never read.",
            LinkKind.Feed => "Point to a JSON file, or to a web address that returns JSON, and the widget shows its figures.",
            _ => k.About + ".",
        }, 13, "Ink2", wrap: true), 2);

        var link = new LinkConfig { Kind = k.Kind };
        var title = Styled(new TextBox { Text = name ?? (k.Kind == LinkKind.Counter ? "" : k.DefaultName), MaxLength = 30 }, "Name on the widget");
        var limit = k.LimitLabel.Length > 0 ? Styled(new TextBox { Text = k.Kind == LinkKind.Counter ? "100" : "", MaxLength = 9 }, k.LimitLabel) : null;
        var keys = new List<(string Label, PasswordBox Box)>();
        TextBox? source = null;
        string period = "day", label = "Add to widget";

        if (k.NeedsKey)
        {
            var open = AtLeft(Ui.Button($"Open {new Uri(k.KeyPage!).Host.Replace("www.", "")}", false, () => Ui.Open(k.KeyPage!)));
            open.ToolTip = k.KeyPage;
            Step(1, k.KeyStep, Ui.Spaced(open, 8));
            var fields = new StackPanel();
            foreach (string part in k.KeyLabel.Split('|')) keys.Add(KeyBox(fields, part, 8));
            fields.Children.Add(Ui.Spaced(Ui.Text("It is encrypted on this PC and sent only to this service.", 12, "Ink2", wrap: true), 6));
            Step(2, keys.Count > 1 ? "Copy both parts and paste them here." : "Copy the key and paste it here.", fields);
        }
        else if (k.Kind == LinkKind.Higgsfield)
        {
            label = "Sign in with Higgsfield";
            Step(1, "Press the button below. Higgsfield\u2019s own sign-in page opens in your browser, so this app never sees your password.");
            Step(2, "Approve AI Usage Widget there, then come back. Higgsfield gives apps one kind of access, which could also create things. This app only reads your credits.");
        }
        else if (k.Kind == LinkKind.Counter)
        {
            Labelled(_body, "Which app?", title);
            Labelled(_body, "How many messages does it allow?", limit!);
            Labelled(_body, "That many every", Ui.Segments("period", Periods, period, p => period = p));
        }
        else if (k.Kind == LinkKind.Feed)
        {
            source = Styled(new TextBox(), "File path or web address");
            Labelled(_body, "File path or web address", source);
            Add(FeedHelp(source), 8);
            Labelled(_body, "Name on the widget", title);
        }

        if (k.NeedsKey || k.Kind == LinkKind.Higgsfield)
        {
            var more = new StackPanel { Visibility = Visibility.Collapsed };
            Labelled(more, "Name on the widget", title, 4);
            if (limit is not null) Labelled(more, k.LimitLabel + " (shows how much of it is used)", limit);
            Button toggle = null!;
            toggle = AtLeft(Ui.Button("More options", false, () => { more.Visibility = Visibility.Visible; toggle.Visibility = Visibility.Collapsed; }));
            (toggle.BorderThickness, toggle.Padding, toggle.Margin) = (new Thickness(0), new Thickness(8, 5, 8, 5), default);
            Add(toggle, 12);
            toggle.Margin = new Thickness(-8, 12, 0, 0);
            _body.Children.Add(more);
        }

        Place();
        Button add = null!;
        add = Ui.Button(label, true, async () =>
        {
            link.Name = title.Text.Trim();
            (link.Period, link.Source) = (period, source?.Text.Trim().Trim('"'));
            if (link.Name.Length == 0) { Say(k.Kind == LinkKind.Counter ? "Say which app it is." : "Give it a name."); title.Focus(); return; }
            if (keys.FirstOrDefault(x => x.Box.Password.Trim().Length == 0) is { Box: not null } missing) { Say($"Paste the {Lower(missing.Label)} first."); missing.Box.Focus(); return; }
            if (keys.Count > 0) link.Key = string.Join(":", keys.Select(x => x.Box.Password.Trim()));
            if (source is not null && link.Source!.Length == 0) { Say("Enter a file path or web address."); source.Focus(); return; }
            if (!TakeLimit(limit, link)) return;

            add.IsEnabled = false;
            string? wrong = k.Kind == LinkKind.Higgsfield ? await SignIn(link, add) : null;
            if (!add.IsLoaded) return; // the user moved on
            ProviderView? result = null;
            if (wrong is null)
            {
                add.Content = "Checking\u2026";
                result = await Links.Read(link);
                if (!add.IsLoaded) return;
                // A sign-in that worked is kept when only the reading failed. The widget says so and tries again by itself.
                if (result.IsProblem && (result.IsRefused || k.Kind != LinkKind.Higgsfield)) wrong = result.Note ?? "That didn\u2019t work.";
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
            Done(_hub.ViewOf(link) ?? result!);
        });
        add.IsDefault = true;
        Add(AtLeft(add), 16);
    }

    private static readonly (string, string)[] Periods = { ("5 hours", "5h"), ("Day", "day"), ("Week", "week"), ("Month", "month") };

    private static string Lower(string s) => s.StartsWith("API", StringComparison.Ordinal) ? s : char.ToLowerInvariant(s[0]) + s[1..];

    private bool TakeLimit(TextBox? box, LinkConfig link)
    {
        link.Limit = null;
        if (box is null || box.Text.Trim().Length == 0) return true;
        if (double.TryParse(box.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out double n) && n > 0) { link.Limit = n; return true; }
        Say("The limit must be a number above zero.");
        box.Focus();
        return false;
    }

    private FrameworkElement FeedHelp(TextBox source)
    {
        var example = Ui.Button("Make an example file", false, () =>
        {
            string path = Path.Combine(Paths.Data, "example-feed.json");
            Directory.CreateDirectory(Paths.Data);
            if (!File.Exists(path)) File.WriteAllText(path, ExampleFeed);
            source.Text = path;
        });
        var format = Ui.Button("What to put in it", false, () => Ui.Open(Setup.Page + "/blob/main/docs/usage-feed.md"));
        format.Margin = new Thickness(8, 0, 0, 0);
        return Ui.Row(example, format);
    }

    /// <summary>Waits for the approval in the browser. Returns what went wrong, or null.</summary>
    private async Task<string?> SignIn(LinkConfig link, Button button)
    {
        button.Content = "Waiting for your browser\u2026";
        Say("Approve it on the page that opened. This window carries on by itself when you are done.", false);
        using var wait = _signIn = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        try { link.Key = await Higgsfield.SignIn(wait.Token); }
        catch (Exception e) when (e is LinkException or System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or IOException
            or InvalidOperationException or KeyNotFoundException or System.ComponentModel.Win32Exception or System.Net.Sockets.SocketException)
        {
            return e is LinkException ? e.Message : e is OperationCanceledException ? "The sign-in took too long. Try again." : "Couldn\u2019t reach Higgsfield. Check your internet connection.";
        }
        finally { if (_signIn == wait) _signIn = null; }
        Activate();
        return null;
    }

    /// <summary>What was added, with its first figures.</summary>
    private async void Done(ProviderView v)
    {
        Start($"{v.Name} is on your widget", null);
        var card = new StackPanel();
        if (v.Big is not null)
        {
            var unit = Ui.Text(v.BigUnit ?? "", 13, "Ink2");
            unit.Margin = new Thickness(7, 7, 0, 0);
            card.Children.Add(Ui.Row(Ui.Text(v.Big, 24, bold: true), unit));
        }
        foreach (var l in v.Limits.Take(2)) card.Children.Add(Ui.Spaced(MainWindow.Meter(v, l, DateTimeOffset.Now), 6));
        if (v.Headline is not null) card.Children.Add(Ui.Spaced(Ui.Text(v.Headline, 12, "Ink2", wrap: true), 4));
        if (v.IsProblem) card.Children.Add(Ui.Text($"You are signed in, but the figures couldn\u2019t be read yet. {v.Note} The widget keeps trying.", 12, wrap: true));
        if (card.Children.Count > 0) Add(Ui.Box(card, new Thickness(14, 10, 14, 12), true), 12);
        Add(Ui.Text(v.Link?.Kind == LinkKind.Counter ? "Tap + on its card for each message you send." : $"It updates on its own. You find it on the {v.Tab switch { Tab.Credits => "Credits", Tab.Api => "API costs", _ => "Overview" }} tab.", 13, "Ink2", wrap: true), 12);
        var done = Ui.Button("Done", true, Close);
        done.IsDefault = true;
        var another = Ui.Button("Add another", false, () => { (_typed, _isMine) = ("", false); List(); });
        another.Margin = new Thickness(8, 0, 0, 0);
        Add(Ui.Row(done, another), 16);
        if (!ClosesItself) return;
        await Task.Delay(6000);
        if (done.IsLoaded) Close();
    }

    // ---- changing one ----

    public void Change(LinkConfig link)
    {
        var k = KindInfo.Of(link.Kind);
        _isMine = true;
        Start(link.Name, List);
        if (k.Title != link.Name) Add(Ui.Text(k.Title, 12, "Ink2"), 0);
        Place();
        var v = _hub.ViewOf(link);
        if (v?.IsProblem == true) Say(v.Note ?? "Something is wrong.");

        var title = Styled(new TextBox { Text = link.Name, MaxLength = 30 }, "Name on the widget");
        var limit = k.LimitLabel.Length > 0 ? Styled(new TextBox { Text = link.Limit?.ToString("0.##", CultureInfo.CurrentCulture) ?? "", MaxLength = 9 }, k.LimitLabel) : null;
        var keys = new List<(string Label, PasswordBox Box)>();
        string period = link.Period;
        TextBox? source = null;
        void Key()
        {
            if (!k.NeedsKey) return;
            foreach (string part in k.KeyLabel.Split('|')) keys.Add(KeyBox(_body, $"New {Lower(part)}", 12));
            var open = AtLeft(Ui.Button($"Open {new Uri(k.KeyPage!).Host.Replace("www.", "")}", false, () => Ui.Open(k.KeyPage!)));
            Add(Ui.Text(v?.IsRefused == true ? k.KeyStep : "Leave it empty to keep the key you have.", 12, "Ink2", wrap: true), 6);
            if (v?.IsRefused == true) Add(open, 8);
        }
        if (v?.IsRefused == true) Key(); // the one thing that needs doing comes first
        if (link.Kind == LinkKind.Higgsfield)
        {
            Button again = null!;
            again = AtLeft(Ui.Button("Sign in again", v?.IsRefused == true, async () =>
            {
                again.IsEnabled = false;
                var fresh = new LinkConfig { Kind = link.Kind, Name = link.Name };
                string? wrong = await SignIn(fresh, again);
                if (!again.IsLoaded) return;
                if (wrong is null)
                {
                    link.Key = fresh.Key;
                    await _hub.ChangeLink(link);
                    if (_hub.ViewOf(link) is { } now) { Done(now); return; }
                }
                Say(wrong ?? "That didn\u2019t work.");
                (again.IsEnabled, again.Content) = (true, "Sign in again");
            }));
            Add(again, 12);
        }
        if (link.Kind == LinkKind.Feed)
        {
            source = Styled(new TextBox { Text = link.Source ?? "" }, "File path or web address");
            Labelled(_body, "File path or web address", source);
            Add(FeedHelp(source), 8);
        }
        Labelled(_body, "Name on the widget", title);
        if (limit is not null) Labelled(_body, k.LimitLabel + (link.Kind == LinkKind.Counter ? "" : " (optional)"), limit);
        if (link.Kind == LinkKind.Counter) Labelled(_body, "That many every", Ui.Segments("period", Periods, period, p => period = p));
        if (v?.IsRefused != true) Key();

        Button save = null!;
        save = Ui.Button("Save", true, async () =>
        {
            string name = title.Text.Trim();
            if (name.Length == 0) { Say("Give it a name."); title.Focus(); return; }
            var next = new LinkConfig { Kind = link.Kind, Name = name, KeyProtected = link.KeyProtected, Period = period, Source = source?.Text.Trim().Trim('"') ?? link.Source, Taps = link.Taps.ToList() };
            if (!TakeLimit(limit, next)) return;
            bool hasKey = keys.Any(x => x.Box.Password.Trim().Length > 0);
            if (hasKey && keys.FirstOrDefault(x => x.Box.Password.Trim().Length == 0) is { Box: not null } missing) { Say($"Paste the {Lower(missing.Label)} too."); missing.Box.Focus(); return; }
            if (hasKey) next.Key = string.Join(":", keys.Select(x => x.Box.Password.Trim()));
            if (hasKey || next.Source != link.Source)
            {
                (save.IsEnabled, save.Content) = (false, "Checking\u2026");
                var result = await Links.Read(next);
                if (!save.IsLoaded) return;
                if (result.IsProblem)
                {
                    Say(result.Note ?? "That didn\u2019t work.");
                    (save.IsEnabled, save.Content) = (true, "Save");
                    return;
                }
            }
            link.TakeFrom(next);
            await _hub.ChangeLink(link);
            Close();
        });
        save.IsDefault = true;
        Button remove = null!;
        remove = Ui.Button("Remove", false, () =>
        {
            // The second click removes it: a sign-in or a count can't be brought back.
            if (remove.Content is "Remove") { remove.Content = "Remove for good"; return; }
            _hub.RemoveLink(link);
            List();
        });
        AutomationProperties.SetName(remove, "Remove " + link.Name);
        Add(Ui.Split(AtLeft(save), remove), 18);
    }
}
