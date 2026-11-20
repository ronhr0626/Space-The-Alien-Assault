using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceInvaders.Game;

// All the game rules. Knows nothing about drawing or windows.
// Every wave has three parts: a diving squad (Squad), the marching fleet (Fleet),
// and then the city defense (Defense) with the 5 cities and 3 cannons.
public class GameWorld
{
    private const double PlayerShotSpeed = -320;
    private const double AlienShotSpeed = 120;
    private const double RespawnTime = 0.8;
    private const double GameOverDelay = 1.5;
    private const double BannerTime = 2.0;
    private const int CityCount = 5;
    private const int CityRebuildEvery = 3000;   // points needed to rebuild a destroyed city
    private const int IntactCityBonus = 500;
    private const int DamagedCityBonus = 100;

    // Test: which wave a new game starts on (1 = normal)
    private const int StartWave = 1;

    // Test mode "dotnet run -- queen": start on this wave, with the ship you would normally have there
    private const int QueenTestWave = 12;
    private static Sprite QueenTestShip => Sprites.ShipForWave(QueenTestWave);

    // More queens on high waves (they share the belt), and the scouts are split between them
    private static int QueenCount(int wave) => wave >= 25 ? 3 : wave >= 15 ? 2 : 1;
    private const int MaxScoutsTotal = 12;

    // The queen at the end of these waves holds your next ship. All other queens drop a BONUS:
    // 2 bonus waves, ship, 3 bonus waves, ship, 4 bonus waves, last ship.
    private static bool IsShipWave(int wave) => wave == 3 || wave == 7 || wave == 12;

    // Beams: where the shots leave each ship, measured from its left edge
    private static readonly double[] TwinGunX = { 3 * Sprites.PlayerPixel, 15 * Sprites.PlayerPixel };
    private static readonly double[] TripleGunX = { 3 * Sprites.PlayerPixel, 12 * Sprites.PlayerPixel, 21 * Sprites.PlayerPixel };
    private static readonly double[] QuadGunX = { 3 * Sprites.PlayerPixel, 12 * Sprites.PlayerPixel, 18 * Sprites.PlayerPixel, 27 * Sprites.PlayerPixel };

    // After the beams: ship 4 switches to crescent waves, 2 in a V from wave 14, 3 in a fan from wave 20
    private const int CrescentStartWave = 14;
    private static int CrescentsPerVolley(int wave) => wave >= 20 ? 3 : 2;
    private const double CrescentSpread = 0.12;   // sideways drift of the outer crescents

    // An extra life every 2 waves (only if you have lost one, max 3)
    private const int ExtraLifeEveryWaves = 2;

    private const string ScoutsBanner = "SCOUTS ARRIVED";
    private const string FleetBanner = "FLEET ARRIVED";
    private const string MothershipsBanner = "MOTHERSHIPS ARRIVED";

    private readonly Random _rng = new();
    private double _respawnTimer;    // > 0 while the player is exploding
    private double _gameOverTimer;   // > 0 while the last explosion plays
    private double _alienFireTimer;
    private double _ufoTimer;
    private int _diversShot;          // divers shot this wave, used to build the bunkers
    private int _nextCityRebuild = CityRebuildEvery;
    private readonly Queue<string> _bannerQueue = new();   // banners shown one after another

    public Player Player { get; } = new();
    public DiverSquad? Squad { get; private set; }    // part 1 of the wave (null when done)
    public AlienFleet? Fleet { get; private set; }    // part 2 of the wave (null until the squad is cleared)
    public CityDefense? Defense { get; private set; } // part 3 of the wave (null until the fleet is cleared)
    public List<QueenBoss> Queens { get; } = new();   // part 4: the jellyfish queen(s), empty when not in that part
    public List<City> Cities { get; } = new();        // kept for the whole game, damage stays between waves
    public List<Bunker> Bunkers { get; } = new();
    public List<Bullet> PlayerShots { get; } = new(); // the beams: 1 (X-Fighter), 2, 3 or 4 per volley
    public List<Crescent> Crescents { get; } = new(); // crescent waves (ship 4 from wave 14)
    private double _fireCooldown;
    private readonly HashSet<Crescent> _straightCrescents = new(); // the middle crescent (no drift) bounces off armor
    public List<Bullet> AlienShots { get; } = new();
    public Ufo? Ufo { get; private set; }
    public List<Effect> Effects { get; } = new();

    public int Score { get; private set; }
    public int Lives { get; private set; } = GameConfig.StartLives;
    public int Level { get; private set; } = StartWave;
    public bool IsOver { get; private set; }

    // Big text in the middle of the screen ("WAVE 2"), shown while BannerTimer > 0
    public string BannerText { get; private set; } = "GET READY";
    public double BannerTimer { get; private set; } = BannerTime;

    // How much of the bunkers is built (0 to 1). Grows while you shoot divers in part 1.
    public double ShieldBuild => Squad == null || Squad.Divers.Count == 0
        ? 0
        : (double)_diversShot / Squad.Divers.Count;

    public bool PlayerVisible => _respawnTimer <= 0 && _gameOverTimer <= 0 && !IsOver && Defense == null;

    public int CitiesStanding => Cities.Count(c => !c.IsDestroyed);

    public GameWorld()
    {
        // Pick the ship for the first wave and put it in the middle
        Sprites.CurrentPlayer = Sprites.ShipForWave(Level);
        Player.Reset();

        Squad = new DiverSquad(Level);
        ResetUfoTimer();
        ResetAlienFireTimer();

        // 5 cities spread over the ground, with room for the cannons between them
        for (int i = 0; i < CityCount; i++)
            Cities.Add(new City(110 + i * 105, GameConfig.GroundY - 3));

        // "GET READY" first (or "WAVE 12" when starting later), then the scouts
        ShowBanners(Level > 1 ? $"WAVE {Level}" : "GET READY", ScoutsBanner);

        // Test mode: jump straight to the city defense
        if (GameConfig.CityOnly) StartCityPhase();

        // Test mode: only the jellyfish queens (dotnet run -- queen), from QueenTestWave with QueenTestShip
        if (GameConfig.QueenOnly)
        {
            Level = QueenTestWave;
            Sprites.CurrentPlayer = QueenTestShip;
            Player.Reset();
            StartQueenPhase();
            ShowBanners($"WAVE {Level}", "QUEEN ARRIVED");
        }
    }

    public void Update(double dt, InputState input)
    {
        if (IsOver) return;

        UpdateEffects(dt);

        // Last explosion before game over
        if (_gameOverTimer > 0)
        {
            _gameOverTimer -= dt;
            if (_gameOverTimer <= 0) IsOver = true;
            return;
        }

        // "GET READY" / "WAVE 2": everything waits
        if (BannerTimer > 0)
        {
            BannerTimer -= dt;
            if (BannerTimer <= 0 && _bannerQueue.Count > 0)
            {
                BannerText = _bannerQueue.Dequeue();
                BannerTimer = BannerTime;
            }
            return;
        }

        // Player is exploding: everything waits, then the ship comes back
        if (_respawnTimer > 0)
        {
            _respawnTimer -= dt;
            if (_respawnTimer <= 0) Player.Reset();
            return;
        }

        // Part 4: the jellyfish queen
        if (Queens.Count > 0)
        {
            UpdateQueenPhase(dt, input);
            return;
        }

        // Part 3: the city defense has its own controls (three cannons)
        if (Defense != null)
        {
            UpdateDefense(dt, input);
            return;
        }

        UpdatePlayer(dt, input);
        UpdatePlayerShots(dt);

        if (Squad != null) UpdateSquad(dt);
        else UpdateFleet(dt);
        if (_gameOverTimer > 0 || _respawnTimer > 0) return; // the player was hit or the aliens landed

        UpdateAlienShots(dt);
        if (Fleet != null) UpdateUfo(dt);

        // Squad gone -> the fleet arrives. Fleet gone -> defend the cities.
        if (Squad != null && Squad.IsCleared) StartFleetPhase();
        else if (Fleet != null && Fleet.IsCleared) StartCityPhase();
    }

    // Shows the first text now and queues the rest, each for BannerTime seconds
    private void ShowBanners(params string[] texts)
    {
        _bannerQueue.Clear();
        if (texts.Length == 0) return;

        BannerText = texts[0];
        BannerTimer = BannerTime;
        for (int i = 1; i < texts.Length; i++)
            _bannerQueue.Enqueue(texts[i]);
    }

    private void UpdateDefense(double dt, InputState input)
    {
        if (Defense == null) return;

        Defense.Update(dt, input, _rng);
        Score += Defense.PointsEarned;
        Effects.AddRange(Defense.NewEffects);

        // All cities gone: the game is lost
        if (Defense.AllCitiesDestroyed)
        {
            Lives = 0;
            _bannerQueue.Clear();
            BannerText = "THE CITIES HAVE FALLEN";
            BannerTimer = GameOverDelay + 1.0;
            _gameOverTimer = GameOverDelay + 1.0;
            return;
        }

        if (Defense.IsCleared) EndCityPhase();
    }

    private bool UsesCrescents => Sprites.CurrentPlayer == Sprites.PlayerQuad && Level >= CrescentStartWave;

    private void UpdatePlayer(double dt, InputState input)
    {
        Player.Update(dt, input);
        _fireCooldown = Math.Max(0, _fireCooldown - dt);
        if (!input.Fire) return;

        if (!UsesCrescents)
        {
            // The classic way: a new volley only when the previous one is gone
            if (PlayerShots.Count > 0) return;

            double y = Player.Y - Bullet.Height;
            var ship = Sprites.CurrentPlayer;
            double[] guns = ship == Sprites.PlayerQuad ? QuadGunX
                          : ship == Sprites.PlayerTriple ? TripleGunX
                          : ship == Sprites.PlayerTwin ? TwinGunX
                          : new[] { Player.Width / 2 };   // X-Fighter: one shot from the middle
            foreach (double gx in guns)
                PlayerShots.Add(new Bullet(Player.X + gx, y, PlayerShotSpeed));
            return;
        }

        // Crescents: hold fire for a new volley every FireInterval, up to MaxVolleys volleys in the air
        var style = Crescent.StyleFor(Sprites.PlayerQuad)!;
        int perVolley = CrescentsPerVolley(Level);
        if (_fireCooldown > 0 || Crescents.Count + perVolley > style.MaxVolleys * perVolley) return;

        double top = Player.Y - 4;
        if (perVolley == 2)
        {
            Crescents.Add(new Crescent(style, Player.CenterX - 6, top, -CrescentSpread));
            Crescents.Add(new Crescent(style, Player.CenterX + 6, top, CrescentSpread));
        }
        else
        {
            Crescents.Add(new Crescent(style, Player.CenterX - 8, top + 2, -CrescentSpread));
            var middle = new Crescent(style, Player.CenterX, top - 2, 0);
            Crescents.Add(middle);
            _straightCrescents.Add(middle);
            Crescents.Add(new Crescent(style, Player.CenterX + 8, top + 2, CrescentSpread));
        }
        _fireCooldown = style.FireInterval;
    }

    private void UpdatePlayerShots(double dt)
    {
        for (int i = PlayerShots.Count - 1; i >= 0; i--)
        {
            var b = PlayerShots[i];
            b.Update(dt);
            if (b.IsOffScreen || HitTarget(b.Hitbox, 2.5))
                PlayerShots.RemoveAt(i);
        }

        for (int i = Crescents.Count - 1; i >= 0; i--)
        {
            var c = Crescents[i];
            c.Update(dt);
            // A crescent makes a hole as wide as itself in the queen and the igloos
            if (c.IsOffScreen || HitTarget(c.Hitbox, Math.Max(2.5, c.Width / 4), angled: !_straightCrescents.Contains(c)))
            {
                Crescents.RemoveAt(i);
                _straightCrescents.Remove(c);
            }
        }
    }

    // Checks what a player shot (bullet or crescent) hits. Returns true when it hit something.
    // craterRadius = size of the hole it makes in the queen.
    // angled = false only for the middle crescent, which bounces off armor.
    private bool HitTarget(Hitbox shot, double craterRadius, bool angled = true)
    {
        // Hit a diver?
        var diver = Squad?.HitTest(shot);
        if (diver != null)
        {
            // Shields: the bubble pops first, armor only breaks from an angled shot
            var shieldBefore = diver.Shield;
            if (!DiverSquad.TakeHit(diver, angled))
            {
                Effects.Add(new Effect(diver.X, diver.Y, 0.15, shieldBefore == ShieldType.Armor ? 5 : 4));
                return true;   // the shot is used up, the diver lives
            }

            diver.Alive = false;
            _diversShot++;
            Score += diver.Points;
            Effects.Add(new Effect(diver.X, diver.Y, 0.25, diver.Type));
            if (diver.IsDiving)
                Effects.Add(new Effect(diver.X - 10, diver.Y - 12, 1.0, diver.Type, $"DOUBLE {diver.Points}")); // show the double points
            return true;
        }

        // Hit an alien in the fleet?
        var alien = Fleet?.HitTest(shot);
        if (alien != null)
        {
            // Shields: same rules as the diving squad
            var fleetShield = Fleet!.ShieldOf(alien).Type;
            if (!Fleet.TakeHit(alien, angled))
            {
                Effects.Add(new Effect(alien.X, alien.Y, 0.15, fleetShield == ShieldType.Armor ? 5 : 4));
                return true;   // the shot is used up, the alien lives
            }

            alien.Alive = false;
            Score += alien.Points;
            Effects.Add(new Effect(alien.X, alien.Y, 0.25, alien.Type));
            return true;
        }

        // Hit the mystery ship?
        if (Ufo != null && Ufo.Hitbox.Intersects(shot))
        {
            Score += Ufo.Points;
            Effects.Add(new Effect(Ufo.X, Ufo.Y, 1.0, 3, Ufo.Points.ToString()));
            Ufo = null;
            ResetUfoTimer();
            return true;
        }

        // Hit the queen, her scouts or the falling ship?
        foreach (var queen in Queens)
            if (queen.HandleShot(shot, craterRadius))
                return true;

        // Shot hits an alien shot: both disappear
        var enemyShot = AlienShots.FirstOrDefault(s => s.Hitbox.Intersects(shot));
        if (enemyShot != null)
        {
            AlienShots.Remove(enemyShot);
            Effects.Add(new Effect(shot.X + shot.Width / 2 - 6, shot.Y, 0.15, 4));
            return true;
        }

        // Hit a bunker?
        if (Bunkers.Any(b => b.TryHit(shot, fromAbove: false, _rng)))
            return true;

        return false;
    }



    // ---- Part 4: the jellyfish queen ----

    private void StartQueenPhase()
    {
        Squad = null;
        Fleet = null;
        Defense = null;
        Bunkers.Clear();
        ClearPlayerShots();
        AlienShots.Clear();
        Ufo = null;
        Queens.Clear();

        int count = QueenCount(Level);

        // 3 scouts per cannon you have (3, 6, 9, 12), max 12 in total, split between the queens
        int scouts = Math.Min(MaxScoutsTotal, 3 * Sprites.CannonCount(Sprites.CurrentPlayer));
        int scoutsEach = Math.Max(3, scouts / count);

        // The belt runs right on odd waves and left on even waves
        int direction = Level % 2 == 1 ? 1 : -1;

        for (int i = 0; i < count; i++)
        {
            // Ship waves (3, 7, 12) hold your next ship in the first queen; the rest drop a BONUS.
            // If you missed a ship, the next ship queen holds the same one again.
            Sprite? captive = i == 0 && IsShipWave(Level) ? Sprites.NextShip(Sprites.CurrentPlayer) : null;
            Queens.Add(new QueenBoss(Level, captive, scoutsEach, direction, i, count));
        }
    }

    private void UpdateQueenPhase(double dt, InputState input)
    {
        if (Queens.Count == 0) return;

        UpdatePlayer(dt, input);
        UpdatePlayerShots(dt);

        foreach (var queen in Queens)
        {
            queen.Update(dt, Player.CenterX, _rng);
            AlienShots.AddRange(queen.NewShots);
            Score += queen.PointsEarned;
            Effects.AddRange(queen.NewEffects);

            // Diving scouts crashing into the player
            foreach (var escort in queen.Escorts.Where(e => e.Alive && e.IsDiving))
            {
                if (escort.Hitbox.Intersects(Player.Hitbox))
                {
                    escort.Alive = false;
                    Effects.Add(new Effect(escort.X, escort.Y, 0.25, escort.Type));
                    KillPlayer();
                    return;
                }
            }

            // Catch the freed ship or BONUS box by flying into it
            if (queen.Falling != null && TouchesPlayerShip(queen.Falling.CatchBox))
                CatchFalling(queen);
        }

        UpdateAlienShots(dt);
        if (_gameOverTimer > 0 || _respawnTimer > 0) return;

        if (Queens.All(q => q.IsDone)) EndQueenPhase();
    }

    // The reward is given right away, so you see it happen
    private void CatchFalling(QueenBoss queen)
    {
        var f = queen.Falling;
        if (f == null) return;
        queen.CatchShip();

        if (f.IsBonus)
        {
            Score += queen.BonusPoints;
            Effects.Add(new Effect(f.X - 4, f.Y - 14, 1.2, 4, $"+{queen.BonusPoints}"));
        }
        else
        {
            Sprites.CurrentPlayer = f.Sprite!;   // the wider ship is kept inside the screen by Player.Update
            Effects.Add(new Effect(f.X - 10, f.Y - 14, 1.5, 5, "NEW FIGHTER!"));
        }
    }

    // True if the box touches a visible pixel of the player's ship (not the empty space between the wings)
    private bool TouchesPlayerShip(Hitbox box)
    {
        if (!box.Intersects(Player.Hitbox)) return false;   // quick check first

        var sprite = Sprites.CurrentPlayer;
        const double px = Sprites.PlayerPixel;
        foreach (var runs in new[] { sprite.Runs, sprite.AccentRuns })
        {
            foreach (var (row, col, length) in runs)
            {
                var piece = new Hitbox(Player.X + col * px, Player.Y + row * px, length * px, px);
                if (piece.Intersects(box)) return true;
            }
        }
        return false;
    }

    private void EndQueenPhase()
    {
        if (Queens.Count == 0) return;

        // Rewards from every queen
        int bonus = 0;
        int bonusBoxes = 0;
        string? shipResult = null;
        foreach (var queen in Queens)
        {
            if (queen.Captive == null) bonusBoxes++;
            switch (queen.Outcome)
            {
                case QueenBoss.QueenOutcome.BonusWon:
                    bonus += queen.BonusPoints;   // already added to Score when caught
                    break;
                case QueenBoss.QueenOutcome.ShipCaught:
                    shipResult = $"NEW FIGHTER: {Sprites.CannonCount(queen.Captive!)} CANNONS!";
                    break;
                case QueenBoss.QueenOutcome.ShipLost:
                case QueenBoss.QueenOutcome.Escaped when queen.Captive != null:
                    shipResult = queen.Outcome == QueenBoss.QueenOutcome.ShipLost ? "FIGHTER LOST" : "THE QUEEN ESCAPED";
                    break;
            }
        }
        var results = new List<string>();
        if (shipResult != null) results.Add(shipResult);
        if (bonusBoxes > 0)
        {
            if (bonus > 0) results.Add($"BONUS {bonus}!");
            else if (Queens.All(q => q.Outcome == QueenBoss.QueenOutcome.Escaped)) results.Add(Queens.Count > 1 ? "THE QUEENS ESCAPED" : "THE QUEEN ESCAPED");
            else results.Add("BONUS MISSED");
        }

        Queens.Clear();
        ClearPlayerShots();
        AlienShots.Clear();

        // Next wave (in test mode straight to the next queen): results first, then "WAVE 16" ...
        StartNextWave();
        if (GameConfig.QueenOnly)
        {
            StartQueenPhase();
            results.Add($"WAVE {Level}");
            results.Add("QUEEN ARRIVED");
        }
        else
        {
            results.Add(BannerText);
            results.AddRange(_bannerQueue);
        }
        ShowBanners(results.ToArray());
    }

    private void ClearPlayerShots()
    {
        PlayerShots.Clear();
        Crescents.Clear();
        _straightCrescents.Clear();
    }

    private void UpdateSquad(double dt)
    {
        if (Squad == null) return;

        Squad.Update(dt, Player.CenterX, _rng);
        AlienShots.AddRange(Squad.NewShots);

        foreach (var diver in Squad.Alive.Where(d => d.IsDiving).ToList())
        {
            // Crashing into the player destroys both
            if (diver.Hitbox.Intersects(Player.Hitbox))
            {
                diver.Alive = false;
                Effects.Add(new Effect(diver.X, diver.Y, 0.25, diver.Type));
                KillPlayer();
                return;
            }
        }
    }

    private void UpdateFleet(double dt)
    {
        if (Fleet == null) return;

        Fleet.Update(dt);
        if (Fleet.IsCleared) return;

        // Aliens walking through the bunkers break them
        foreach (var alien in Fleet.Alive)
            foreach (var bunker in Bunkers)
                bunker.Erase(alien.Hitbox);

        // The aliens reached the player: game over at once
        if (Fleet.Bottom >= GameConfig.PlayerY)
        {
            Lives = 0;
            KillPlayer();
            return;
        }

        // Shooting
        _alienFireTimer -= dt;
        if (_alienFireTimer <= 0)
        {
            ResetAlienFireTimer();

            int maxShots = Math.Min(2 + Level, 6);
            var shooter = AlienShots.Count < maxShots ? Fleet.PickShooter(_rng) : null;
            if (shooter != null)
                AlienShots.Add(new Bullet(shooter.X + shooter.Width / 2, shooter.Y + shooter.Height, AlienShotSpeed + Level * 8));
        }
    }

    private void UpdateAlienShots(double dt)
    {
        for (int i = AlienShots.Count - 1; i >= 0; i--)
        {
            var shot = AlienShots[i];
            shot.Update(dt);

            if (shot.IsOffScreen)
            {
                Effects.Add(new Effect(shot.X - 6, GameConfig.GroundY - 8, 0.15, 4));
                AlienShots.RemoveAt(i);
            }
            else if (Bunkers.Any(b => b.TryHit(shot.Hitbox, fromAbove: true, _rng)))
            {
                AlienShots.RemoveAt(i);
            }
            else if (shot.Hitbox.Intersects(Player.Hitbox))
            {
                KillPlayer();
                return;
            }
        }
    }

    private void UpdateUfo(double dt)
    {
        if (Ufo == null)
        {
            _ufoTimer -= dt;
            if (_ufoTimer <= 0 && Fleet != null && Fleet.AliveCount > 6)
                Ufo = new Ufo(_rng.Next(2) == 0 ? 1 : -1, 150 * Level); // space whale: 150 points per wave level
            return;
        }

        Ufo.Update(dt);
        if (Ufo.IsOffScreen)
        {
            Ufo = null;
            ResetUfoTimer();
        }
    }

    private void UpdateEffects(double dt)
    {
        foreach (var effect in Effects) effect.Update(dt);
        Effects.RemoveAll(e => e.IsDone);
    }

    private void KillPlayer()
    {
        Effects.Add(new Effect(Player.X + 4, Player.Y, RespawnTime, 5));
        Lives = Math.Max(0, Lives - 1);
        ClearPlayerShots();
        AlienShots.Clear();

        // Divers on their way down fly back to the pyramid
        if (Squad != null)
        {
            foreach (var diver in Squad.Alive.Where(d => d.IsDiving))
            {
                diver.State = Diver.DiverState.Returning;
                diver.Y = -diver.Height;
            }
        }

        if (Lives == 0)
            _gameOverTimer = GameOverDelay;
        else
            _respawnTimer = RespawnTime;
    }

    // Part 2 of the wave: the marching fleet
    private void StartFleetPhase()
    {
        // The bunkers rise up, as big as you managed to build them
        ResetBunkers(ShieldBuild);
        Squad = null;
        Fleet = new AlienFleet(Level);
        ClearPlayerShots();
        AlienShots.Clear();
        ResetUfoTimer();

        ShowBanners(FleetBanner);
        BannerTimer = 1.5;   // a bit shorter, the action is already going
    }

    // Part 3 of the wave: the whales attack the cities
    private void StartCityPhase()
    {
        Squad = null;
        Fleet = null;
        Bunkers.Clear();
        ClearPlayerShots();
        AlienShots.Clear();
        Ufo = null;
        Defense = new CityDefense(Level, Cities);

        ShowBanners(MothershipsBanner);
    }

    // Bonus for every city still standing, fix the domes, maybe rebuild a city
    private void EndCityPhase()
    {
        int bonus = 0;
        foreach (var city in Cities)
        {
            if (city.IsDestroyed) continue;
            bonus += city.IsIntact ? IntactCityBonus : DamagedCityBonus;
            city.RestoreDome();
        }
        Score += bonus;

        // Every CityRebuildEvery points: one destroyed city is built again
        bool rebuilt = false;
        while (Score >= _nextCityRebuild)
        {
            _nextCityRebuild += CityRebuildEvery;
            var ruin = Cities.FirstOrDefault(c => c.IsDestroyed);
            if (ruin == null) continue;
            ruin.Rebuild();
            rebuilt = true;
        }

        string cityBanner = rebuilt ? $"CITY BONUS {bonus} - CITY REBUILT!" : $"CITY BONUS {bonus}";

        if (GameConfig.CityOnly)
        {
            // Test mode: skip divers, fleet and queen, go straight to the next city defense
            StartNextWave();
            StartCityPhase();
            ShowBanners(cityBanner, BannerText);
            return;
        }

        // Part 4: the jellyfish queen ends the wave
        StartQueenPhase();
        ShowBanners(cityBanner, "QUEEN ARRIVED");
    }

    // New wave: a bigger diving squad first
    private void StartNextWave()
    {
        Level++;
        Fleet = null;
        Defense = null;
        Queens.Clear();
        Squad = new DiverSquad(Level);
        Bunkers.Clear();      // no bunkers while the divers attack
        _diversShot = 0;
        ClearPlayerShots();
        AlienShots.Clear();
        Ufo = null;
        ResetUfoTimer();
        Player.Reset();

        // You keep the ship you have. Every 2 waves you may get a life back.
        if (GiveWaveLife())
            ShowBanners($"WAVE {Level}", "EXTRA LIFE!", ScoutsBanner);
        else
            ShowBanners($"WAVE {Level}", ScoutsBanner);
    }

    // Every ExtraLifeEveryWaves waves: an extra life, but only if you have lost one (never more than MaxLives)
    private bool GiveWaveLife()
    {
        if ((Level - 1) % ExtraLifeEveryWaves != 0 || Lives >= GameConfig.MaxLives) return false;
        Lives++;
        return true;
    }

    private void ResetBunkers(double build)
    {
        Bunkers.Clear();
        if (build <= 0) return;

        for (int i = 1; i <= 4; i++)
        {
            double centerX = GameConfig.Width / 5 * i;
            var bunker = new Bunker(centerX, GameConfig.BunkerBottomY, Level);
            bunker.BuildTo(build);
            Bunkers.Add(bunker);
        }
    }

    private void ResetUfoTimer() => _ufoTimer = 15 + _rng.NextDouble() * 10;

    private void ResetAlienFireTimer()
    {
        double baseTime = Math.Max(0.35, 1.0 - (Level - 1) * 0.08);
        _alienFireTimer = baseTime * (0.6 + _rng.NextDouble() * 0.8);
    }
}