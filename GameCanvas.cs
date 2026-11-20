using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SpaceInvaders.Game;

namespace SpaceInvaders;

// Draws the game and runs the game loop. Menus are handled by MainWindow.
public class GameCanvas : Control
{
    // Colors
    public static readonly IBrush AlienABrush = new SolidColorBrush(Color.Parse("#FF5FD7"));
    public static readonly IBrush AlienBBrush = new SolidColorBrush(Color.Parse("#4FD8FF"));
    public static readonly IBrush AlienCBrush = new SolidColorBrush(Color.Parse("#7CFF6B"));
    public static readonly IBrush UfoBrush = new SolidColorBrush(Color.Parse("#FF4D4D"));
    private static readonly IBrush UfoBellyBrush = new SolidColorBrush(Color.Parse("#FFB0A0"));   // the whale's light belly
    public static readonly IBrush PlayerBrush = new SolidColorBrush(Color.Parse("#A86E10"));      // ship wings: deep amber
    public static readonly IBrush PlayerBodyBrush = new SolidColorBrush(Color.Parse("#E8B020"));  // ship body: dark gold
    private static readonly IBrush OutlineBrush = new SolidColorBrush(Color.Parse("#D0000000"));  // dark edge around the ship

    // Igloo colors per level 1..8, light to dark: (ice brick, seam)
    private static readonly (IBrush Main, IBrush Seam)[] ShieldColors =
    {
        (Solid("#E6EAF0"), Solid("#8A94A6")), // 1 Silver
        (Solid("#8FE6FF"), Solid("#3A9BD0")), // 2 Ice blue
        (Solid("#FFD23C"), Solid("#BE8C14")), // 3 Gold
        (Solid("#3CE0C8"), Solid("#1C9A88")), // 4 Teal
        (Solid("#2FD46A"), Solid("#1C8A44")), // 5 Green
        (Solid("#FF9A3C"), Solid("#C0601C")), // 6 Orange
        (Solid("#FF7AB8"), Solid("#C03C7A")), // 7 Pink
        (Solid("#C080FF"), Solid("#7A40C0")), // 8 Purple
    };
    private static readonly IBrush BunkerDimBrush = Solid("#1A2634");

    private static IBrush Solid(string hex) => new SolidColorBrush(Color.Parse(hex));
    private static (IBrush Main, IBrush Seam) ShieldColor(int level) =>
        ShieldColors[Math.Clamp(level, 1, Bunker.MaxLevel) - 1];

    // City defense colors
    private static readonly IBrush[] DomeBrushes = { Solid("#FF4632"), Solid("#FFA028"), Solid("#FFE150") }; // 1, 2, 3 hits left
    private static readonly IBrush[] LineBrushes = { Solid("#503030"), Solid("#FF4646"), Solid("#FFD23C"), Solid("#2FD46A") }; // 0..3 hits left
    private static readonly IBrush BuildingBrush = Solid("#6A7490");
    private static readonly IBrush WindowBrush = Solid("#FFE070");
    private static readonly IBrush FoundationBrush = Solid("#8C94AC");
    private static readonly IBrush BeamBrush = Solid("#FF5A5A");
    private static readonly IBrush AimDotBrush = Solid("#A0FFFFFF");
    private static readonly IBrush AlienADimBrush = Solid("#70FF5FD7");   // see-through while building up
    private static readonly IBrush AlienBDimBrush = Solid("#704FD8FF");
    private static readonly IBrush AlienCDimBrush = Solid("#707CFF6B");
    private static readonly (IBrush Main, IBrush Belly)[] WhaleColors =
    {
        (Solid("#FF4D4D"), Solid("#FFB0A0")), // Red: slow
        (Solid("#4DA6FF"), Solid("#B0D8FF")), // Blue: fast
        (Solid("#C080FF"), Solid("#E8D0FF")), // Purple: very fast
        (Solid("#FFD23C"), Solid("#FFF0A0")), // Gold: clears the screen
    };

    private static readonly IBrush PlayerShotBrush = Brushes.White;
    private static readonly IBrush AlienShotBrush = new SolidColorBrush(Color.Parse("#FFE14D"));
    private static readonly IBrush GroundBrush = new SolidColorBrush(Color.Parse("#2FD46A"));
    private static readonly IBrush HudBrush = Brushes.White;
    private static readonly IBrush HudDimBrush = new SolidColorBrush(Color.Parse("#9AA5B1"));
    private static readonly IBrush OverlayBrush = new SolidColorBrush(Color.Parse("#B0000000"));

    // Diver shields (from wave 20)
    private static readonly IBrush BubbleFillBrush = Solid("#20FAC775");
    private static readonly IPen BubblePen = new Pen(Solid("#FAC775"), 1);
    private static readonly IPen BubbleWeakPen = new Pen(Solid("#90FAC775"), 0.75, DashStyle.Dash);   // last hit left
    private static readonly IBrush ArmorBrush = Solid("#888780");
    private static readonly IPen ArmorPen = new Pen(Solid("#D3D1C7"), 0.75);

    // Effect colors, picked by Effect.ColorIndex
    private static readonly IBrush[] EffectBrushes =
    {
        AlienABrush, AlienBBrush, AlienCBrush, UfoBrush, AlienShotBrush, PlayerBodyBrush,
    };

    private static readonly Typeface HudFont = new("Consolas", FontStyle.Normal, FontWeight.Bold);

    private GameWorld? _world;  // null while the menu is shown
    private readonly InputState _input = new();
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private readonly Bitmap _background;
    private TopLevel? _topLevel;
    private int _highScore;

    // True while a game is being played (not in menus)
    public bool IsRunning { get; private set; }
    public bool IsPaused { get; private set; }

    // Raised once when the game ends. The int is the final score.
    public event Action<int>? GameOver;

    public GameCanvas()
    {
        // Background picture (16:9), stretched over the whole game screen
        _background = new Bitmap(AssetLoader.Open(new Uri("avares://SpaceInvaders/Assets/spaceBackgroundEarth.png")));

        // Crisp pixel edges when scaled up
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);

        // ~60 frames per second
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += (_, _) => GameLoop();
    }

    public void StartNewGame()
    {
        _world = new GameWorld();
        _highScore = HighScoreStore.Best;
        _input.Clear();
        IsPaused = false;
        IsRunning = true;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // Listen for keys on the whole window, not just this control
        _topLevel = TopLevel.GetTopLevel(this);
        _topLevel?.AddHandler(KeyDownEvent, HandleKeyDown, RoutingStrategies.Tunnel);
        _topLevel?.AddHandler(KeyUpEvent, HandleKeyUp, RoutingStrategies.Tunnel);

        _clock.Start();
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer.Stop();
        _topLevel?.RemoveHandler(KeyDownEvent, HandleKeyDown);
        _topLevel?.RemoveHandler(KeyUpEvent, HandleKeyUp);
        base.OnDetachedFromVisualTree(e);
    }

    private void HandleKeyDown(object? sender, KeyEventArgs e)
    {
        // In the menus the keys go to the buttons and the name box instead
        if (!IsRunning) return;

        // Q while paused: quit the game (goes to the game over screen with the score so far)
        if (IsPaused && e.PhysicalKey == PhysicalKey.Q)
        {
            e.Handled = true;
            QuitGame();
            return;
        }

        _input.Press(e.PhysicalKey);
        e.Handled = true; // stops Space from clicking hidden buttons
    }

    private void HandleKeyUp(object? sender, KeyEventArgs e)
    {
        _input.Release(e.PhysicalKey);
        if (IsRunning) e.Handled = true;
    }

    private void QuitGame()
    {
        if (_world == null) return;
        IsRunning = false;
        IsPaused = false;
        _input.Clear();
        GameOver?.Invoke(_world.Score);
    }

    private void GameLoop()
    {
        // Delta time: seconds since the last frame (capped so a lag spike doesn't teleport things)
        double dt = Math.Min(_clock.Elapsed.TotalSeconds, 0.05);
        _clock.Restart();

        if (IsRunning && _world != null)
        {
            if (_input.PausePressed) IsPaused = !IsPaused;

            if (!IsPaused) _world.Update(dt, _input);

            if (_world.IsOver)
            {
                IsRunning = false;
                _input.Clear();
                GameOver?.Invoke(_world.Score);
            }
        }

        _input.EndFrame();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Black, new Rect(Bounds.Size));

        // Scale the 640x360 game screen to fit the window, centered
        double scale = Math.Min(Bounds.Width / GameConfig.Width, Bounds.Height / GameConfig.Height);
        double offsetX = (Bounds.Width - GameConfig.Width * scale) / 2;
        double offsetY = (Bounds.Height - GameConfig.Height * scale) / 2;

        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, offsetY)))
        using (context.PushClip(new Rect(0, 0, GameConfig.Width, GameConfig.Height)))
        {
            DrawBackground(context);
            if (_world == null) return; // menu: only the background, the menu is drawn on top by XAML

            DrawHud(context, _world);
            DrawBunkers(context, _world);
            DrawCityDefense(context, _world);
            DrawAliens(context, _world);
            DrawQueen(context, _world);
            DrawUfo(context, _world);
            DrawPlayer(context, _world);
            DrawShots(context, _world);
            DrawEffects(context, _world);
            DrawGround(context, _world);
            DrawBanner(context, _world);
            if (IsPaused) DrawPause(context);
        }
    }

    private void DrawBackground(DrawingContext context)
    {
        context.DrawImage(_background, new Rect(0, 0, GameConfig.Width, GameConfig.Height));
    }

    private void DrawHud(DrawingContext context, GameWorld world)
    {
        DrawText(context, $"SCORE {world.Score:D6}", 10, HudBrush, 10, 4);
        DrawText(context, $"HI {Math.Max(_highScore, world.Score):D6}", 10, HudBrush, GameConfig.Width / 2, 4, center: true);
        DrawText(context, $"WAVE {world.Level}", 10, HudBrush, GameConfig.Width - 70, 4);
    }

    private static void DrawBunkers(DrawingContext context, GameWorld world)
    {
        foreach (var bunker in world.Bunkers)
        {
            var colors = ShieldColor(bunker.Level);
            for (int r = 0; r < bunker.RowCount; r++)
                for (int c = 0; c < Bunker.Columns; c++)
                    if (bunker.IsSolid(r, c))
                        context.FillRectangle(bunker.IsSeam(r, c) ? colors.Seam : colors.Main,
                            new Rect(bunker.X + c * Bunker.CellSize, bunker.Y + r * Bunker.CellSize, Bunker.CellSize, Bunker.CellSize));
        }
    }

    // Part 3: cities, cannons, whales, beams and cannon shots
    private static void DrawCityDefense(DrawingContext context, GameWorld world)
    {
        var defense = world.Defense;
        if (defense == null) return;

        foreach (var city in world.Cities) DrawCity(context, city);

        // Cannons: base, barrel turned to the aim angle, and faint dots showing where the shots go
        double dirX = Math.Sin(defense.Aim);
        double dirY = -Math.Cos(defense.Aim);
        foreach (double x in CityDefense.CannonX)
        {
            var sprite = CityDefense.CannonBase;
            SpriteRenderer.Draw(context, sprite, x - sprite.Width * 1.5 / 2, CityDefense.CannonY, 1.5, PlayerBodyBrush);

            for (double d = 0; d <= CityDefense.BarrelLength; d += 1)
                context.FillRectangle(PlayerBodyBrush, new Rect(x + dirX * d - 1, CityDefense.CannonY + dirY * d - 1, 2, 2));

            for (double d = 16; d <= 90; d += 8)
                context.FillRectangle(AimDotBrush, new Rect(x + dirX * d - 0.75, CityDefense.CannonY + dirY * d - 0.75, 1.5, 1.5));
        }

        // Whales face the way they swim
        foreach (var whale in defense.Whales)
        {
            var sprite = whale.Direction > 0 ? CityDefense.WhaleSprite : CityDefense.WhaleSpriteLeft;
            var colors = WhaleColors[(int)whale.Kind];
            SpriteRenderer.Draw(context, sprite, whale.X, whale.Y, Whale.Pixel, colors.Main, colors.Belly);

            // Bubble shield around the whale (from wave 20), dashed when one hit is left
            if (whale.ShieldHits > 0)
            {
                var pen = whale.ShieldHits >= 2 ? BubblePen : BubbleWeakPen;
                var center = new Point(whale.X + Whale.Width / 2, whale.Y + Whale.Height / 2);
                context.DrawEllipse(BubbleFillBrush, pen, center, Whale.Width * 0.62, Whale.Height * 0.95);
            }
        }

        // The aliens the whales drop: dim and growing while they wait, full color when they attack
        var raiders = defense.Raiders;
        foreach (var alien in raiders.Alive)
        {
            var sprite = alien.Frames[raiders.Frame];
            if (raiders.IsActive)
                SpriteRenderer.Draw(context, sprite, alien.X, alien.Y, Sprites.AlienPixel, AlienBrush(alien.Type));
            else
                DrawBuilding(context, sprite, alien.X, alien.Y, raiders.BuildProgress(alien), AlienDimBrush(alien.Type));
        }

        foreach (var beam in defense.Beams)
            context.FillRectangle(BeamBrush, new Rect(beam.X, beam.Y, Bullet.Width, Bullet.Height));

        foreach (var shot in defense.Shots)
            context.FillRectangle(PlayerShotBrush, new Rect(shot.X - CannonShot.Size / 2, shot.Y - CannonShot.Size / 2, CannonShot.Size, CannonShot.Size));
    }

    // Draws only the bottom part of a sprite, growing upwards as progress goes from 0 to 1
    private static void DrawBuilding(DrawingContext context, Sprite sprite, double x, double y, double progress, IBrush brush)
    {
        int visibleRows = (int)Math.Ceiling(sprite.Height * Math.Clamp(progress, 0, 1));
        int firstRow = sprite.Height - visibleRows;
        foreach (var (row, col, length) in sprite.Runs)
        {
            if (row < firstRow) continue;
            context.FillRectangle(brush, new Rect(x + col * Sprites.AlienPixel, y + row * Sprites.AlienPixel,
                length * Sprites.AlienPixel, Sprites.AlienPixel));
        }
    }

    private static IBrush AlienDimBrush(int type) => type switch
    {
        0 => AlienADimBrush,
        1 => AlienBDimBrush,
        _ => AlienCDimBrush,
    };

    private static void DrawCity(DrawingContext context, City city)
    {
        // The green line shows how many hits the city can still take
        var line = city.LineBox;
        context.FillRectangle(LineBrushes[Math.Clamp(city.LineHp, 0, City.MaxLineHp)], new Rect(line.X, line.Y, line.Width, line.Height));
        if (city.IsDestroyed) return;

        for (int r = 0; r < City.Rows; r++)
            for (int c = 0; c < City.Columns; c++)
            {
                IBrush? brush = city.TypeAt(r, c) switch
                {
                    City.CellType.Dome => DomeBrushes[Math.Clamp(city.HpAt(r, c), 1, City.MaxDomeHp) - 1],
                    City.CellType.Building => BuildingBrush,
                    City.CellType.Window => city.IsIntact ? WindowBrush : BuildingBrush,   // lights go out when hit
                    City.CellType.Foundation => FoundationBrush,
                    _ => null,
                };
                if (brush == null) continue;

                context.FillRectangle(brush,
                    new Rect(city.X + c * City.CellSize, city.Y + r * City.CellSize, City.CellSize, City.CellSize));
            }
    }

    private static void DrawAliens(DrawingContext context, GameWorld world)
    {
        // Part 1: the diving squad
        if (world.Squad != null)
        {
            foreach (var diver in world.Squad.Alive)
            {
                SpriteRenderer.Draw(context, diver.Frames[world.Squad.Frame], diver.X, diver.Y, Sprites.AlienPixel, AlienBrush(diver.Type));
                DrawShield(context, diver.Shield, diver.ShieldHits, diver.X, diver.Y, diver.Width, diver.Height);
            }
        }

        // Part 2: the marching fleet
        if (world.Fleet != null)
        {
            foreach (var alien in world.Fleet.Alive)
            {
                SpriteRenderer.Draw(context, alien.Frames[world.Fleet.Frame], alien.X, alien.Y, Sprites.AlienPixel, AlienBrush(alien.Type));
                var shield = world.Fleet.ShieldOf(alien);
                DrawShield(context, shield.Type, shield.Hits, alien.X, alien.Y, alien.Width, alien.Height);
            }
        }
    }

    // Bubble around an alien, or an armor plate under it (used by the squad and the fleet)
    private static void DrawShield(DrawingContext context, ShieldType shield, int hits, double x, double y0, double w, double h)
    {
        double cx = x + w / 2;
        double cy = y0 + h / 2;

        if (shield == ShieldType.Bubble)
        {
            double r = Math.Max(w, h) * 0.75;
            var pen = hits >= 2 ? BubblePen : BubbleWeakPen;
            context.DrawEllipse(BubbleFillBrush, pen, new Point(cx, cy), r, r);
        }
        else if (shield == ShieldType.Armor)
        {
            double y = y0 + h + 1;
            var plate = new StreamGeometry();
            using (var g = plate.Open())
            {
                g.BeginFigure(new Point(cx - w * 0.65, y), true);
                g.LineTo(new Point(cx + w * 0.65, y));
                g.LineTo(new Point(cx + w * 0.45, y + 3));
                g.LineTo(new Point(cx - w * 0.45, y + 3));
                g.EndFigure(true);
            }
            context.DrawGeometry(ArmorBrush, ArmorPen, plate);
        }
    }

    // One brush per color in the queen's pixel art
    private static readonly IBrush[] QueenBrushes = QueenArt.Palette.Select(Solid).ToArray();

    // Part 4: the jellyfish queen, her scouts and the freed ship
    private void DrawQueen(DrawingContext context, GameWorld world)
    {
        foreach (var q in world.Queens) DrawOneQueen(context, q);
    }

    private void DrawOneQueen(DrawingContext context, QueenBoss q)
    {

        if (q.IsVisible)
        {
            // The queen pixel by pixel, so the holes you shoot show up at once
            foreach (var (row, col, length, color) in q.Runs)
                context.FillRectangle(QueenBrushes[color], new Rect(q.X + col, q.Y + row, length, 1));

            // What is inside the window: a captured ship or the word BONUS
            if (q.Captive != null)
            {
                const double pixel = 2;
                double w = q.Captive.Width * pixel;
                double h = q.Captive.Height * pixel;
                double sx = q.X + QueenBoss.WindowX + (QueenBoss.WindowWidth - w) / 2;
                double sy = q.Y + QueenBoss.WindowY + (QueenBoss.WindowHeight - h) / 2;
                SpriteRenderer.Draw(context, q.Captive, sx, sy, pixel, PlayerBrush, PlayerBodyBrush);
            }
            else
            {
                DrawText(context, "BONUS", 14, AlienShotBrush,
                    q.X + QueenBoss.WindowX + QueenBoss.WindowWidth / 2, q.Y + QueenBoss.WindowY + 3, center: true);
            }

            // White flash on the pupil when it is hit
            if (q.HitFlash > 0)
                context.DrawEllipse(Brushes.White, null, new Point(q.X + QueenBoss.PupilCenterX, q.Y + QueenBoss.PupilCenterY), 4.5, 4.5);
        }

        foreach (var e in q.Escorts.Where(e => e.Alive))
            SpriteRenderer.Draw(context, e.Frames[q.Frame], e.X, e.Y, Sprites.AlienPixel, AlienBrush(e.Type));

        // The freed ship (or BONUS box) while it falls
        var f = q.Falling;
        if (f != null)
        {
            if (f.Sprite != null)
            {
                SpriteRenderer.Draw(context, f.Sprite, f.X, f.Y, Sprites.PlayerPixel, PlayerBrush, PlayerBodyBrush);
            }
            else
            {
                // BONUS box: gold frame with the text inside
                var box = new Rect(f.X, f.Y, f.Width, f.Height);
                context.FillRectangle(OverlayBrush, box);
                context.DrawRectangle(null, new Pen(AlienShotBrush, 1), box);
                DrawText(context, "BONUS", 8, AlienShotBrush, f.X + f.Width / 2, f.Y + 0.5, center: true);
            }
        }
    }

    private static IBrush AlienBrush(int type) => type switch
    {
        0 => AlienABrush,
        1 => AlienBBrush,
        _ => AlienCBrush,
    };

    private static void DrawUfo(DrawingContext context, GameWorld world)
    {
        if (world.Ufo == null) return;

        SpriteRenderer.Draw(context, Sprites.Ufo, world.Ufo.X, world.Ufo.Y, Sprites.UfoPixel, UfoBrush, UfoBellyBrush);
    }

    private static void DrawPlayer(DrawingContext context, GameWorld world)
    {
        if (!world.PlayerVisible) return;

        double x = world.Player.X;
        double y = world.Player.Y;
        var sprite = Sprites.CurrentPlayer;   // the ship in use (set in Sprites.cs)

        // Dark outline: draw the ship in black slightly offset in four directions
        foreach (var (dx, dy) in new[] { (-1.0, 0.0), (1.0, 0.0), (0.0, -1.0), (0.0, 1.0) })
            SpriteRenderer.Draw(context, sprite, x + dx, y + dy, Sprites.PlayerPixel, OutlineBrush);

        // The ship itself on top: wings + body
        SpriteRenderer.Draw(context, sprite, x, y, Sprites.PlayerPixel, PlayerBrush, PlayerBodyBrush);
    }

    private static void DrawShots(DrawingContext context, GameWorld world)
    {
        // Beams: 1 (X-Fighter), 2, 3 or 4 per volley
        foreach (var s in world.PlayerShots)
            context.FillRectangle(PlayerShotBrush, new Rect(s.X, s.Y, Bullet.Width, Bullet.Height));

        // Ship 4 from wave 14: crescent waves
        foreach (var c in world.Crescents)
            DrawCrescent(context, c);

        foreach (var s in world.AlienShots)
        {
            // Zig-zag look: two small offset pieces
            context.FillRectangle(AlienShotBrush, new Rect(s.X - 1, s.Y, Bullet.Width, Bullet.Height / 2));
            context.FillRectangle(AlienShotBrush, new Rect(s.X + 1, s.Y + Bullet.Height / 2, Bullet.Width, Bullet.Height / 2));
        }
    }

    // Crescent colors per ship: 2 = blue, 3 = yellow, 4 = green
    private static readonly IBrush[] CrescentBrushes = { Solid("#8FE6FF"), Solid("#FFE14D"), Solid("#7CFF6B") };
    private static readonly IPen CrescentCorePen = new Pen(Solid("#E8FFF0"), 1.2);

    // Thick in the middle with sharp tips: the area between two arcs
    private static void DrawCrescent(DrawingContext context, Crescent c)
    {
        const int steps = 14;
        double w = c.Width, h = c.CurveHeight, top = c.Top, cx = c.CenterX;
        double cy = top + h;                        // center of the outer arc
        double innerCy = cy + c.Thickness;          // the inner arc sits lower, so the middle is thickest

        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            for (int i = 0; i <= steps; i++)        // outer arc, left to right (200 -> 340 degrees)
            {
                double a = (200 + 140.0 * i / steps) * Math.PI / 180;
                var p = new Point(cx + Math.Cos(a) * w / 2, cy + Math.Sin(a) * h);
                if (i == 0) g.BeginFigure(p, true); else g.LineTo(p);
            }
            for (int i = steps; i >= 0; i--)        // inner arc back, right to left
            {
                double a = (200 + 140.0 * i / steps) * Math.PI / 180;
                g.LineTo(new Point(cx + Math.Cos(a) * w * 0.46, innerCy + Math.Sin(a) * h * 0.85));
            }
            g.EndFigure(true);
        }
        context.DrawGeometry(CrescentBrushes[Math.Clamp(c.Tier - 2, 0, 2)], null, geo);

        // Bright line along the top edge
        var core = new StreamGeometry();
        using (var g = core.Open())
        {
            for (int i = 0; i <= steps; i++)
            {
                double a = (215 + 110.0 * i / steps) * Math.PI / 180;
                var p = new Point(cx + Math.Cos(a) * w * 0.485, cy + 0.8 + Math.Sin(a) * h * 0.97);
                if (i == 0) g.BeginFigure(p, false); else g.LineTo(p);
            }
            g.EndFigure(false);
        }
        context.DrawGeometry(null, CrescentCorePen, core);
    }

    private void DrawEffects(DrawingContext context, GameWorld world)
    {
        foreach (var effect in world.Effects)
        {
            var brush = EffectBrushes[Math.Clamp(effect.ColorIndex, 0, EffectBrushes.Length - 1)];
            if (effect.Text != null)
                DrawText(context, effect.Text, 10, brush, effect.X, effect.Y);
            else
                SpriteRenderer.Draw(context, Sprites.Explosion, effect.X, effect.Y, Sprites.AlienPixel, brush);
        }
    }

    private void DrawGround(DrawingContext context, GameWorld world)
    {
        context.FillRectangle(GroundBrush, new Rect(0, GameConfig.GroundY, GameConfig.Width, 1));

        // Lives: one small ship and the number
        SpriteRenderer.Draw(context, Sprites.Player, 10, GameConfig.GroundY + 7, 1.2, PlayerBrush, PlayerBodyBrush);
        DrawText(context, $"x {world.Lives} {(world.Lives == 1 ? "FIGHTER" : "FIGHTERS")}", 10, HudBrush, 30, GameConfig.GroundY + 5);

        if (world.Squad != null) DrawShieldIcons(context, world.ShieldBuild, world.Level);
        if (world.Defense != null)
        {
            DrawText(context, $"CITIES {world.CitiesStanding}/{world.Cities.Count}", 9, HudDimBrush, 198, GameConfig.GroundY + 6);
            DrawText(context, $"WHALES {world.Defense.WhalesLeft}", 9, HudDimBrush, 290, GameConfig.GroundY + 6);
            DrawText(context, $"ALIENS {world.Defense.Raiders.AliveCount}", 9, HudDimBrush, 350, GameConfig.GroundY + 6);
            if (world.Defense.Escaped > 0)
                DrawText(context, $"ESCAPED {world.Defense.Escaped}", 9, UfoBrush, 412, GameConfig.GroundY + 6);
        }

        DrawText(context, "P = PAUSE", 9, HudDimBrush, GameConfig.Width - 70, GameConfig.GroundY + 6);
    }

    // Small igloos under the ground line showing the shield being built this wave
    private void DrawShieldIcons(DrawingContext context, double build, int level)
    {
        const double cell = 0.8;
        const double startX = 200;
        double y = GameConfig.GroundY + 6;

        DrawText(context, $"SHIELDS {build * 100:F0}%", 9, HudDimBrush, startX - 2, GameConfig.GroundY + 6);

        string[] shape = Bunker.ShapeFor(level);
        var colors = ShieldColor(level);
        int rows = shape.Length;
        int builtRows = (int)Math.Round(rows * Math.Clamp(build, 0, 1));

        for (int i = 0; i < 4; i++)
        {
            double x = startX + 80 + i * 26;
            for (int r = 0; r < rows; r++)
            {
                bool built = r >= rows - builtRows;
                for (int c = 0; c < Bunker.Columns; c++)
                {
                    char ch = shape[r][c];
                    if (ch == '.') continue;
                    var brush = !built ? BunkerDimBrush : ch == '+' ? colors.Seam : colors.Main;
                    context.FillRectangle(brush, new Rect(x + c * cell, y + r * cell, cell, cell));
                }
            }
        }
    }

    private void DrawBanner(DrawingContext context, GameWorld world)
    {
        if (world.BannerTimer <= 0) return;
        DrawText(context, world.BannerText, 22, HudBrush, GameConfig.Width / 2, 200, center: true);
    }

    private void DrawPause(DrawingContext context)
    {
        context.FillRectangle(OverlayBrush, new Rect(0, 0, GameConfig.Width, GameConfig.Height));
        DrawText(context, "PAUSED", 28, HudBrush, GameConfig.Width / 2, 140, center: true);
        DrawText(context, "Press P to continue", 11, HudDimBrush, GameConfig.Width / 2, 180, center: true);
        DrawText(context, "Press Q to quit", 11, HudDimBrush, GameConfig.Width / 2, 198, center: true);
    }

    // Draws text in game coordinates. center = x is the middle of the text.
    private void DrawText(DrawingContext context, string text, double size, IBrush brush, double x, double y, bool center = false)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, HudFont, size, brush);
        double drawX = center ? x - formatted.Width / 2 : x;
        context.DrawText(formatted, new Point(drawX, y));
    }
}