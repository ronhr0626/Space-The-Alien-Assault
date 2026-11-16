using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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

    private static readonly IBrush PlayerShotBrush = Brushes.White;
    private static readonly IBrush AlienShotBrush = new SolidColorBrush(Color.Parse("#FFE14D"));
    private static readonly IBrush GroundBrush = new SolidColorBrush(Color.Parse("#2FD46A"));
    private static readonly IBrush HudBrush = Brushes.White;
    private static readonly IBrush HudDimBrush = new SolidColorBrush(Color.Parse("#9AA5B1"));
    private static readonly IBrush OverlayBrush = new SolidColorBrush(Color.Parse("#B0000000"));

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

        _input.Press(e.PhysicalKey);
        e.Handled = true; // stops Space from clicking hidden buttons
    }

    private void HandleKeyUp(object? sender, KeyEventArgs e)
    {
        _input.Release(e.PhysicalKey);
        if (IsRunning) e.Handled = true;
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
            DrawAliens(context, _world);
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

    private static void DrawAliens(DrawingContext context, GameWorld world)
    {
        // Part 1: the diving squad
        if (world.Squad != null)
        {
            foreach (var diver in world.Squad.Alive)
                SpriteRenderer.Draw(context, diver.Frames[world.Squad.Frame], diver.X, diver.Y, Sprites.AlienPixel, AlienBrush(diver.Type));
        }

        // Part 2: the marching fleet
        if (world.Fleet != null)
        {
            foreach (var alien in world.Fleet.Alive)
                SpriteRenderer.Draw(context, alien.Frames[world.Fleet.Frame], alien.X, alien.Y, Sprites.AlienPixel, AlienBrush(alien.Type));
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

        // Dark outline: draw the ship in black slightly offset in four directions
        foreach (var (dx, dy) in new[] { (-1.0, 0.0), (1.0, 0.0), (0.0, -1.0), (0.0, 1.0) })
            SpriteRenderer.Draw(context, Sprites.Player, x + dx, y + dy, Sprites.PlayerPixel, OutlineBrush);

        // The ship itself on top: wings + body
        SpriteRenderer.Draw(context, Sprites.Player, x, y, Sprites.PlayerPixel, PlayerBrush, PlayerBodyBrush);
    }

    private static void DrawShots(DrawingContext context, GameWorld world)
    {
        if (world.PlayerShot != null)
        {
            var s = world.PlayerShot;
            context.FillRectangle(PlayerShotBrush, new Rect(s.X, s.Y, Bullet.Width, Bullet.Height));
        }

        foreach (var s in world.AlienShots)
        {
            // Zig-zag look: two small offset pieces
            context.FillRectangle(AlienShotBrush, new Rect(s.X - 1, s.Y, Bullet.Width, Bullet.Height / 2));
            context.FillRectangle(AlienShotBrush, new Rect(s.X + 1, s.Y + Bullet.Height / 2, Bullet.Width, Bullet.Height / 2));
        }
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

        // Lives: a number and small ships under the ground line
        DrawText(context, world.Lives.ToString(), 10, HudBrush, 10, GameConfig.GroundY + 5);
        int icons = Math.Min(world.Lives - 1, 6);
        for (int i = 0; i < icons; i++)
            SpriteRenderer.Draw(context, Sprites.Player, 26 + i * 22, GameConfig.GroundY + 7, 1.2, PlayerBrush, PlayerBodyBrush);

        if (world.Squad != null) DrawShieldIcons(context, world.ShieldBuild, world.Level);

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
    }

    // Draws text in game coordinates. center = x is the middle of the text.
    private void DrawText(DrawingContext context, string text, double size, IBrush brush, double x, double y, bool center = false)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, HudFont, size, brush);
        double drawX = center ? x - formatted.Width / 2 : x;
        context.DrawText(formatted, new Point(drawX, y));
    }
}