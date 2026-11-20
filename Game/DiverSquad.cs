using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceInvaders.Game;

public enum ShieldType { None, Bubble, Armor }

// One alien in the diving squad
public class Diver
{
    public enum DiverState { Home, Diving, Returning }

    public int Type { get; }
    public double HomeOffsetX { get; }   // place in the pyramid, relative to the squad's center
    public double HomeOffsetY { get; }

    public double X { get; set; }
    public double Y { get; set; }
    public bool Alive { get; set; } = true;
    public DiverState State { get; set; } = DiverState.Home;
    public ShieldType Shield { get; set; } = ShieldType.None;
    public int ShieldHits { get; set; }   // hits the shield can still take

    // Dive path
    public double DiveTime { get; set; }
    public double StartX { get; set; }
    public double StartY { get; set; }
    public double TargetX { get; set; }
    public int Swing { get; set; }        // 1 or -1: which way the curve bends
    public bool HasFired { get; set; }

    public Diver(int type, double homeOffsetX, double homeOffsetY)
    {
        Type = type;
        HomeOffsetX = homeOffsetX;
        HomeOffsetY = homeOffsetY;
    }

    public Sprite[] Frames => Type switch
    {
        0 => Sprites.AlienA,
        1 => Sprites.AlienB,
        _ => Sprites.AlienC,
    };

    public double Width => Frames[0].Width * Sprites.AlienPixel;
    public double Height => Frames[0].Height * Sprites.AlienPixel;
    public Hitbox Hitbox => new(X, Y, Width, Height);

    public bool IsDiving => State == DiverState.Diving;

    // Same points as in the fleet, but double while diving
    public int Points
    {
        get
        {
            int basePoints = Type switch { 0 => 30, 1 => 20, _ => 10 };
            return IsDiving ? basePoints * 2 : basePoints;
        }
    }
}

// The first part of every wave: a pyramid of aliens that sways at the top
// and sends aliens diving down at the player one by one.
// Wave 1 has rows of 5, 4, 3. Each new wave adds a wider row on top (6, 5, 4, 3 ...).
// From wave 20: bubble shields on the pyramid and an armored bottom row of 6.
public class DiverSquad
{
    private const double SpacingX = 26;
    private const double SpacingY = 20;
    private const double TopY = 50;
    private const double ReturnSpeed = 90;     // pixels per second when flying back to the pyramid
    private const int SmallestRow = 3;
    private const int MaxTopRow = 9;

    // ---- Shields ----
    private const int ShieldStartLevel = 20;   // first wave with shields
    private const int ArmorRowSize = 6;        // armored bottom row from wave 20
    public const int BubbleHits = 3;           // hits a bubble takes before it pops (then 1 more kills the alien)
    public const int ArmorHits = 1;            // angled hits the armor takes (the last one also kills the alien)

    // ---- Difficulty tuning ----
    private const double OppositeSideChance = 0.5; // share of dives that go to the mirror side instead of at the player
    private const double StartDiveGap = 2.6;       // seconds between dives on wave 1 (on average)
    private const double DiveGapPerLevel = 0.25;   // how much shorter the gap gets each wave (was 0.35)
    private const double MinDiveGap = 1.2;         // shortest gap on high waves (was 0.6)
    private const int MaxDivers = 3;               // most aliens diving at the same time (was 4)

    private readonly int _level;
    private double _time;
    private double _diveTimer;
    private double _frameTimer;

    public List<Diver> Divers { get; } = new();
    public int Frame { get; private set; }

    // Bullets fired this frame. GameWorld collects them after Update.
    public List<Bullet> NewShots { get; } = new();

    public DiverSquad(int level)
    {
        _level = level;

        bool shields = level >= ShieldStartLevel;
        int topRow = Math.Min(4 + level, MaxTopRow); // wave 1 = 5, wave 2 = 6 ...

        // Row sizes from top to bottom. With shields the row of 3 is swapped for an armored row of 6.
        var rows = new List<int>();
        int smallest = shields ? SmallestRow + 1 : SmallestRow;
        for (int n = topRow; n >= smallest; n--) rows.Add(n);
        if (shields) rows.Add(ArmorRowSize);

        int rowCount = rows.Count;
        for (int row = 0; row < rowCount; row++)
        {
            int count = rows[row];
            int type = row == 0 ? 0 : row < rowCount - 1 ? 1 : 2; // top row = 30p, bottom row = 10p
            double rowWidth = (count - 1) * SpacingX;

            for (int i = 0; i < count; i++)
            {
                var diver = new Diver(type, -rowWidth / 2 + i * SpacingX, row * SpacingY);
                diver.Shield = ShieldFor(row, i, rowCount);
                diver.ShieldHits = diver.Shield switch
                {
                    ShieldType.Bubble => BubbleHits,
                    ShieldType.Armor => ArmorHits,
                    _ => 0,
                };
                Divers.Add(diver);
            }
        }

        ResetDiveTimer(new Random());
        PlaceAtHome();
    }

    // Which shield an alien gets from its place in the pyramid
    private ShieldType ShieldFor(int row, int col, int rowCount)
    {
        if (_level < ShieldStartLevel) return ShieldType.None;
        if (row == rowCount - 1) return ShieldType.Armor;
        if (_level == ShieldStartLevel)                   // wave 20: every other alien, to learn it
            return (row + col) % 2 == 0 ? ShieldType.Bubble : ShieldType.None;
        return ShieldType.Bubble;
    }

    // A player shot hit this diver. Returns true if the diver dies.
    // Bubble: takes BubbleHits hits, then the next hit kills.
    // Armor: straight hits bounce off, the last angled hit breaks it and kills.
    public static bool TakeHit(Diver diver, bool angled)
    {
        switch (diver.Shield)
        {
            case ShieldType.Bubble:
                diver.ShieldHits--;
                if (diver.ShieldHits <= 0) diver.Shield = ShieldType.None;
                return false;
            case ShieldType.Armor:
                if (!angled) return false;
                diver.ShieldHits--;
                if (diver.ShieldHits > 0) return false;
                diver.Shield = ShieldType.None;
                return true;
            default:
                return true;
        }
    }

    // Difficulty per wave. Wave 1 is slow and gentle, then it speeds up.
    private double DiveDuration => Math.Max(2.5, 4.0 - (_level - 1) * 0.4);      // seconds for one dive (lower = faster), never faster than 2.5
    private double DiveShotSpeed => Math.Min(190, 100 + (_level - 1) * 15);      // speed of the bullet they drop
    private int MaxDivingAtOnce => Math.Min(_level, MaxDivers);                   // wave 1 = one at a time

    public IEnumerable<Diver> Alive => Divers.Where(d => d.Alive);
    public int AliveCount => Divers.Count(d => d.Alive);
    public bool IsCleared => AliveCount == 0;

    // Center of the pyramid. It sways slowly from side to side.
    private double CenterX => GameConfig.Width / 2 + Math.Sin(_time * 0.7) * 60;

    public void Update(double dt, double playerCenterX, Random rng)
    {
        NewShots.Clear();
        if (IsCleared) return;

        _time += dt;

        // Walking animation
        _frameTimer += dt;
        if (_frameTimer > 0.4)
        {
            _frameTimer = 0;
            Frame = 1 - Frame;
        }

        // Start a new dive now and then
        _diveTimer -= dt;
        if (_diveTimer <= 0)
        {
            ResetDiveTimer(rng);
            StartDive(playerCenterX, rng);
        }

        foreach (var diver in Alive)
        {
            switch (diver.State)
            {
                case Diver.DiverState.Home:
                    diver.X = CenterX + diver.HomeOffsetX - diver.Width / 2;
                    diver.Y = TopY + diver.HomeOffsetY;
                    break;

                case Diver.DiverState.Diving:
                    UpdateDive(diver, dt);
                    break;

                case Diver.DiverState.Returning:
                    UpdateReturn(diver, dt);
                    break;
            }
        }
    }

    // Returns the diver hit by a shot, or null
    public Diver? HitTest(Hitbox shot) => Alive.FirstOrDefault(d => d.Hitbox.Intersects(shot));

    // Pick a random alien that is sitting in the pyramid and send it down
    private void StartDive(double playerCenterX, Random rng)
    {
        if (Alive.Count(d => d.IsDiving) >= MaxDivingAtOnce) return;

        var candidates = Alive.Where(d => d.State == Diver.DiverState.Home).ToList();
        if (candidates.Count == 0) return;

        var diver = candidates[rng.Next(candidates.Count)];
        diver.State = Diver.DiverState.Diving;
        diver.DiveTime = 0;
        diver.StartX = diver.X;
        diver.StartY = diver.Y;

        // Half dive at the player, half at the mirror side of the screen
        double targetCenter = rng.NextDouble() < OppositeSideChance
            ? GameConfig.Width - playerCenterX
            : playerCenterX;
        diver.TargetX = targetCenter - diver.Width / 2;
        diver.Swing = diver.StartX < targetCenter ? -1 : 1;
        diver.HasFired = false;
    }

    // Curved path from the pyramid down past the player
    private void UpdateDive(Diver diver, double dt)
    {
        diver.DiveTime += dt;
        double p = diver.DiveTime / DiveDuration; // 0 = start, 1 = below the screen

        double endY = GameConfig.Height + 20;
        diver.Y = diver.StartY + (endY - diver.StartY) * p;
        diver.X = diver.StartX + (diver.TargetX - diver.StartX) * p
                  + Math.Sin(p * Math.PI) * 70 * diver.Swing;

        // Fire once on the way down
        if (!diver.HasFired && p > 0.3)
        {
            diver.HasFired = true;
            NewShots.Add(new Bullet(diver.X + diver.Width / 2, diver.Y + diver.Height, DiveShotSpeed));
        }

        // Missed: come back in from the top
        if (p >= 1)
        {
            diver.State = Diver.DiverState.Returning;
            diver.X = CenterX + diver.HomeOffsetX - diver.Width / 2;
            diver.Y = -diver.Height;
        }
    }

    // Fly straight back down to its place in the pyramid
    private void UpdateReturn(Diver diver, double dt)
    {
        double homeX = CenterX + diver.HomeOffsetX - diver.Width / 2;
        double homeY = TopY + diver.HomeOffsetY;

        diver.X = homeX;
        diver.Y += ReturnSpeed * dt;

        if (diver.Y >= homeY)
        {
            diver.Y = homeY;
            diver.State = Diver.DiverState.Home;
        }
    }

    private void PlaceAtHome()
    {
        foreach (var diver in Divers)
        {
            diver.X = CenterX + diver.HomeOffsetX - diver.Width / 2;
            diver.Y = TopY + diver.HomeOffsetY;
        }
    }

    // Shorter gaps between dives on higher waves and when few aliens are left
    private void ResetDiveTimer(Random rng)
    {
        double baseTime = Math.Max(MinDiveGap, StartDiveGap - (_level - 1) * DiveGapPerLevel);
        if (AliveCount > 0 && AliveCount <= 3) baseTime *= 0.6;
        _diveTimer = baseTime * (0.6 + rng.NextDouble() * 0.8);
    }
}