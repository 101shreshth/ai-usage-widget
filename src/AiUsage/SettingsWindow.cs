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

    public SettingsWindow(Settings settings, bool isHelp)
    {
        _settings = settings;
        Ui.Frame(this, "Settings and help", 460);
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"));
        Content = Ui.Shell(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 60) / Ui.Zoom });
        MouseLeftButtonDown += (_, a) => { if (a.ButtonState == MouseButtonState.Pressed) DragMove(); };
        KeyDown += (_, a) => { if (a.Key == Key.Escape) Close(); };
        Show(isHelp);
    }

    public void Snapshot(string path) => Ui.SavePicture(this, path);

    public void Show(bool isHelp)
    {
        _body.Children.Clear();
        _body.Children.Add(Ui.Split(Ui.Text("Settings and help", 16, bold: true), Ui.IconButton("\uE8BB", "Close", Close), new Thickness(0, 0, -8, 0)));
        Add(Ui.Segments("page", new[] { ("Settings", ""), ("Help", "help") }, isHelp ? "help" : "", p => Show(p.Length > 0)), 10);
        if (isHelp) Help();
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
        Answer("Who can see my usage?", "It stays on this PC. Keys are encrypted for your Windows account, and each one goes only to the service it belongs to.");
        var guide = Ui.Button("Open the full guide", false, () => Ui.Open(Setup.Page + "#readme"));
        var report = Ui.Button("Report a problem", false, () => Ui.Open(Setup.Page + "/issues"));
        report.Margin = new Thickness(8, 0, 0, 0);
        Add(Ui.Row(guide, report), 18);
    }
}
