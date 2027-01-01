using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace AiUsage;

/// <summary>Everything that can be chosen, with what it does, and short answers to what people ask first.</summary>
public sealed class SettingsWindow : Window
{
    private readonly Settings _settings;
    private readonly StackPanel _body = new() { Margin = new Thickness(20, 14, 20, 20) };
    private static App App => (App)Application.Current;

    public SettingsWindow(Settings settings, string page)
    {
        _settings = settings;
        Ui.Frame(this, "Settings and help", 460);
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"));
        Content = Ui.Shell(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 60) / Ui.Zoom });
        MouseLeftButtonDown += (_, a) => { if (a.ButtonState == MouseButtonState.Pressed) DragMove(); };
        KeyDown += (_, a) => { if (a.Key == Key.Escape) Close(); };
        Show(page);
    }

    public void Snapshot(string path) => Ui.SavePicture(this, path);

    /// <summary>"" for the settings, "phone", or "help".</summary>
    public void Show(string page)
    {
        _body.Children.Clear();
        _body.Children.Add(Ui.Split(Ui.Text("Settings and help", 16, bold: true), Ui.IconButton("\uE8BB", "Close", Close), new Thickness(0, 0, -8, 0)));
        Add(Ui.Segments("page", new[] { ("Settings", ""), ("Phone", "phone"), ("Help", "help") }, page, Show), 10);
        if (page == "help") Help();
        else if (page == "phone") OnPhone();
        else Choices();
    }

    private T Add<T>(T part, double top) where T : FrameworkElement { _body.Children.Add(Ui.Spaced(part, top)); return part; }

    private void Choices()
    {
        void Pick(string label, string group, (string, string)[] items, string current, Action<string> pick)
        {
            var choice = Ui.Segments(group, items, current, pick);
            AutomationProperties.SetName(choice, label);
            Add(Ui.Split(Ui.Text(label, 13), choice), 14);
        }
        void Check(string label, string about, bool isOn, Action<bool> set)
        {
            var box = Ui.Check(label, isOn);
            AutomationProperties.SetName(box, label);
            AutomationProperties.SetHelpText(box, about);
            box.Checked += (_, _) => set(true); // and not Click, which screen readers and voice control skip
            box.Unchecked += (_, _) => set(false);
            Add(box, 14);
            _body.Children.Add(Ui.Spaced(Ui.Text(about, 12, "Ink2", wrap: true), 2, 27));
        }

        Pick("Colors", "look", new[] { ("Like Windows", ""), ("Light", "light"), ("Dark", "dark") }, _settings.Look ?? "", p => App.SetLook(p.Length == 0 ? null : p));
        Pick("Text size", "text", new[] { ("Normal", "1"), ("Large", "1.15"), ("Larger", "1.3") }, _settings.TextSize.ToString(CultureInfo.InvariantCulture), p =>
        {
            App.SetTextSize(double.Parse(p, CultureInfo.InvariantCulture));
            Ui.Zoomed((FrameworkElement)_body.Parent);
            Width = Math.Round(460 * Ui.Zoom);
        });
        Check("Tell me before something runs out", "A Windows message when a limit, credits or a budget is almost used up, and when it is ready again.", _settings.Alerts, on => { _settings.Alerts = on; _settings.Save(); });
        Check("Show what Claude and Codex are working on", "Current tasks and their steps, on the Overview tab.", _settings.ShowTasks, on => App.SetTasks(on));
        Check("Keep on top of other windows", "When this is off, the widget sits on the desktop and open windows cover it.", _settings.OnTop, on => App.SetOnTop(on));
        Check("Start with Windows", "Opens the widget when you sign in to this PC.", AutoStart.IsOn, on => AutoStart.IsOn = on);
        if (Setup.IsPackaged) Check("Update by itself", "Looks for a new version on GitHub once a day.", _settings.AutoUpdate, on => { _settings.AutoUpdate = on; _settings.Save(); });

        var row = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
        void Act(string text, Action click) { var b = Ui.Button(text, false, click); b.Margin = new Thickness(0, 0, 8, 8); row.Children.Add(b); }
        if (Setup.IsPackaged) Act("Check for updates", App.LookForUpdate);
        Act("Reset size and place", App.ResetPlace);
        Act("Exit AI Usage", App.Quit);
        _body.Children.Add(row);
        Add(Ui.Text($"Version {Setup.Version}", 12, "Ink2"), 4);
    }

    private void OnPhone()
    {
        string? key = Secret.Read(_settings.PhoneKey);
        void Say(string text, double top, string ink = "Ink2") => Add(Ui.Text(text, 13, ink, wrap: true), top);
        Button Turn(string label, bool isOn)
        {
            Button b = null!;
            b = Ui.Button(label, isOn, async () =>
            {
                b.IsEnabled = false;
                await App.SetPhone(isOn);
                if (IsLoaded) Show("phone");
            });
            b.HorizontalAlignment = HorizontalAlignment.Left;
            return b;
        }

        Add(Ui.Text("See your figures on your phone", 14, bold: true), 16);
        if (key is null)
        {
            Say("Scan a code with your phone, and everything in this widget is there too, live: the task in progress and its steps, limits, tokens, credits and costs. It needs no account. Android also gets a real widget, and the task on the lock screen. An iPhone gets a page for its home screen, which can notify you.", 4);
            Say("On your Wi-Fi the Android app talks straight to this PC. Elsewhere, and on iPhone, your figures are encrypted on this PC and sent through ntfy.sh, a free message service, and notifications for an iPhone through Apple. Only a phone that has scanned the code can read them.", 8);
            Add(Turn("Show on my phone", true), 14);
            return;
        }
        Say("Point your phone\u2019s camera at the code and open the link. That page does the rest.", 6, "Ink");
        var code = new Image { Source = Picture(QrCode.Of(Phone.Address(key))), Width = 190, Height = 190, Stretch = System.Windows.Media.Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(code, "QR code for your phone");
        Add(code, 10);
        var state = Add(Ui.Text(Now(), 13, "Ink", wrap: true), 12);
        var look = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        look.Tick += (_, _) => { if (state.IsLoaded) state.Text = Now(); else look.Stop(); };
        state.Loaded += (_, _) => look.Start();
        var may = Ui.Check("Let the phone change things too", !_settings.PhoneOnlyLooks);
        AutomationProperties.SetName(may, "Let the phone change things too");
        void Set(bool isOnlyLooking) { _settings.PhoneOnlyLooks = isOnlyLooking; _settings.Save(); App.TellPhone(); }
        may.Checked += (_, _) => Set(false);
        may.Unchecked += (_, _) => Set(true);
        Add(may, 14);
        _body.Children.Add(Ui.Spaced(Ui.Text("Count messages, switch alerts and tasks, and add, change or remove services.", 12, "Ink2", wrap: true), 2, 27));
        Say(_settings.PhoneOnlyLooks ? "Anyone who scans this code can see your figures, so don\u2019t share a picture of it." : "Anyone who scans this code can see your figures and do the same, so don\u2019t share a picture of it.", 12);
        Add(Turn("Turn off", false), 14);
        Say("Turning it off clears your phone. Turning it on again makes a new code.", 6);
    }

    /// <summary>How the figures get to the phone at the moment.</summary>
    private static string Now()
    {
        var on = App.PhonesOnLine();
        if (on.Count > 0) return $"Connected: {string.Join(" and ", on)}, straight over your Wi-Fi.";
        if (Phone.Failed) return "Couldn\u2019t reach ntfy.sh. It tries again in a few minutes.";
        return Phone.SentAt is { } at ? $"Last sent {Fmt.At(at, DateTimeOffset.Now)}. Steps follow as they happen and other figures about every 10 minutes, while this PC is on." : "The figures are sent in a moment.";
    }

    /// <summary>Always dark on white, with the white edge that scanners need.</summary>
    private static System.Windows.Media.DrawingImage Picture(bool[,] code)
    {
        int size = code.GetLength(0);
        var squares = new System.Windows.Media.GeometryGroup();
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (code[x, y]) squares.Children.Add(new System.Windows.Media.RectangleGeometry(new Rect(x + 4, y + 4, 1, 1)));
        var drawing = new System.Windows.Media.DrawingGroup();
        drawing.Children.Add(new System.Windows.Media.GeometryDrawing(System.Windows.Media.Brushes.White, null, new System.Windows.Media.RectangleGeometry(new Rect(0, 0, size + 8, size + 8))));
        drawing.Children.Add(new System.Windows.Media.GeometryDrawing(System.Windows.Media.Brushes.Black, null, squares));
        var picture = new System.Windows.Media.DrawingImage(drawing);
        picture.Freeze();
        return picture;
    }

    private void Help()
    {
        void Answer(string question, string answer)
        {
            Add(Ui.Text(question, 13, bold: true, wrap: true), 14);
            Add(Ui.Text(answer, 13, "Ink2", wrap: true), 2);
        }

        var now = DateTimeOffset.Now;
        var sample = new LimitWindow { Label = "5-hour", Percent = 62, Length = TimeSpan.FromHours(5), ResetsAt = now.AddHours(1.5) };
        Add(Ui.Text("How to read a bar", 13, bold: true), 14);
        var meter = MainWindow.Meter(new ProviderView { Name = "Example", Slot = 0 }, sample, now);
        Add(Ui.Box(meter, new Thickness(14, 10, 14, 11), true), 6);
        Add(Ui.Text("The colored part is what you have used. The line shows how much of the time has passed. Here 62% is used and 70% of the time has passed, so it lasts. If the color is past the line, you\u2019re using it up early.", 13, "Ink2", wrap: true), 6);
        Answer("What are the 5-hour and weekly limits?", "Claude and ChatGPT plans allow a certain amount of use in five hours, and a certain amount in a week. When one is used up, you wait until it resets.");
        Answer("What are tokens?", "The pieces of text an AI reads and writes. 1,000 tokens are about 750 words. The Tokens tab shows how many Claude and Codex used.");
        Answer("What does \u201cat API prices\u201d mean?", "What the same use would cost if you paid for each token instead of having a plan. It is a comparison, not a bill.");
        Answer("Where did the widget go?", "It sits on the desktop, behind your open windows. Press the Windows key and D to see the desktop, or click the AI Usage icon next to the clock.");
        Answer("How do I move it or change its size?", "Drag it anywhere. Pull an edge or a corner to change its size: a larger widget shows more. Right-click it to hide or close it.");
        Answer("Who can see my usage?", "It stays on this PC, unless you turn on the Phone page here. Then your figures and the names and steps of your current tasks go to your phone, encrypted. Keys are encrypted for your Windows account, and each one goes only to the service it belongs to.");
        var guide = Ui.Button("Open the full guide", false, () => Ui.Open(Setup.Page + "#readme"));
        var report = Ui.Button("Report a problem", false, () => Ui.Open(Setup.Page + "/issues"));
        report.Margin = new Thickness(8, 0, 0, 0);
        Add(Ui.Row(guide, report), 18);
    }
}
