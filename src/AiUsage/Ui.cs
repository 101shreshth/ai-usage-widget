using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace AiUsage;

/// <summary>Small building blocks shared by the widget and the link window.</summary>
public static class Ui
{
    public static TextBlock Text(string s, double size = 12, string ink = "Ink", bool bold = false, bool wrap = false)
    {
        var t = new TextBlock
        {
            Text = s, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, ink);
        return t;
    }

    public static TextBlock Icon(string glyph, double size = 12, string ink = "Ink2")
    {
        var t = Text(glyph, size, ink);
        t.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
        return t;
    }

    public static FrameworkElement Dot(int slot)
    {
        var e = new Ellipse { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 7, 0) };
        e.SetResourceReference(Shape.FillProperty, "S" + slot);
        return e;
    }

    /// <summary>An empty circle, for a step that has not started.</summary>
    public static FrameworkElement Ring()
    {
        var e = new Ellipse { Width = 9, Height = 9, StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center };
        e.SetResourceReference(Shape.StrokeProperty, "Axis");
        return e;
    }

    public static Button IconButton(string glyph, string name, Action click)
    {
        var b = new Button { Content = glyph, ToolTip = name, Tag = name, Style = (Style)Application.Current.FindResource("IconButton") };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    public static Button Button(string text, bool primary, Action click)
    {
        var b = new Button { Content = text, FontSize = 13, Style = (Style)Application.Current.FindResource(primary ? "PrimaryButton" : "TextButton") };
        b.Click += (_, _) => click();
        return b;
    }

    public static CheckBox Check(string text, bool isOn) => new() { Content = Text(text, 13), IsChecked = isOn, Style = (Style)Application.Current.FindResource("Check") };

    /// <summary>Opens a web page in the user's browser.</summary>
    public static void Open(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { } // no browser is set
    }

    /// <summary>A row of choices where one is picked.</summary>
    public static Border Segments(string group, (string Label, string Value)[] items, string current, Action<string> pick)
    {
        var row = new UniformGrid { Rows = 1 };
        foreach (var (label, value) in items)
        {
            var r = new RadioButton { Content = label, GroupName = group, Tag = group + value, IsChecked = value == current, Style = (Style)Application.Current.FindResource("Segment") };
            r.Checked += (_, _) => pick(value);
            row.Children.Add(r);
        }
        var box = new Border { Child = row, CornerRadius = new CornerRadius(7), Padding = new Thickness(2) };
        box.SetResourceReference(Border.BackgroundProperty, "Track");
        return box;
    }

    /// <summary>Left part takes the room, right part keeps its size.</summary>
    public static Grid Split(UIElement left, UIElement right, Thickness margin = default)
    {
        var g = new Grid { Margin = margin };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(right, 1);
        g.Children.Add(left);
        g.Children.Add(right);
        return g;
    }

    public static StackPanel Row(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    /// <summary>The rounded panel with a soft shadow that both windows sit in.</summary>
    public static Grid Shell(UIElement content)
    {
        var shadow = new Border { CornerRadius = new CornerRadius(14), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.32 } };
        shadow.SetResourceReference(Border.BackgroundProperty, "Surface");
        var panel = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Child = content };
        panel.SetResourceReference(Border.BackgroundProperty, "Surface");
        panel.SetResourceReference(Border.BorderBrushProperty, "Line");
        return new Grid { Margin = new Thickness(12), Children = { shadow, panel } };
    }

    public static void Frame(Window w, string title, double width)
    {
        w.Title = title;
        w.Width = width;
        w.WindowStyle = WindowStyle.None;
        w.AllowsTransparency = true;
        w.Background = Brushes.Transparent;
        w.ResizeMode = ResizeMode.NoResize;
        w.SizeToContent = SizeToContent.Height;
        w.UseLayoutRounding = true;
        w.SetResourceReference(Control.FontFamilyProperty, "Ui");
        Typography.SetNumeralAlignment(w, FontNumeralAlignment.Tabular);
    }

    public static void SavePicture(Window w, string path)
    {
        (w.Left, w.Top, w.ShowInTaskbar, w.WindowStartupLocation) = (-12000, -12000, false, WindowStartupLocation.Manual);
        w.Show();
        w.UpdateLayout();
        const double scale = 2;
        var root = (FrameworkElement)w.Content;
        var size = new Size(w.ActualWidth, w.ActualHeight);
        var bmp = new RenderTargetBitmap((int)(size.Width * scale), (int)(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        png.Save(f);
        w.Close();
    }
}
