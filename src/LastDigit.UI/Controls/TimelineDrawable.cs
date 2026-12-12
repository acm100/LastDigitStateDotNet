using LastDigit.Presentation;

namespace LastDigit.UI.Controls;

/// <summary>
/// Draws the Timeline: a thin baseline across all slots and, for every tick whose last digit is the
/// Selected Digit, a mark filling that tick's whole slot (consecutive matches merge into a bar).
/// </summary>
internal sealed class TimelineDrawable : IDrawable
{
    public TimelineViewModel? Timeline { get; set; }

    /// <summary>Width of one tick's slot, in device-independent units.</summary>
    public float SlotWidth { get; set; } = 2f;

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        canvas.Antialias = false;
        canvas.FillColor = Palette.Background;
        canvas.FillRectangle(dirtyRect);

        var timeline = Timeline;
        if (timeline is null)
            return;

        var width = timeline.Capacity * SlotWidth;
        var middle = dirtyRect.Height / 2f;

        canvas.StrokeColor = Palette.Baseline;
        canvas.StrokeSize = 1f;
        canvas.DrawLine(0, middle, width, middle);

        var markHeight = dirtyRect.Height * 0.72f;
        var top = middle - markHeight / 2f;
        canvas.FillColor = Palette.Accent;

        // Fill runs of consecutive marks as one rectangle.
        var runStart = -1;
        for (var slot = 0; slot <= timeline.Capacity; slot++)
        {
            var isMark = slot < timeline.Capacity && timeline.IsMark(slot);
            if (isMark && runStart < 0)
            {
                runStart = slot;
            }
            else if (!isMark && runStart >= 0)
            {
                canvas.FillRectangle(runStart * SlotWidth, top, (slot - runStart) * SlotWidth, markHeight);
                runStart = -1;
            }
        }
    }
}
