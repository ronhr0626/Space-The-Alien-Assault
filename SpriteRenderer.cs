using Avalonia;
using Avalonia.Media;
using SpaceInvaders.Game;

namespace SpaceInvaders;

// Draws a text-based Sprite with rectangles.
// brush = main color ('#'), accent = second color ('+'). No accent = everything in the main color.
public static class SpriteRenderer
{
    public static void Draw(DrawingContext context, Sprite sprite, double x, double y, double pixelSize, IBrush brush, IBrush? accent = null)
    {
        foreach (var (row, col, length) in sprite.Runs)
            context.FillRectangle(brush, new Rect(x + col * pixelSize, y + row * pixelSize, length * pixelSize, pixelSize));

        foreach (var (row, col, length) in sprite.AccentRuns)
            context.FillRectangle(accent ?? brush, new Rect(x + col * pixelSize, y + row * pixelSize, length * pixelSize, pixelSize));
    }
}