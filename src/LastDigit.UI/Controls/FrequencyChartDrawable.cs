using LastDigit.Core;
using LastDigit.Presentation;

namespace LastDigit.UI.Controls;

/// <summary>
/// Draws the Frequency History: one line per digit across the last 24 hours (local time on the x axis, Digit Frequency
/// on the y axis). Emphasis, not ten hues: every digit is a thin grey context line and the Selected Digit is the accent
/// line on top. A dashed line marks the fair 10%. While the pointer hovers, a crosshair picks the nearest minute and a
/// tooltip lists all ten frequencies at that minute.
/// </summary>
internal sealed class FrequencyChartDrawable : IDrawable
{
    private const float LeftAxis = 46f;
    private const float RightPad = 14f;
    private const float TopPad = 10f;
    private const float BottomAxis = 24f;
    private const float FontSize = 11f;

    private static readonly Color ContextLine = Palette.Muted.WithAlpha(0.38f);
    private static readonly Color Grid = Palette.Baseline.WithAlpha(0.55f);

    public FrequencyHistoryViewModel? Model { get; set; }

    /// <summary>Pointer position while hovering, in the view's units; null when the pointer is away.</summary>
    public PointF? Hover { get; set; }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        canvas.FillColor = Palette.Background;
        canvas.FillRectangle(dirtyRect);

        if (Model?.History?.Points is not { Count: > 0 } points)
            return;

        var plot = new RectF(LeftAxis, TopPad, dirtyRect.Width - LeftAxis - RightPad, dirtyRect.Height - TopPad - BottomAxis);
        if (plot.Width < 40 || plot.Height < 40)
            return;

        // x: the 24 hours up to the newest minute. y: the data's range, always including 10%, on a "nice" step.
        var xMax = points[^1].Minute;
        var xMin = xMax - FrequencyHistory.DefaultSpan;
        var (yMin, yMax, yStep) = YScale(points);
        float X(DateTimeOffset t) => plot.Left + (float)((t - xMin) / (xMax - xMin)) * plot.Width;
        float Y(double pct) => plot.Bottom - (float)((pct - yMin) / (yMax - yMin)) * plot.Height;

        canvas.Antialias = true;
        canvas.FontSize = FontSize;
        DrawYAxis(canvas, plot, yMin, yMax, yStep, Y);
        DrawXAxis(canvas, plot, xMin, xMax, X);

        // Fair share: 10%.
        canvas.StrokeColor = Palette.Muted;
        canvas.StrokeSize = 1f;
        canvas.StrokeDashPattern = [4f, 4f];
        canvas.DrawLine(plot.Left, Y(10), plot.Right, Y(10));
        canvas.StrokeDashPattern = null;

        // Context lines first, the Selected Digit last so it sits on top.
        canvas.SaveState();
        canvas.ClipRectangle(plot);
        var selected = Model.SelectedDigit;
        canvas.StrokeLineJoin = LineJoin.Round;
        for (var digit = 0; digit < 10; digit++)
        {
            if (digit != selected)
                DrawLine(canvas, points, digit, X, Y, ContextLine, 1f);
        }
        DrawLine(canvas, points, selected, X, Y, Palette.Accent, 2f);
        canvas.RestoreState();

        if (Hover is { } hover && plot.Contains(hover))
            DrawHover(canvas, plot, points, hover, selected, X, Y);
    }

    private static void DrawLine(ICanvas canvas, IReadOnlyList<FrequencyPoint> points, int digit,
        Func<DateTimeOffset, float> x, Func<double, float> y, Color color, float width)
    {
        var path = new PathF();
        path.MoveTo(x(points[0].Minute), y(points[0].Percentages[digit]));
        for (var i = 1; i < points.Count; i++)
        {
            // A minute with no ticks (e.g. an outage) breaks the line instead of bridging the gap.
            if (points[i].Minute - points[i - 1].Minute > TimeSpan.FromMinutes(1))
                path.MoveTo(x(points[i].Minute), y(points[i].Percentages[digit]));
            else
                path.LineTo(x(points[i].Minute), y(points[i].Percentages[digit]));
        }
        canvas.StrokeColor = color;
        canvas.StrokeSize = width;
        canvas.DrawPath(path);
    }

    private static void DrawYAxis(ICanvas canvas, RectF plot, double min, double max, double step, Func<double, float> y)
    {
        canvas.FontColor = Palette.Muted;
        canvas.StrokeSize = 1f;
        for (var value = min; value <= max + step / 1000; value += step)
        {
            var at = y(value);
            canvas.StrokeColor = Grid;
            canvas.DrawLine(plot.Left, at, plot.Right, at);
            canvas.DrawString(FormatPercent(value, step), 0, at - 8, LeftAxis - 6, 16, HorizontalAlignment.Right, VerticalAlignment.Center);
        }
    }

    private static void DrawXAxis(ICanvas canvas, RectF plot, DateTimeOffset min, DateTimeOffset max, Func<DateTimeOffset, float> x)
    {
        // A label every 1, 2, 3, 4, 6 or 12 hours, whichever keeps them at least ~56 units apart.
        var pixelsPerHour = plot.Width / 24f;
        var every = new[] { 1, 2, 3, 4, 6, 12 }.FirstOrDefault(h => h * pixelsPerHour >= 56f, 12);

        var local = min.ToLocalTime();
        var hour = new DateTimeOffset(local.Year, local.Month, local.Day, local.Hour, 0, 0, local.Offset).AddHours(1);
        canvas.FontColor = Palette.Muted;
        canvas.StrokeSize = 1f;
        for (; hour <= max; hour = hour.AddHours(1))
        {
            if (hour.Hour % every != 0)
                continue;
            var at = x(hour);
            canvas.StrokeColor = Grid;
            canvas.DrawLine(at, plot.Top, at, plot.Bottom);
            canvas.DrawString(hour.ToString("HH:mm"), at - 30, plot.Bottom + 4, 60, 16, HorizontalAlignment.Center, VerticalAlignment.Top);
        }
    }

    private static void DrawHover(ICanvas canvas, RectF plot, IReadOnlyList<FrequencyPoint> points, PointF hover, int selected,
        Func<DateTimeOffset, float> x, Func<double, float> y)
    {
        var point = Nearest(points, hover.X, x);
        var at = x(point.Minute);

        canvas.StrokeColor = Palette.Foreground.WithAlpha(0.5f);
        canvas.StrokeSize = 1f;
        canvas.DrawLine(at, plot.Top, at, plot.Bottom);

        // Marker on the Selected Digit's line, with a ring of the background so it stands off the line.
        var markerY = y(point.Percentages[selected]);
        canvas.FillColor = Palette.Background;
        canvas.FillCircle(at, markerY, 6f);
        canvas.FillColor = Palette.Accent;
        canvas.FillCircle(at, markerY, 4f);

        // Tooltip: the minute, then the ten frequencies (digit order; the Selected Digit marked by its swatch and bold).
        const float rowHeight = 16f, width = 104f, pad = 8f;
        var height = pad * 2 + rowHeight * 11;
        var left = at + 12 + width > plot.Right ? at - 12 - width : at + 12;
        var top = Math.Clamp(hover.Y - height / 2, plot.Top, Math.Max(plot.Top, plot.Bottom - height));

        canvas.FillColor = Palette.CellBackground;
        canvas.FillRoundedRectangle(left, top, width, height, 4f);
        canvas.StrokeColor = Palette.Baseline;
        canvas.DrawRoundedRectangle(left, top, width, height, 4f);

        canvas.FontColor = Palette.Foreground;
        canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
        canvas.DrawString(point.Minute.ToLocalTime().ToString("ddd HH:mm"), left + pad, top + pad, width - 2 * pad, rowHeight,
            HorizontalAlignment.Left, VerticalAlignment.Center);
        for (var digit = 0; digit < 10; digit++)
        {
            var rowTop = top + pad + rowHeight * (digit + 1);
            canvas.FillColor = digit == selected ? Palette.Accent : Palette.Muted;
            canvas.FillRoundedRectangle(left + pad, rowTop + 5, 10, 6, 1f);
            canvas.Font = digit == selected ? Microsoft.Maui.Graphics.Font.DefaultBold : Microsoft.Maui.Graphics.Font.Default;
            canvas.DrawString(digit.ToString(System.Globalization.CultureInfo.InvariantCulture), left + pad + 16, rowTop, 20, rowHeight,
                HorizontalAlignment.Left, VerticalAlignment.Center);
            canvas.DrawString($"{point.Percentages[digit]:0.0}%", left + pad + 30, rowTop, width - 2 * pad - 30, rowHeight,
                HorizontalAlignment.Right, VerticalAlignment.Center);
        }
        canvas.Font = Microsoft.Maui.Graphics.Font.Default;
    }

    /// <summary>The point whose minute is closest to <paramref name="hoverX"/>.</summary>
    private static FrequencyPoint Nearest(IReadOnlyList<FrequencyPoint> points, float hoverX, Func<DateTimeOffset, float> x)
    {
        int lo = 0, hi = points.Count - 1;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (x(points[mid].Minute) < hoverX) lo = mid + 1;
            else hi = mid;
        }
        return lo > 0 && hoverX - x(points[lo - 1].Minute) < x(points[lo].Minute) - hoverX ? points[lo - 1] : points[lo];
    }

    /// <summary>Range of all digits' frequencies, widened to include 10% and rounded out to a nice step (≈5 gridlines).</summary>
    private static (double Min, double Max, double Step) YScale(IReadOnlyList<FrequencyPoint> points)
    {
        double min = 10, max = 10;
        foreach (var point in points)
        {
            foreach (var pct in point.Percentages)
            {
                if (pct < min) min = pct;
                if (pct > max) max = pct;
            }
        }

        var step = new[] { 0.5, 1, 2, 2.5, 5, 10, 20, 25 }.FirstOrDefault(s => (max - min) / s <= 6, 25);
        var lo = Math.Max(0, Math.Floor(min / step) * step);
        var hi = Math.Min(100, Math.Ceiling(max / step) * step);
        if (hi - lo < step)
            hi = lo + step;
        return (lo, hi, step);
    }

    private static string FormatPercent(double value, double step) =>
        (step < 1 ? value.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) : value.ToString("0", System.Globalization.CultureInfo.CurrentCulture)) + "%";
}
