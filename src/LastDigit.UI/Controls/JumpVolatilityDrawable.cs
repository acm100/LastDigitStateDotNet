using System.Globalization;
using LastDigit.Core;
using LastDigit.Presentation;

namespace LastDigit.UI.Controls;

/// <summary>
/// Draws the Jump Volatility over the Timeline Length's slots (oldest left, newest right): a zero line, the upward
/// average above it (warm) and the downward average below it (cool), as step lines because the values are whole
/// numbers. The newest values are written at the right end of each line. While the pointer hovers, a crosshair picks
/// the nearest tick and a tooltip shows its jump and both averages.
/// </summary>
internal sealed class JumpVolatilityDrawable : IDrawable
{
    private const float LeftAxis = 34f;
    private const float RightLabels = 44f;
    private const float TopPad = 12f;
    private const float BottomPad = 12f;
    private const float FontSize = 11f;

    private static readonly Color Grid = Palette.Baseline.WithAlpha(0.55f);

    public JumpVolatilityViewModel? Model { get; set; }

    /// <summary>Pointer position while hovering, in the view's units; null when the pointer is away.</summary>
    public PointF? Hover { get; set; }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        canvas.FillColor = Palette.Background;
        canvas.FillRectangle(dirtyRect);

        if (Model is not { } model)
            return;
        var plot = new RectF(LeftAxis, TopPad, dirtyRect.Width - LeftAxis - RightLabels, dirtyRect.Height - TopPad - BottomPad);
        if (plot.Width < 40 || plot.Height < 40)
            return;

        var length = model.Length;
        var slots = new (Tick Tick, JumpVolatilityPoint Point)?[length];
        var extent = 1;   // the y axis runs from −extent to +extent
        for (var s = 0; s < length; s++)
        {
            slots[s] = model.At(s);
            if (slots[s] is { } at)
                extent = Math.Max(extent, Math.Max(at.Point.Up, -at.Point.Down));
        }

        var slotWidth = plot.Width / length;
        float X(int slot) => plot.Left + (slot + 0.5f) * slotWidth;
        float Y(double value) => plot.Center.Y - (float)(value / extent) * plot.Height / 2;

        canvas.Antialias = true;
        canvas.FontSize = FontSize;
        DrawYAxis(canvas, plot, extent, Y);

        canvas.SaveState();
        canvas.ClipRectangle(new RectF(plot.Left, plot.Top - 2, plot.Width, plot.Height + 4));
        canvas.StrokeLineJoin = LineJoin.Miter;
        DrawStepLine(canvas, slots, p => p.Up, X, Y, slotWidth, Palette.Warm);
        DrawStepLine(canvas, slots, p => p.Down, X, Y, slotWidth, Palette.Cool);
        canvas.RestoreState();

        // Newest values at the right end, as "+2" / "−1".
        if (slots[^1] is { } newest)
        {
            canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
            canvas.FontSize = 14f;
            canvas.FontColor = Palette.Warm;
            canvas.DrawString(Signed(newest.Point.Up), plot.Right + 6, Y(newest.Point.Up) - 10, RightLabels - 6, 20,
                HorizontalAlignment.Left, VerticalAlignment.Center);
            canvas.FontColor = Palette.Cool;
            canvas.DrawString(Signed(newest.Point.Down), plot.Right + 6, Y(newest.Point.Down) - 10, RightLabels - 6, 20,
                HorizontalAlignment.Left, VerticalAlignment.Center);
            canvas.Font = Microsoft.Maui.Graphics.Font.Default;
            canvas.FontSize = FontSize;
        }

        if (Hover is { } hover && plot.Contains(hover))
            DrawHover(canvas, plot, slots, hover, slotWidth, X, Y);
    }

    /// <summary>Gridline and label at every whole number (every other one if they would crowd), the zero line strongest.</summary>
    private static void DrawYAxis(ICanvas canvas, RectF plot, int extent, Func<double, float> y)
    {
        var step = plot.Height / (2f * extent) >= 14f ? 1 : extent <= 6 ? 2 : 3;
        canvas.FontColor = Palette.Muted;
        for (var value = -extent; value <= extent; value++)
        {
            if (value % step != 0 && Math.Abs(value) != extent)
                continue;
            var at = y(value);
            canvas.StrokeColor = value == 0 ? Palette.Muted : Grid;
            canvas.StrokeSize = value == 0 ? 1.5f : 1f;
            canvas.DrawLine(plot.Left, at, plot.Right, at);
            canvas.DrawString(Signed(value), 0, at - 8, LeftAxis - 6, 16, HorizontalAlignment.Right, VerticalAlignment.Center);
        }
    }

    private static void DrawStepLine(ICanvas canvas, (Tick Tick, JumpVolatilityPoint Point)?[] slots,
        Func<JumpVolatilityPoint, int> value, Func<int, float> x, Func<double, float> y, float slotWidth, Color color)
    {
        var path = new PathF();
        var drawing = false;
        for (var s = 0; s < slots.Length; s++)
        {
            if (slots[s] is not { } at)
            {
                drawing = false;
                continue;
            }
            var left = x(s) - slotWidth / 2;
            var level = y(value(at.Point));
            if (!drawing)
                path.MoveTo(left, level);
            else
                path.LineTo(left, level);   // vertical riser from the previous level
            path.LineTo(left + slotWidth, level);
            drawing = true;
        }
        canvas.StrokeColor = color;
        canvas.StrokeSize = 1.5f;
        canvas.DrawPath(path);
    }

    private static void DrawHover(ICanvas canvas, RectF plot, (Tick Tick, JumpVolatilityPoint Point)?[] slots, PointF hover,
        float slotWidth, Func<int, float> x, Func<double, float> y)
    {
        var slot = Math.Clamp((int)((hover.X - plot.Left) / slotWidth), 0, slots.Length - 1);
        if (slots[slot] is not { } at)
            return;
        var cx = x(slot);

        canvas.StrokeColor = Palette.Foreground.WithAlpha(0.5f);
        canvas.StrokeSize = 1f;
        canvas.DrawLine(cx, plot.Top, cx, plot.Bottom);
        foreach (var (level, color) in new[] { (at.Point.Up, Palette.Warm), (at.Point.Down, Palette.Cool) })
        {
            canvas.FillColor = Palette.Background;
            canvas.FillCircle(cx, y(level), 5f);
            canvas.FillColor = color;
            canvas.FillCircle(cx, y(level), 3.5f);
        }

        // Tooltip: time, the digit change, then both averages.
        var digit = at.Tick.LastDigit;
        var rows = new (string Label, string Value, Color Color)[]
        {
            ("Digits", $"{digit - at.Point.Jump} → {digit}", Palette.Foreground),
            ("Jump", Signed(at.Point.Jump), Palette.Foreground),
            ("Avg. up", Signed(at.Point.Up), Palette.Warm),
            ("Avg. down", Signed(at.Point.Down), Palette.Cool),
        };
        const float rowHeight = 16f, width = 132f, pad = 8f;
        var height = pad * 2 + rowHeight * (rows.Length + 1);
        var left = cx + 12 + width > plot.Right ? cx - 12 - width : cx + 12;
        var top = Math.Clamp(hover.Y - height / 2, plot.Top, Math.Max(plot.Top, plot.Bottom - height));

        canvas.FillColor = Palette.CellBackground;
        canvas.FillRoundedRectangle(left, top, width, height, 4f);
        canvas.StrokeColor = Palette.Baseline;
        canvas.DrawRoundedRectangle(left, top, width, height, 4f);

        canvas.FontColor = Palette.Foreground;
        canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
        canvas.DrawString(at.Tick.QuoteTime.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture), left + pad, top + pad,
            width - 2 * pad, rowHeight, HorizontalAlignment.Left, VerticalAlignment.Center);
        canvas.Font = Microsoft.Maui.Graphics.Font.Default;
        for (var i = 0; i < rows.Length; i++)
        {
            var rowTop = top + pad + rowHeight * (i + 1);
            canvas.FontColor = Palette.Muted;
            canvas.DrawString(rows[i].Label, left + pad, rowTop, width - 2 * pad, rowHeight, HorizontalAlignment.Left, VerticalAlignment.Center);
            canvas.FontColor = rows[i].Color;
            canvas.DrawString(rows[i].Value, left + pad, rowTop, width - 2 * pad, rowHeight, HorizontalAlignment.Right, VerticalAlignment.Center);
        }
    }

    /// <summary>"+2", "−1" (true minus sign) or "0".</summary>
    private static string Signed(int value) => value switch
    {
        > 0 => "+" + value.ToString(CultureInfo.InvariantCulture),
        < 0 => "−" + (-value).ToString(CultureInfo.InvariantCulture),
        _ => "0",
    };
}
