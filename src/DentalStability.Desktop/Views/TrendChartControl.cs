using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using DentalStability.Desktop.ViewModels;
using DentalStability.Domain;

namespace DentalStability.Desktop.Views;

/// <summary>
/// Minimal hand-drawn line chart (no third-party chart library): X = measurement
/// time, Y = numeric value, orientation rendered with distinct marker colors.
/// </summary>
public sealed class TrendChartControl : FrameworkElement
{
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IEnumerable), typeof(TrendChartControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(TrendChartControl),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty YFormatProperty = DependencyProperty.Register(
        nameof(YFormat), typeof(string), typeof(TrendChartControl),
        new FrameworkPropertyMetadata("F1", FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string YFormat
    {
        get => (string)GetValue(YFormatProperty);
        set => SetValue(YFormatProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth, h = ActualHeight;
        if (w < 50 || h < 50)
        {
            dc.DrawText(new FormattedText("(窗口太小)", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"), 11, Brushes.Gray, 1.0), new Point(8, 8));
            return;
        }

        const double left = 56, right = 14, top = 30, bottom = 30;
        double plotW = w - left - right, plotH = h - top - bottom;

        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0xC9, 0xD2, 0xDC)), 1);
        var axis = new Pen(new SolidColorBrush(Color.FromRgb(0x9A, 0xA5, 0xB1)), 1);

        dc.DrawRectangle(Brushes.White, pen, new Rect(0, 0, w, h));
        dc.DrawText(new FormattedText(Title, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Microsoft YaHei UI"), 13, Brushes.Black, 1.0), new Point(12, 6));

        var points = (ItemsSource as IEnumerable ?? Enumerable.Empty<object>())
            .OfType<ChartPoint>()
            .OrderBy(p => p.Time)
            .ToList();
        if (points.Count == 0)
        {
            dc.DrawText(new FormattedText("暂无数据", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"), 12, Brushes.Gray, 1.0), new Point(left + 8, top + 8));
            return;
        }

        double minV = points.Min(p => p.Value), maxV = points.Max(p => p.Value);
        if (Math.Abs(maxV - minV) < 1e-9) { maxV = minV + 1; }
        double pad = (maxV - minV) * 0.1;
        minV -= pad; maxV += pad;

        DateTime t0 = points[0].Time, t1 = points[^1].Time;
        if (t1 <= t0) t1 = t0.AddMinutes(1);
        double spanTicks = (t1 - t0).Ticks;

        double X(ChartPoint p) => left + (p.Time - t0).Ticks / spanTicks * plotW;
        double Y(double v) => top + (maxV - v) / (maxV - minV) * plotH;

        // axes + grid
        for (int i = 0; i <= 4; i++)
        {
            double vy = top + plotH * i / 4;
            dc.DrawLine(pen, new Point(left, vy), new Point(w - right, vy));
            double val = maxV - (maxV - minV) * i / 4;
            dc.DrawText(new FormattedText(val.ToString(YFormat), CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 10, Brushes.Gray, 1.0),
                new Point(4, vy - 7));
        }
        dc.DrawLine(axis, new Point(left, top), new Point(left, top + plotH));
        dc.DrawLine(axis, new Point(left, top + plotH), new Point(w - right, top + plotH));
        dc.DrawText(new FormattedText(t0.ToString("MM-dd"), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Microsoft YaHei UI"), 10, Brushes.Gray, 1.0), new Point(left, h - 22));
        var lastLabel = new FormattedText(t1.ToString("MM-dd"), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Microsoft YaHei UI"), 10, Brushes.Gray, 1.0);
        dc.DrawText(lastLabel, new Point(w - right - lastLabel.Width, h - 22));

        // series per orientation
        foreach (var group in points.GroupBy(p => p.Orientation))
        {
            var color = group.Key switch
            {
                MeasurementOrientation.BuccalLingual => Color.FromRgb(0x25, 0x63, 0xEB),
                MeasurementOrientation.MesialDistal => Color.FromRgb(0x05, 0x96, 0x69),
                _ => Color.FromRgb(0x6B, 0x72, 0x80),
            };
            var seriesPen = new Pen(new SolidColorBrush(color), 2);
            var list = group.ToList();

            Point? prev = null;
            foreach (var p in list)
            {
                var pt = new Point(X(p), Y(p.Value));
                dc.DrawEllipse(new SolidColorBrush(color), null, pt, 3, 3);
                if (prev.HasValue)
                    dc.DrawLine(seriesPen, prev.Value, pt);
                prev = pt;
            }
            if (list.Count == 1)
            {
                var p = list[0];
                dc.DrawText(new FormattedText($"{p.Value.ToString(YFormat)}", CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 10, new SolidColorBrush(color), 1.0),
                    new Point(X(p) + 6, Y(p.Value) - 14));
            }
        }
    }
}
