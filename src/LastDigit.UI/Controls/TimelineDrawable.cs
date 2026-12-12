using LastDigit.Presentation;

namespace LastDigit.UI.Controls;

/// <summary>
/// Draws the Timeline (or, for Digit Timelines, one row per digit): a thin baseline across all slots and,
/// for every tick whose last digit is the row's digit, a mark filling that tick's slot. Narrow slots merge consecutive matches into one bar;
/// from <see cref="SeparateMarksFrom"/> physical pixels a 1-pixel gap keeps each match countable.
/// </summary>
internal sealed class TimelineDrawable : IDrawable
{
    /// <summary>Slot width, in physical pixels, from which marks get a gap between them.</summary>
    public const float SeparateMarksFrom = 6f;

    public TimelineViewModel? Timeline { get; set; }

    /// <summary>Width of one tick's slot, in device-independent units.</summary>
    public float SlotWidth { get; set; } = 2f;

    /// <summary>Physical pixels per unit; mark edges are snapped to whole pixels so they stay crisp.</summary>
    public float Density { get; set; } = 1f;

    /// <summary>One row per digit 0–9 (Digit Timelines) instead of a single line for the Selected Digit.</summary>
    public bool AllDigits { get; set; }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        canvas.Antialias = false;
        canvas.FillColor = Palette.Background;
        canvas.FillRectangle(dirtyRect);

        var timeline = Timeline;
        if (timeline is null)
            return;

        if (!AllDigits)
        {
            DrawRow(canvas, timeline, timeline.SelectedDigit, 0, dirtyRect.Height);
            return;
        }

        // Ten rows, digit 0 on top; the Selected Digit's row is lifted slightly so it lines up with its outlined cell.
        var rowHeight = dirtyRect.Height / 10f;
        canvas.FillColor = Palette.CellBackground;
        canvas.FillRectangle(0, Snap(timeline.SelectedDigit * rowHeight), timeline.Length * SlotWidth, Snap(rowHeight));
        for (var digit = 0; digit < 10; digit++)
            DrawRow(canvas, timeline, digit, digit * rowHeight, rowHeight);
    }

    /// <summary>Baseline and marks of <paramref name="digit"/> in the band from <paramref name="rowTop"/>.</summary>
    private void DrawRow(ICanvas canvas, TimelineViewModel timeline, int digit, float rowTop, float rowHeight)
    {
        var length = timeline.Length;
        var width = length * SlotWidth;
        var middle = Snap(rowTop + rowHeight / 2f);

        canvas.StrokeColor = Palette.Baseline;
        canvas.StrokeSize = 1f;
        canvas.DrawLine(0, middle, width, middle);

        var markHeight = rowHeight * 0.72f;
        var top = middle - markHeight / 2f;
        canvas.FillColor = Palette.Accent;

        if (SlotWidth * Density >= SeparateMarksFrom)
        {
            var gap = 1f / Density;
            for (var slot = 0; slot < length; slot++)
            {
                if (timeline.DigitAt(slot) != digit)
                    continue;
                var left = Snap(slot * SlotWidth);
                canvas.FillRectangle(left, top, Snap((slot + 1) * SlotWidth) - left - gap, markHeight);
            }
            return;
        }

        // Fill runs of consecutive marks as one rectangle.
        var runStart = -1;
        for (var slot = 0; slot <= length; slot++)
        {
            var isMark = slot < length && timeline.DigitAt(slot) == digit;
            if (isMark && runStart < 0)
            {
                runStart = slot;
            }
            else if (!isMark && runStart >= 0)
            {
                var left = Snap(runStart * SlotWidth);
                canvas.FillRectangle(left, top, Snap(slot * SlotWidth) - left, markHeight);
                runStart = -1;
            }
        }
    }

    /// <summary>Rounds a position to the nearest physical pixel boundary.</summary>
    private float Snap(float units) => MathF.Round(units * Density) / Density;
}
