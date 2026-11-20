using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceInvaders.Game;

// A space whale in the city defense phase.
// It swims across the screen. Every time it gets across alive it drops one lane.
// In the lowest lane it fires beams down at the cities.
public class Whale
{
    public enum WhaleKind { Red, Blue, Purple, Gold }

    public const double Pixel = 1.7;
    public static double Width => CityDefense.WhaleSprite.Width * Pixel;
    public static double Height => CityDefense.WhaleSprite.Height * Pixel;

    public WhaleKind Kind { get; }
    public double X { get; set; }
    public int Lane { get; set; }          // 0 = top, 3 = lowest (firing lane)
    public int Direction { get; set; }     // 1 = right, -1 = left
    public double Speed { get; }
    public int Points { get; }
    public double BeamTimer { get; set; }
    public double HoverTimer { get; set; }  // > 0 while the whale stands still and fires at a city
    public double? TargetX { get; set; }    // where it will stop next (lowest lane only)
    public int LowPasses { get; set; }      // passes made in the lowest lane; after 2 it escapes
    public int ShieldHits { get; set; }     // hits the bubble shield can still take (0 = no shield)

    public double Y => CityDefense.LaneY[Lane] - Height / 2;
    public double CenterX => X + Width / 2;
    public Hitbox Hitbox => new(X, Y, Width, Height);

    public Whale(WhaleKind kind, int direction, double speed, int points)
    {
        Kind = kind;
        Direction = direction;
        Speed = speed;
        Points = points;
        X = direction > 0 ? -Width : GameConfig.Width;
    }
}

// A shot from one of the three cannons. Flies the way the barrel pointed.
public class CannonShot
{
    public const double Size = 2.5;

    public double X { get; private set; }
    public double Y { get; private set; }
    public double SpeedX { get; }
    public double SpeedY { get; }
    public int Cannon { get; }            // which cannon fired it (each cannon has one shot at a time)

    public Hitbox Hitbox => new(X - Size / 2, Y - Size / 2, Size, Size);

    public CannonShot(int cannon, double x, double y, double speedX, double speedY)
    {
        Cannon = cannon;
        X = x;
        Y = y;
        SpeedX = speedX;
        SpeedY = speedY;
    }

    public void Update(double dt)
    {
        X += SpeedX * dt;
        Y += SpeedY * dt;
    }

    public bool IsOffScreen => Y < 0 || X < 0 || X > GameConfig.Width;
}

// The aliens the whales drop: one every time a whale reaches a side of the screen.
// They wait at the top and build up one by one (dim, can't be hit).
// When all the whales are gone they wake up and march down towards the cities.
public class Raiders
{
    public const double BuildTime = 2.5;
    public const int MaxCount = 20;
    private const double SpacingX = 24;
    private const double SpacingY = 16;
    private const double TopY = 22;
    private const double StepX = 6;
    private const double StepDown = 18;
    private const int PerRow = 10;

    // Fill each row from the middle and outwards
    private static readonly int[] SlotOrder = { 4, 5, 3, 6, 2, 7, 1, 8, 0, 9 };

    private readonly int _level;
    private readonly Dictionary<Alien, double> _buildLeft = new();
    private int _direction = 1;
    private double _stepTimer;

    public List<Alien> Aliens { get; } = new();
    public bool IsActive { get; private set; }
    public bool IsFull => Aliens.Count >= MaxCount;
    public int Frame { get; private set; }

    public IEnumerable<Alien> Alive => Aliens.Where(a => a.Alive);
    public int AliveCount => Aliens.Count(a => a.Alive);

    public Raiders(int level) => _level = level;

    // 0 -> 1 while the alien appears
    public double BuildProgress(Alien alien) => 1 - _buildLeft[alien] / BuildTime;

    // A whale dropped a new alien: it starts to build up in the next free spot
    public void Add()
    {
        if (IsFull || IsActive) return;

        int index = Aliens.Count;
        int row = index / PerRow;
        int col = SlotOrder[index % PerRow];
        double rowStart = (GameConfig.Width - (PerRow - 1) * SpacingX) / 2 - 8;
        var alien = new Alien(index % 3, rowStart + col * SpacingX, TopY + row * SpacingY);

        Aliens.Add(alien);
        _buildLeft[alien] = BuildTime;
    }

    // All whales are gone: the aliens wake up
    public void Activate()
    {
        IsActive = true;
        foreach (var alien in Aliens) _buildLeft[alien] = 0;
    }

    public void Update(double dt)
    {
        foreach (var alien in Aliens)
            _buildLeft[alien] = Math.Max(0, _buildLeft[alien] - dt);

        if (!IsActive || AliveCount == 0) return;

        // They keep marching sideways and stepping down all the way to the ground
        var marching = Alive.ToList();
        if (marching.Count == 0) return;

        // Fewer left = faster, like the fleet
        double interval = Math.Max(0.025, Math.Max(0.05, 0.09 - _level * 0.005) * (0.4 + 0.6 * AliveCount / Aliens.Count));
        _stepTimer += dt;
        if (_stepTimer < interval) return;
        _stepTimer = 0;
        Frame = 1 - Frame;

        double left = marching.Min(a => a.X);
        double right = marching.Max(a => a.X + a.Width);
        bool hitsEdge = (_direction > 0 && right + StepX > GameConfig.Width - GameConfig.SidePadding)
                     || (_direction < 0 && left - StepX < GameConfig.SidePadding);

        if (hitsEdge)
        {
            foreach (var alien in marching) alien.Y += StepDown;
            _direction = -_direction;
        }
        else
        {
            foreach (var alien in marching) alien.X += StepX * _direction;
        }
    }

    // Only the lowest alien in each column can shoot
    public Alien? PickShooter(Random rng)
    {
        var shooters = Alive
            .GroupBy(a => Math.Round(a.X))
            .Select(column => column.OrderByDescending(a => a.Y).First())
            .ToList();
        return shooters.Count == 0 ? null : shooters[rng.Next(shooters.Count)];
    }
}

// Part 3 of every wave: defend the 5 cities with 3 fixed cannons.
// The cities are owned by GameWorld so their damage stays between waves.
public class CityDefense
{
    // Heights of the 4 lanes the whales swim in
    public static readonly double[] LaneY = { 60, 110, 160, 210 };
    public const int LowestLane = 3;

    private const double ShotSpeed = 300;
    public const double MaxAim = 60 * Math.PI / 180;      // barrels turn up to 60 degrees each way
    private const double AimSpeed = 100 * Math.PI / 180;  // degrees per second while the key is held
    public const double BarrelLength = 7;
    private const double BeamSpeed = 200;
    private const double RaiderShotSpeed = 110;
    private const int LowPassesBeforeEscape = 2;
    private const int ShieldStartLevel = 20;   // whales get bubble shields from this wave (not the gold one)

    // The three cannons. They all turn together and all fire at once.
    public static readonly double[] CannonX = { 40, 267, 600 };
    public static double CannonY => GameConfig.GroundY - 6;      // top of the cannon base = where the barrel starts

    public static readonly Sprite WhaleSprite = new(
        "##..................",
        ".##.....########....",
        "..##..############..",
        "...#############.##.",
        ".###################",
        "##...###+++++++++##.",
        ".......##++++++##...",
        "....................");
    public static readonly Sprite WhaleSpriteLeft = WhaleSprite.Mirrored();

    // The cannon base. The barrel is drawn on top, turned to the aim angle.
    public static readonly Sprite CannonBase = new(
        "...####...",
        "..######..",
        ".########.",
        "##########");

    private readonly List<City> _cities;
    private readonly int _level;
    private readonly int _totalWhales;
    private readonly int _maxOnScreen;
    private int _spawned;
    private double _spawnTimer = 0.5;
    private double _raiderFireTimer = 1.0;

    public List<Whale> Whales { get; } = new();
    public List<CannonShot> Shots { get; } = new();
    public double Aim { get; private set; }         // barrel angle: 0 = straight up, negative = left
    public List<Bullet> Beams { get; } = new();
    public Raiders Raiders { get; }                 // the aliens the whales drop
    public int Escaped { get; private set; }        // whales that got away

    // Filled during Update, collected by GameWorld every frame
    public int PointsEarned { get; private set; }
    public List<Effect> NewEffects { get; } = new();

    public bool WhalesDone => _spawned >= _totalWhales && Whales.Count == 0;
    public bool IsCleared => WhalesDone && Raiders.IsActive && Raiders.AliveCount == 0 && Beams.Count == 0;
    public bool AllCitiesDestroyed => _cities.All(c => c.IsDestroyed);
    public int WhalesLeft => _totalWhales - _spawned + Whales.Count;

    public CityDefense(int level, List<City> cities)
    {
        _level = level;
        _cities = cities;
        _totalWhales = Math.Min(8 + (level - 1) * 2, 24);
        _maxOnScreen = Math.Min(2 + (level - 1) / 2, 4);
        Raiders = new Raiders(level);
    }

    public void Update(double dt, InputState input, Random rng)
    {
        PointsEarned = 0;
        NewEffects.Clear();

        FireCannons(input, dt);
        UpdateShots(dt);
        SpawnWhales(dt, rng);
        UpdateWhales(dt, rng);
        UpdateRaiders(dt, rng);
        UpdateBeams(dt, rng);
    }

    private void UpdateRaiders(double dt, Random rng)
    {
        Raiders.Update(dt);

        // All whales gone: the waiting aliens attack
        if (WhalesDone && !Raiders.IsActive)
        {
            Raiders.Activate();
            if (Raiders.AliveCount > 0)
                NewEffects.Add(new Effect(GameConfig.Width / 2 - 70, 150, 2.0, 5, "THE ALIENS ATTACK!"));
            return;
        }
        if (!Raiders.IsActive || Raiders.AliveCount == 0) return;

        // An alien that runs into a shield or a city blows itself up and blasts a hole.
        // The others keep marching and blast their way further in. On the ground they explode too.
        foreach (var alien in Raiders.Alive.ToList())
        {
            var city = _cities.FirstOrDefault(c => c.Impact(alien.Hitbox, out _));
            bool hitGround = alien.Y + alien.Height >= GameConfig.GroundY;
            if (city == null && !hitGround) continue;

            alien.Alive = false;
            NewEffects.Add(new Effect(alien.X, alien.Y + 2, 0.5, 4));
            if (city != null && city.IsDestroyed) AddCityExplosion(city);
        }

        // Shooting down at the cities
        _raiderFireTimer -= dt;
        if (_raiderFireTimer <= 0)
        {
            _raiderFireTimer = Math.Max(0.3, 0.9 - _level * 0.05) * (0.6 + rng.NextDouble() * 0.8);
            var shooter = Raiders.PickShooter(rng);
            if (shooter != null)
                Beams.Add(new Bullet(shooter.X + shooter.Width / 2, shooter.Y + shooter.Height, RaiderShotSpeed));
        }
    }

    private void FireCannons(InputState input, double dt)
    {
        // Hold left/right to turn the barrels
        if (input.Left) Aim -= AimSpeed * dt;
        if (input.Right) Aim += AimSpeed * dt;
        Aim = Math.Clamp(Aim, -MaxAim, MaxAim);

        if (!input.FirePressed) return;

        // All three fire, but each cannon only has one shot in the air at a time
        double dirX = Math.Sin(Aim);
        double dirY = -Math.Cos(Aim);
        for (int cannon = 0; cannon < CannonX.Length; cannon++)
        {
            if (Shots.Any(s => s.Cannon == cannon)) continue;

            double x = CannonX[cannon] + dirX * BarrelLength;
            double y = CannonY + dirY * BarrelLength;
            Shots.Add(new CannonShot(cannon, x, y, dirX * ShotSpeed, dirY * ShotSpeed));
        }
    }

    private void UpdateShots(double dt)
    {
        for (int i = Shots.Count - 1; i >= 0; i--)
        {
            var shot = Shots[i];
            shot.Update(dt);

            if (shot.IsOffScreen)
            {
                Shots.RemoveAt(i);
                continue;
            }

            // The aliens can only be hit after they wake up
            var alien = Raiders.IsActive
                ? Raiders.Alive.FirstOrDefault(a => a.Hitbox.Intersects(shot.Hitbox))
                : null;
            if (alien != null)
            {
                Shots.RemoveAt(i);
                alien.Alive = false;
                PointsEarned += alien.Points;
                NewEffects.Add(new Effect(alien.X, alien.Y, 0.25, alien.Type));
                continue;
            }

            var whale = Whales.FirstOrDefault(w => w.Hitbox.Intersects(shot.Hitbox));
            if (whale == null) continue;

            Shots.RemoveAt(i);

            // Shield: the shot only weakens the bubble
            if (whale.ShieldHits > 0)
            {
                whale.ShieldHits--;
                NewEffects.Add(new Effect(shot.X - 6, shot.Y - 4, 0.15, 4));
                continue;
            }

            if (whale.Kind == Whale.WhaleKind.Gold)
            {
                // The golden whale takes every whale on screen with it
                foreach (var w in Whales.ToList()) KillWhale(w);
            }
            else
            {
                KillWhale(whale);
            }
        }
    }

    private void KillWhale(Whale whale)
    {
        int points = whale.Points;
        PointsEarned += points;
        Whales.Remove(whale);

        NewEffects.Add(new Effect(whale.X + 6, whale.Y, 0.3, 3));
        NewEffects.Add(new Effect(whale.X, whale.Y - 12, 0.8, 5, points.ToString()));
    }

    private void SpawnWhales(double dt, Random rng)
    {
        if (_spawned >= _totalWhales || Whales.Count >= _maxOnScreen) return;

        _spawnTimer -= dt;
        if (_spawnTimer > 0) return;
        _spawnTimer = 1.0 + rng.NextDouble() * 1.2;

        int direction = rng.Next(2) == 0 ? 1 : -1;
        var whale = MakeWhale(direction, rng);

        // From wave 20 every whale except the golden one has a bubble shield, as strong as the divers' bubbles
        if (_level >= ShieldStartLevel && whale.Kind != Whale.WhaleKind.Gold)
            whale.ShieldHits = DiverSquad.BubbleHits;

        Whales.Add(whale);
        _spawned++;
    }

    private Whale MakeWhale(int direction, Random rng)
    {
        double roll = rng.NextDouble();

        // A rare golden whale from wave 2
        if (_level >= 2 && roll < 0.06)
            return new Whale(Whale.WhaleKind.Gold, direction, 70, 500);

        // Purple (very fast) from wave 3
        if (_level >= 3 && roll < 0.25)
            return new Whale(Whale.WhaleKind.Purple, direction, 105 + _level * 6, 300);

        if (roll < 0.5)
            return new Whale(Whale.WhaleKind.Blue, direction, 75 + _level * 5, 200);

        return new Whale(Whale.WhaleKind.Red, direction, 45 + _level * 4, 100);
    }

    private void UpdateWhales(double dt, Random rng)
    {
        const double HoverTime = 1.2;
        const double BeamInterval = 0.12;

        foreach (var whale in Whales.ToList())
        {
            // Standing still above a city and firing: the beams hit the same spot and drill through
            if (whale.HoverTimer > 0)
            {
                whale.HoverTimer -= dt;
                whale.BeamTimer -= dt;
                if (whale.BeamTimer <= 0)
                {
                    Beams.Add(new Bullet(whale.CenterX, whale.Y + Whale.Height, BeamSpeed));
                    whale.BeamTimer = BeamInterval;
                }
                if (whale.HoverTimer <= 0) whale.TargetX = PickTarget(whale, rng);
                continue;
            }

            double oldCenter = whale.CenterX;
            whale.X += whale.Speed * whale.Direction * dt;

            // Got across: turn around one lane lower
            bool offRight = whale.Direction > 0 && whale.X > GameConfig.Width;
            bool offLeft = whale.Direction < 0 && whale.X + Whale.Width < 0;
            if (offRight || offLeft)
            {
                // Every time a whale reaches a side it drops one alien
                Raiders.Add();

                // Two passes in the lowest lane: the whale escapes
                if (whale.Lane == LowestLane && ++whale.LowPasses >= LowPassesBeforeEscape)
                {
                    Whales.Remove(whale);
                    Escaped++;

                    // Show it at the edge where it left
                    double textX = offRight ? GameConfig.Width - 95 : 6;
                    NewEffects.Add(new Effect(textX, whale.Y, 1.5, 3, "ESCAPED!"));
                    continue;
                }

                whale.Direction = -whale.Direction;
                if (whale.Lane < LowestLane) whale.Lane++;
                if (whale.Lane == LowestLane) whale.TargetX = PickTarget(whale, rng);
                continue;
            }

            // Lowest lane: stop when the target city is reached
            if (whale.Lane == LowestLane && whale.TargetX is double target)
            {
                bool passed = whale.Direction > 0 ? oldCenter < target && whale.CenterX >= target
                                                  : oldCenter > target && whale.CenterX <= target;
                if (passed)
                {
                    whale.HoverTimer = HoverTime;
                    whale.BeamTimer = 0.2;   // short warning before the first beam
                    whale.TargetX = null;
                }
            }
        }
    }

    // Next living city ahead of the whale, with a random spot on it
    private double? PickTarget(Whale whale, Random rng)
    {
        var ahead = _cities
            .Where(c => !c.IsDestroyed && (c.CenterX - whale.CenterX) * whale.Direction > 20)
            .OrderBy(c => Math.Abs(c.CenterX - whale.CenterX))
            .FirstOrDefault();
        if (ahead == null) return null;
        return ahead.CenterX + (rng.NextDouble() * 2 - 1) * 14;
    }

    private void AddCityExplosion(City city)
    {
        for (int k = 0; k < 4; k++)
            NewEffects.Add(new Effect(city.CenterX - 16 + k * 8, city.BottomY - 14 - (k % 2) * 6, 1.0, k % 2 == 0 ? 3 : 4));
    }

    private void UpdateBeams(double dt, Random rng)
    {
        for (int i = Beams.Count - 1; i >= 0; i--)
        {
            var beam = Beams[i];
            beam.Update(dt);

            if (beam.IsOffScreen)
            {
                Beams.RemoveAt(i);
                continue;
            }

            foreach (var city in _cities)
            {
                if (!city.TryHit(beam.Hitbox, rng, out bool exploded)) continue;

                Beams.RemoveAt(i);
                if (exploded) AddCityExplosion(city);
                break;
            }
        }
    }
}