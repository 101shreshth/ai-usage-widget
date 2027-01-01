using System;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace AiUsage;

/// <summary>The one window shown when the download is opened, and the one shown by "Uninstall" in Windows.</summary>
public sealed class SetupWindow : Window
{
    private readonly StackPanel _body = new() { Margin = new Thickness(24, 20, 24, 24) };
    private readonly TextBlock _problem = Ui.Text("", 12, wrap: true);
    private bool _isBusy;

    /// <summary>The user wants to use it from where it is.</summary>
    public bool RunHere { get; private set; }

    public SetupWindow(bool uninstall)
    {
        Ui.Frame(this, uninstall ? "Remove AI Usage" : "Set up AI Usage", 440);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"));
        Content = Ui.Shell(_body);
        MouseLeftButtonDown += (_, a) => { if (a.ButtonState == MouseButtonState.Pressed) DragMove(); };
        KeyDown += (_, a) => { if (a.Key == Key.Escape) Close(); };
        Closing += (_, a) => a.Cancel = _isBusy;
        if (uninstall) Goodbye();
        else Welcome();
        _problem.Margin = new Thickness(0, 10, 0, 0);
        _problem.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_problem, AutomationLiveSetting.Assertive);
        _body.Children.Add(_problem);
    }

    public void Snapshot(string path) => Ui.SavePicture(this, path);

    private T Add<T>(T part, double top = 0) where T : FrameworkElement
    {
        part.Margin = new Thickness(0, top, 0, 0);
        _body.Children.Add(part);
        return part;
    }

    private void Head(string title, string text)
    {
        var icon = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/app.ico")), Width = 32, Height = 32, Margin = new Thickness(0, 0, 12, 0) };
        _body.Children.Add(Ui.Split(Ui.Row(icon, Ui.Text(title, 18, bold: true)), Ui.IconButton("\uE8BB", "Close", Close), new Thickness(0, 0, -8, 0)));
        Add(Ui.Text(text, 13, "Ink2", wrap: true), 10);
    }

    private void Welcome()
    {
        string? old = Setup.InstalledVersion;
        bool isSame = old == Setup.Version;
        Head("AI Usage", "Your Claude and Codex limits, AI credits and API costs, in one small widget on the desktop.");
        if (old is not null) Add(Ui.Text(isSame ? $"Version {old} is already installed." : $"You have version {old}. This is version {Setup.Version}. Your settings and links stay.", 13, wrap: true), 10);

        var icon = Add(Ui.Check("Put an icon on the desktop", old is null), 16);
        var auto = Add(Ui.Check("Open it when I sign in to Windows", old is null || AutoStart.IsOn), 8);
        Add(Ui.Text($"Installs only for you, in {Setup.Folder}. No administrator rights needed. It looks for a new version on GitHub once a day, which you can turn off in its settings.", 12, "Ink2", wrap: true), 14);

        var go = Ui.Button(old is null ? "Install" : isSame ? "Install again" : "Update", true, () => { });
        go.Click += async (_, _) =>
        {
            bool wantsIcon = icon.IsChecked == true, wantsAuto = auto.IsChecked == true;
            await Work(go, "Installing…", () => { Setup.Install(wantsAuto, wantsIcon); Setup.StartInstalled(); });
        };
        go.IsDefault = true;
        var here = Ui.Button(isSame ? "Open the installed one" : "Run without installing", false, () =>
        {
            if (isSame) Setup.StartInstalled();
            else RunHere = true;
            Close();
        });
        here.Margin = new Thickness(8, 0, 0, 0);
        Add(Ui.Row(go, here), 18);
    }

    private void Goodbye()
    {
        Head("Remove AI Usage?", "This removes the widget, its icons and its start with Windows.");
        var data = Add(Ui.Check("Also delete my settings, links and history", false), 16);
        Add(Ui.Text("The usage-bridge plugin in Claude Code is separate. To remove it, run: claude plugin uninstall usage-bridge", 12, "Ink2", wrap: true), 14);
        var go = Ui.Button("Remove", true, () => { });
        go.Click += async (_, _) => { bool all = data.IsChecked == true; await Work(go, "Removing…", () => Setup.Uninstall(all)); };
        var no = Ui.Button("Keep it", false, Close);
        no.Margin = new Thickness(8, 0, 0, 0);
        no.IsCancel = true;
        Add(Ui.Row(go, no), 18);
    }

    private async Task Work(Button button, string during, Action work)
    {
        object label = button.Content;
        (button.IsEnabled, button.Content, _isBusy) = (false, during, true);
        try
        {
            await Task.Run(work);
            _isBusy = false;
            Close();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            (button.IsEnabled, button.Content, _isBusy) = (true, label, false);
            _problem.Text = "That didn't work: " + e.Message;
            _problem.Visibility = Visibility.Visible;
        }
    }
}
