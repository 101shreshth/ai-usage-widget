using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace AiUsage;

public sealed record Bucket(string Axis, string Title, double[] Values);

/// <summary>Stacked columns, one stack per hour or day, one color per LLM.</summary>
public sealed class ColumnChart : FrameworkElement
{
    private const double AxisHeight = 18, TopRoom = 16, Gap = 2;

    private IReadOnlyList<Bucket> _buckets = Array.Empty<Bucket>();
    private IReadOnlyList<string> _brushKeys = Array.Empty<string>();
    private int _hover = -1;

    /// <summary>The bucket under the mouse, or -1.</summary>
    public event Action<int>? Hovered;

    public ColumnChart() { Height = 112; Focusable = false; }

    public Func<double, string> Format { get; init; } = Fmt.Tokens;

    public void Set(IReadOnlyList<Bucket> buckets, IReadOnlyList<string> brushKeys)
    {
        (_buckets, _brushKeys) = (buckets, brushKeys);
        if (_hover >= buckets.Count) _hover = -1;
        InvalidateVisual();
    }

    private Brush B(string key) => (Brush)FindResource(key);

    private FormattedText Text(string s) => new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface((FontFamily)FindResource("Ui"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 11, B("Ink2"),
        VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, plot = h - AxisHeight, room = plot - TopRoom;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // so the whole area takes the mouse
        if (_buckets.Count == 0) return;

        double max = _buckets.Max(b => b.Values.Sum());
        double slot = w / _buckets.Count, bar = Math.Min(24, Math.Max(3, slot - Math.Max(2, slot * 0.28)));

        var grid = new Pen(B("Line"), 1);
        if (max > 0)
        {
            dc.DrawLine(grid, new Point(0, TopRoom + .5), new Point(w, TopRoom + .5));
            dc.DrawText(Text(Format(max)), new Point(0, 0));
        }

        int every = Math.Max(1, (int)Math.Ceiling(_buckets.Count / 7.0));
        for (int i = 0; i < _buckets.Count; i++)
        {
            var b = _buckets[i];
            double x = i * slot + (slot - bar) / 2, y = plot;
            if (i == _hover) dc.DrawRoundedRectangle(B("Hover"), null, new Rect(i * slot, TopRoom, slot, room), 4, 4);

            int top = max > 0 ? Array.FindLastIndex(b.Values, v => v / max * room >= 1) : -1;
            for (int s = 0; s <= top; s++)
            {
                double height = b.Values[s] / max * room;
                if (height < 1) continue;
                var r = new Rect(x, y - height, bar, height);
                y -= height;
                if (s != top) dc.DrawRectangle(B(_brushKeys[s]), null, new Rect(r.X, r.Y + Math.Min(Gap, r.Height / 2), r.Width, r.Height - Math.Min(Gap, r.Height / 2)));
                else dc.DrawGeometry(B(_brushKeys[s]), null, RoundedTop(r, Math.Min(4, Math.Min(r.Height, r.Width / 2))));
            }

            if (i % every == 0 && b.Axis.Length > 0)
            {
                var t = Text(b.Axis);
                dc.DrawText(t, new Point(Math.Clamp(i * slot + slot / 2 - t.Width / 2, 0, w - t.Width), plot + 3));
            }
        }
        dc.DrawLine(new Pen(B("Axis"), 1), new Point(0, plot + .5), new Point(w, plot + .5));
    }

    private static Geometry RoundedTop(Rect r, double c)
    {
        var g = new StreamGeometry();
        using (var o = g.Open())
        {
            o.BeginFigure(r.BottomLeft, true, true);
            o.LineTo(new Point(r.Left, r.Top + c), true, false);
            o.ArcTo(new Point(r.Left + c, r.Top), new Size(c, c), 0, false, SweepDirection.Clockwise, true, false);
            o.LineTo(new Point(r.Right - c, r.Top), true, false);
            o.ArcTo(new Point(r.Right, r.Top + c), new Size(c, c), 0, false, SweepDirection.Clockwise, true, false);
            o.LineTo(r.BottomRight, true, false);
        }
        g.Freeze();
        return g;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_buckets.Count == 0) return;
        SetHover(Math.Clamp((int)(e.GetPosition(this).X / (ActualWidth / _buckets.Count)), 0, _buckets.Count - 1));
    }

    protected override void OnMouseLeave(MouseEventArgs e) => SetHover(-1);

    private void SetHover(int i)
    {
        if (i == _hover) return;
        _hover = i;
        InvalidateVisual();
        Hovered?.Invoke(i);
    }
}
