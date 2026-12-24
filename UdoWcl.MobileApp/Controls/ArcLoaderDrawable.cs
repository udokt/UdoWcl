using System;
using Microsoft.Maui.Graphics;

namespace UdoWcl.MobileApp.Controls;

public class ArcLoaderDrawable : IDrawable
{
    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        if (dirtyRect.Width <= 0 || dirtyRect.Height <= 0)
            return;

        // Use the smallest dimension so the arc is always circular
        var size = Math.Min(dirtyRect.Width, dirtyRect.Height);

        // Stroke thickness relative to size, but clamp to reasonable values
        float stroke = Math.Max(3f, size * 0.08f);

        // Inset so stroke is fully visible
        float inset = stroke / 2f + 1f;
        var rect = new RectF(dirtyRect.X + (dirtyRect.Width - size) / 2f + inset,
                             dirtyRect.Y + (dirtyRect.Height - size) / 2f + inset,
                             size - inset * 2f,
                             size - inset * 2f);

        canvas.SaveState();
        try
        {
            canvas.StrokeColor = Colors.White;
            canvas.StrokeSize = stroke;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.FillColor = Colors.Transparent;

            // Draw a partial ring (start at -45 degrees, sweep 270 degrees)
            float startAngle = -45f;
            float sweep = 270f;
            // Use the overload that accepts explicit rectangle coordinates to match available ICanvas implementations
            // 'closed' and 'anticlockwise' flags set to false for an open clockwise arc
            canvas.DrawArc(rect.Left, rect.Top, rect.Width, rect.Height, startAngle, sweep, false, false);
        }
        finally
        {
            canvas.RestoreState();
        }
    }
}
