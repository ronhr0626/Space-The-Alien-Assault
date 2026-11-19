using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceInvaders.Game;

// What falls down after the queen is destroyed: a captured ship (Sprite) or a BONUS box (Sprite = null).
// Fly into it to catch it.
public class FallingShip
{
    public const double BonusWidth = 30;
    public const double BonusHeight = 11;

    public Sprite? Sprite { get; }
    public bool IsBonus => Sprite == null;
    public double X { get; }
    public double Y { get; set; }
    public double Width => Sprite != null ? Sprite.Width * Sprites.PlayerPixel : BonusWidth;
    public double Height => Sprite != null ? Sprite.Height * Sprites.PlayerPixel : BonusHeight;
    public Hitbox Hitbox => new(X, Y, Width, Height);

    // Small extra margin around the falling thing; GameWorld checks it against the
    // visible pixels of your ship, so only a real touch counts
    public const double CatchMargin = 2;
    public Hitbox CatchBox => new(X - CatchMargin, Y - CatchMargin / 2, Width + CatchMargin * 2, Height + CatchMargin * 1.5);

    public FallingShip(Sprite? sprite, double centerX, double y)
    {
        Sprite = sprite;
        X = centerX - Width / 2;
        Y = y;
    }
}

// The jellyfish queen: swims across the screen like a conveyor belt (out one side, in the other)
// with scouts on top. Several queens can share the belt, spread out evenly.
// Every shot blows a small hole in her body and tentacles. The window can't be hurt,
// the green ring around the eye is tough, and the eye is the weak spot:
// when it breaks the queen explodes and the captured ship falls free
// (or you get a bonus if she holds no ship).
public class QueenBoss
{
    public enum QueenState { Entering, Fighting, Leaving, Exploding, Released, Done }
    public enum QueenOutcome { None, BonusWon, BonusMissed, ShipCaught, ShipLost, Escaped }

    // Size of the queen in game units (one pixel of QueenArt = one game unit)
    public const double Width = QueenArt.Width;
    public const double Height = QueenArt.Height;

    // Positions inside the queen picture (game units from the top-left corner)
    public const double WindowX = 16, WindowY = 30, WindowWidth = 68, WindowHeight = 22;
    public const double PupilCenterX = 50, PupilCenterY = 82.5;

    // ---- Tuning ----
    private const double TargetY = 24;          // where she stops when she has swum in (3 scouts)
    private const double EscortRowHeight = 13;  // each extra row of scouts pushes her this much lower
    private const double EnterSpeed = 80;
    private const double LeaveSpeed = 70;
    private const int MaxLaps = 3;              // trips around the belt before she leaves
    private const double OffscreenGap = 40;     // extra distance outside the screen before she comes back in
    private const int PupilHp = 3;              // hits on the eye to destroy her
    private const double EscortDelay = 5.5;     // seconds the scouts sit on top before diving
    private const double EscortGap = 1.0;       // seconds between each scout dive
    private const double EscortRespawn = 6.0;   // ship queens send new scouts after this long
    private const double EscortDiveTime = 3.0;  // seconds for one dive
    private const double EscortShotSpeed = 130;
    private const double FallSpeed = 45;        // how fast the freed ship falls
    private const int BonusPerLevel = 250;      // BONUS box = 250 x wave
    private const double CraterRadius = 2.5;    // size of the hole a shot makes in the body
    private const int RingHp = 1;               // hits each piece of the armor ring can take (1 = like the body)

    private readonly int _level;
    private readonly int _escortCount;   // 3 per cannon you have: 3, 6, 9 or 12
    private double _time;
    private double _escortTimer;
    private double _respawnTimer;
    private double _doneTimer;
    private readonly int _direction;            // 1 = swims right, -1 = swims left
    private double _beltPos;                    // position along the belt, 0 .. BeltLength
    private int _pupilHp = PupilHp;

    // Damage: cells that have been shot away, and what is left of the armor ring
    private readonly bool[,] _gone = new bool[QueenArt.Height, QueenArt.Width];
    private readonly int[,] _ringHp = new int[QueenArt.Height, QueenArt.Width];

    // Cached drawing data: horizontal runs of one color (rebuilt after damage or a new frame)
    private readonly List<(int Row, int Col, int Length, int Color)> _runs = new();
    private bool _runsDirty = true;
    private int _runsFrame = -1;

    public double X { get; private set; }
    public double Y { get; private set; } = -Height - 10;
    public QueenState State { get; private set; } = QueenState.Entering;
    public QueenOutcome Outcome { get; private set; } = QueenOutcome.None;
    public int Laps { get; private set; }

    // The belt runs from fully outside the left edge to fully outside the right edge
    private static double BeltStart => -Width - OffscreenGap / 2;
    private static double BeltLength => GameConfig.Width + Width + OffscreenGap;

    // The ship inside the window. null = a BONUS queen.
    public Sprite? Captive { get; }
    public FallingShip? Falling { get; private set; }

    public List<Diver> Escorts { get; } = new();
    public int Frame { get; private set; }          // 0 or 1: tentacle animation
    public double HitFlash { get; private set; }    // > 0 right after the pupil was hit

    // Filled during Update / HandleShot. GameWorld collects them every frame.
    public List<Bullet> NewShots { get; } = new();
    public List<Effect> NewEffects { get; } = new();
    public int PointsEarned { get; private set; }

    public bool IsVisible => State is QueenState.Entering or QueenState.Fighting or QueenState.Leaving;
    public bool IsDone => State == QueenState.Done;
    public int BonusPoints => BonusPerLevel * _level;

    // Speed along the belt: slow so you get time to shoot while she crosses (25 on wave 1, max 40)
    private double MoveSpeed => Math.Min(40, 25 + (_level - 1) * 1);

    // slot / slotCount spreads several queens evenly along the belt (slot 0 starts in the middle)
    public QueenBoss(int level, Sprite? captive, int escortCount = 3, int direction = 1, int slot = 0, int slotCount = 1)
    {
        _level = level;
        Captive = captive;
        _escortCount = Math.Max(1, escortCount);
        _direction = direction >= 0 ? 1 : -1;

        double middle = (GameConfig.Width - Width) / 2 - BeltStart;
        _beltPos = (middle + slot * BeltLength / Math.Max(1, slotCount)) % BeltLength;
        X = BeltX();

        for (int r = 0; r < QueenArt.Height; r++)
            for (int c = 0; c < QueenArt.Width; c++)
                if (QueenArt.Parts[r][c] == 'r') _ringHp[r, c] = RingHp;

        SpawnEscorts();
    }

    // Screen X for the current belt position (mirrored when she swims left)
    private double BeltX()
    {
        double x = BeltStart + _beltPos;
        return _direction > 0 ? x : GameConfig.Width - Width - x;
    }

    // True when the whole queen is inside the screen
    public bool IsOnScreen => X >= 0 && X + Width <= GameConfig.Width;

    // ---- Pixel helpers ----

    private bool IsSolid(int r, int c) =>
        r >= 0 && r < QueenArt.Height && c >= 0 && c < QueenArt.Width &&
        !_gone[r, c] && QueenArt.Frames[Frame][r][c] != '.';

    private static char PartAt(int r, int c) => QueenArt.Parts[r][c];

    // Drawing data for GameCanvas: (row, column, length, palette index), only cells still there
    public IReadOnlyList<(int Row, int Col, int Length, int Color)> Runs
    {
        get
        {
            if (_runsDirty || _runsFrame != Frame) RebuildRuns();
            return _runs;
        }
    }

    private void RebuildRuns()
    {
        _runs.Clear();
        var frame = QueenArt.Frames[Frame];
        for (int r = 0; r < QueenArt.Height; r++)
        {
            int c = 0;
            while (c < QueenArt.Width)
            {
                char ch = frame[r][c];
                if (ch == '.' || _gone[r, c]) { c++; continue; }

                int start = c;
                while (c < QueenArt.Width && frame[r][c] == ch && !_gone[r, c]) c++;
                _runs.Add((r, start, c - start, QueenArt.ColorIndex(ch)));
            }
        }
        _runsDirty = false;
        _runsFrame = Frame;
    }

    public void Update(double dt, double playerCenterX, Random rng)
    {
        NewShots.Clear();
        NewEffects.Clear();
        PointsEarned = 0;

        _time += dt;
        Frame = (int)(_time * 2.5) % 2;
        HitFlash = Math.Max(0, HitFlash - dt);

        switch (State)
        {
            case QueenState.Entering:
                Y += EnterSpeed * dt;
                double targetY = TargetY + (EscortRows - 1) * EscortRowHeight;   // room for every row of scouts
                if (Y >= targetY)
                {
                    Y = targetY;
                    State = QueenState.Fighting;
                }
                break;

            case QueenState.Fighting:
                // Move along the belt; going out one side brings her back in on the other
                _beltPos += MoveSpeed * dt;
                if (_beltPos >= BeltLength)
                {
                    _beltPos -= BeltLength;
                    Laps++;
                    if (Laps >= MaxLaps) State = QueenState.Leaving;
                }
                X = BeltX();
                break;

            case QueenState.Leaving:
                Y -= LeaveSpeed * dt;
                if (Y < -Height - 20)
                {
                    Outcome = QueenOutcome.Escaped;
                    State = QueenState.Done;
                }
                break;

            case QueenState.Exploding:
                _doneTimer -= dt;
                if (_doneTimer <= 0) State = QueenState.Done;
                break;

            case QueenState.Released:
                if (Falling != null)
                {
                    Falling.Y += FallSpeed * dt;
                    if (Falling.Y > GameConfig.GroundY)
                    {
                        Outcome = Falling.IsBonus ? QueenOutcome.BonusMissed : QueenOutcome.ShipLost;
                        Falling = null;
                        State = QueenState.Done;
                    }
                }
                break;
        }

        UpdateEscorts(dt, playerCenterX, rng);
    }

    // ---- Scouts on top of the queen ----

    private int EscortRows => (_escortCount + 2) / 3;

    // Scouts sit in rows of 3 on top of the queen; each extra row floats a bit higher
    private void SpawnEscorts()
    {
        Escorts.Clear();
        double[] xs = { 14, 42, 70 };
        for (int i = 0; i < _escortCount; i++)
        {
            int row = i / 3, col = i % 3;
            double y = -12 - row * EscortRowHeight - (col == 1 ? 3 : 0);
            Escorts.Add(new Diver(col == 1 ? 0 : 1, xs[col], y));
        }
        _escortTimer = 0;
        PlaceEscortsAtHome();
    }

    private void PlaceEscortsAtHome()
    {
        foreach (var e in Escorts.Where(e => e.Alive && e.State == Diver.DiverState.Home))
        {
            e.X = X + e.HomeOffsetX;
            e.Y = Y + e.HomeOffsetY;
        }
    }

    private void UpdateEscorts(double dt, double playerCenterX, Random rng)
    {
        // Ship queens send a new group when the old one is gone
        if (Escorts.All(e => !e.Alive))
        {
            if (Captive != null && State == QueenState.Fighting)
            {
                _respawnTimer += dt;
                if (_respawnTimer >= EscortRespawn)
                {
                    _respawnTimer = 0;
                    SpawnEscorts();
                }
            }
            return;
        }

        // Scouts left on top fly away when the queen is gone
        if (!IsVisible)
        {
            foreach (var e in Escorts.Where(e => e.Alive && e.State == Diver.DiverState.Home))
            {
                e.Y -= 120 * dt;
                if (e.Y < -20) e.Alive = false;
            }
        }
        else
        {
            PlaceEscortsAtHome();

            // Sit still for a while, then dive one by one
            if (State == QueenState.Fighting)
            {
                _escortTimer += dt;
                int shouldHaveLeft = _escortTimer < EscortDelay ? 0 : 1 + (int)((_escortTimer - EscortDelay) / EscortGap);
                int haveLeft = Escorts.Count(e => e.State != Diver.DiverState.Home || !e.Alive);
                if (haveLeft < shouldHaveLeft)
                {
                    // Only scouts that are on screen dive (the queen may be outside the edge)
                    var next = Escorts.FirstOrDefault(e => e.Alive && e.State == Diver.DiverState.Home
                                                          && e.X >= 0 && e.X + e.Width <= GameConfig.Width);
                    if (next != null) StartDive(next, playerCenterX);
                }
            }
        }

        foreach (var e in Escorts.Where(e => e.Alive && e.IsDiving))
            UpdateDive(e, dt);
    }

    private static void StartDive(Diver diver, double playerCenterX)
    {
        diver.State = Diver.DiverState.Diving;
        diver.DiveTime = 0;
        diver.StartX = diver.X;
        diver.StartY = diver.Y;
        diver.TargetX = playerCenterX - diver.Width / 2;
        diver.Swing = diver.StartX < playerCenterX ? -1 : 1;
        diver.HasFired = false;
    }

    // Same curved dive as the scouts at the start of a wave, but they don't come back
    private void UpdateDive(Diver diver, double dt)
    {
        diver.DiveTime += dt;
        double p = diver.DiveTime / EscortDiveTime;

        double endY = GameConfig.Height + 20;
        diver.Y = diver.StartY + (endY - diver.StartY) * p;
        diver.X = diver.StartX + (diver.TargetX - diver.StartX) * p
                  + Math.Sin(p * Math.PI) * 70 * diver.Swing;

        if (!diver.HasFired && p > 0.3)
        {
            diver.HasFired = true;
            NewShots.Add(new Bullet(diver.X + diver.Width / 2, diver.Y + diver.Height, EscortShotSpeed));
        }

        if (p >= 1) diver.Alive = false;
    }

    // ---- Player shots ----

    // Returns true if the shot hit something here (the shot is then used up)
    // craterRadius: size of the hole (bigger for wide crescent shots)
    public bool HandleShot(Hitbox shot, double craterRadius = CraterRadius)
    {
        // Scouts first
        var escort = Escorts.FirstOrDefault(e => e.Alive && e.Hitbox.Intersects(shot));
        if (escort != null)
        {
            PointsEarned += escort.Points;
            NewEffects.Add(new Effect(escort.X, escort.Y, 0.25, escort.Type));
            if (escort.IsDiving)
                NewEffects.Add(new Effect(escort.X - 10, escort.Y - 12, 1.0, escort.Type, $"DOUBLE {escort.Points}"));
            escort.Alive = false;
            return true;
        }

        // The freed ship can't be shot: shots fly straight past it

        if (!IsVisible) return false;

        // Find the first solid cell the shot touches, starting from the bottom (shots fly up)
        int c0 = (int)Math.Floor(shot.X - X), c1 = (int)Math.Ceiling(shot.X + shot.Width - X) - 1;
        int r0 = (int)Math.Floor(shot.Y - Y), r1 = (int)Math.Ceiling(shot.Y + shot.Height - Y) - 1;
        for (int r = r1; r >= r0; r--)
        {
            for (int c = c0; c <= c1; c++)
            {
                if (!IsSolid(r, c)) continue;
                HitCell(r, c, craterRadius);
                return true;
            }
        }

        return false;   // the shot flies through a hole
    }

    private void HitCell(int r, int c, double craterRadius)
    {
        switch (PartAt(r, c))
        {
            case 'e':
                // The eye: the only way to destroy her
                _pupilHp--;
                HitFlash = 0.15;
                NewEffects.Add(new Effect(X + PupilCenterX - 8, Y + PupilCenterY - 5, 0.2, 3));
                if (_pupilHp <= 0) Destroy();
                break;

            case 'w':
                // Armored glass: the shot just sparks
                NewEffects.Add(new Effect(X + c - 6, Y + r, 0.15, 4));
                break;

            case 'r':
                // Armor ring: each piece takes a few hits
                DamageRing(r, c, Math.Max(2, craterRadius * 0.6));
                NewEffects.Add(new Effect(X + c - 6, Y + r, 0.15, 4));
                break;

            default:
                // Body or tentacle: blow a small hole
                Crater(r, c, craterRadius);
                NewEffects.Add(new Effect(X + c - 6, Y + r - 3, 0.15, 2));
                break;
        }
    }

    // Removes body and tentacle cells in a small circle (never the window, ring or eye)
    private void Crater(int row, int col, double radius)
    {
        int rad = (int)Math.Ceiling(radius);
        for (int r = row - rad; r <= row + rad; r++)
            for (int c = col - rad; c <= col + rad; c++)
            {
                if (r < 0 || r >= QueenArt.Height || c < 0 || c >= QueenArt.Width) continue;
                if (PartAt(r, c) != '.') continue;
                if ((r - row) * (r - row) + (c - col) * (c - col) > radius * radius) continue;
                _gone[r, c] = true;
            }
        _runsDirty = true;
    }

    // Weakens the ring around the hit; pieces with no hits left disappear
    private void DamageRing(int row, int col, double radius)
    {
        int rad = (int)Math.Ceiling(radius);
        for (int r = row - rad; r <= row + rad; r++)
            for (int c = col - rad; c <= col + rad; c++)
            {
                if (r < 0 || r >= QueenArt.Height || c < 0 || c >= QueenArt.Width) continue;
                if (PartAt(r, c) != 'r' || _gone[r, c]) continue;
                if (--_ringHp[r, c] <= 0) _gone[r, c] = true;
            }
        _runsDirty = true;
    }

    private void Destroy()
    {
        // Big explosion over the whole body
        var rng = new Random();
        for (int i = 0; i < 10; i++)
        {
            double ex = X + 10 + rng.NextDouble() * (Width - 30);
            double ey = Y + 15 + rng.NextDouble() * 75;
            NewEffects.Add(new Effect(ex, ey, 0.4 + rng.NextDouble() * 0.6, i % 2 == 0 ? 2 : 3));
        }

        // The window breaks and the ship (or the BONUS box) starts to fall
        double fallX = Math.Clamp(X + WindowX + WindowWidth / 2, GameConfig.SidePadding + 25, GameConfig.Width - GameConfig.SidePadding - 25);
        Falling = new FallingShip(Captive, fallX, Y + WindowY + 4);
        State = QueenState.Released;
    }

    // Called by GameWorld when the player touches the falling ship or BONUS box.
    // GameWorld gives the reward (new ship or BonusPoints) when it reads Outcome.
    public void CatchShip()
    {
        if (Falling == null) return;
        Outcome = Falling.IsBonus ? QueenOutcome.BonusWon : QueenOutcome.ShipCaught;
        Falling = null;
        State = QueenState.Done;
    }
}
