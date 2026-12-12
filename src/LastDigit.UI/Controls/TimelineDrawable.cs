using LastDigit.Presentation;

namespace LastDigit.UI.Controls;

/// <summary>
/// Draws the Timeline: a thin baseline across all slots and, for every tick whose last digit is the
/// Selected Digit, a mark filling that tick's slot. Narrow slots merge consecutive matches into one bar;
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

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        canvas.Antialias = false;
        canvas.FillColor = Palette.Background;
        canvas.FillRectangle(dirtyRect);

        var timeline = Timeline;
        if (timeline is null)
            return;

        var length = timeline.Length;
        var width = length * SlotWidth;
        var middle = dirtyRect.Height / 2f;

        canvas.StrokeColor = Palette.Baseline;
        canvas.StrokeSize = 1f;
        canvas.DrawLine(0, middle, width, middle);

        var markHeight = dirtyRect.Height * 0.72f;
        var top = middle - markHeight / 2f;
        canvas.FillColor = Palette.Accent;

        if (SlotWidth * Density >= SeparateMarksFrom)
        {
            var gap = 1f / Density;
            for (var slot = 0; slot < length; slot++)
            {
                if (!timeline.IsMark(slot))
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
            var isMark = slot < length && timeline.IsMark(slot);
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
