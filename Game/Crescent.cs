using System;

namespace SpaceInvaders.Game;

// How the bigger ships shoot: a crescent-shaped wave that grows wider as it flies.
// Tier 2 = ship 2 (blue), tier 3 = ship 3 (yellow), tier 4 = ship 4 (green).
public sealed record CrescentStyle(int Tier, double StartWidth, double MaxWidth, double FireInterval, int MaxVolleys, double Speed);

public class Crescent
{
    public const double GrowDistance = 250;   // the wave reaches its full width after flying this far

    public CrescentStyle Style { get; }
    public int Tier => Style.Tier;
    public double CenterX { get; private set; }
    public double Top { get; private set; }     // y of the top of the arc
    public double Drift { get; }                // sideways movement per unit up (0 = straight up)
    private double _travelled;

    public double Width => Style.StartWidth + (Style.MaxWidth - Style.StartWidth) * Math.Min(1, _travelled / GrowDistance);
    public double CurveHeight => Width * 0.3;   // how far the tips hang below the top
    public double Thickness => 2 + Style.Tier;  // thickness in the middle

    // The part that can hit things: from the top of the arc down to just above the tips
    public Hitbox Hitbox => new(CenterX - Width / 2, Top, Width, CurveHeight * 0.7 + Thickness);

    public bool IsOffScreen => Top + CurveHeight < 0 || CenterX + Width / 2 < 0 || CenterX - Width / 2 > GameConfig.Width;

    public Crescent(CrescentStyle style, double centerX, double top, double drift)
    {
        Style = style;
        CenterX = centerX;
        Top = top;
        Drift = drift;
    }

    public void Update(double dt)
    {
        double step = Style.Speed * dt;
        Top -= step;
        CenterX += Drift * step;
        _travelled += step;
    }

    public static CrescentStyle? StyleFor(Sprite ship) =>
        ship == Sprites.PlayerTwin ? new CrescentStyle(2, 12, 30, 0.45, 2, 360) :
        ship == Sprites.PlayerTriple ? new CrescentStyle(3, 16, 45, 0.35, 3, 400) :
        ship == Sprites.PlayerQuad ? new CrescentStyle(4, 20, 60, 0.30, 3, 420) :
        null;   // the X-Fighter keeps the classic single shot
}
