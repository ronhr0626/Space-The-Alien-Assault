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

    // Test: which wave a new game starts on (1 = normal). Try 4, 8 or 12 to test the new ships.
    private const int StartWave = 1;

    // Twin ship: where the two beams leave the ship, measured from its left edge (top of each wing)
    private const double TwinGunLeftX = 3 * Sprites.PlayerPixel;
    private const double TwinGunRightX = 15 * Sprites.PlayerPixel;

    // Triple ship: left wing, middle (between the two rings) and right wing
    private const double TripleGunLeftX = 3 * Sprites.PlayerPixel;
    private const double TripleGunMiddleX = 12 * Sprites.PlayerPixel;
    private const double TripleGunRightX = 21 * Sprites.PlayerPixel;

    // Quad ship: both wing tips and between each of the three rings
    private static readonly double[] QuadGunX =
        { 3 * Sprites.PlayerPixel, 12 * Sprites.PlayerPixel, 18 * Sprites.PlayerPixel, 27 * Sprites.PlayerPixel };

    private const string ScoutsBanner = "SCOUTS ARRIVED";
    private const string FleetBanner = "FLEET ARRIVED";
    private const string MothershipsBanner = "MOTHERSHIPS ARRIVED";

    private readonly Random _rng = new();
    private double _respawnTimer;    // > 0 while the player is exploding
    private double _gameOverTimer;   // > 0 while the last explosion plays
    private double _alienFireTimer;
    private double _ufoTimer;
    private int _nextExtraLife = GameConfig.ExtraLifeEvery;
    private int _diversShot;          // divers shot this wave, used to build the bunkers
    private int _nextCityRebuild = CityRebuildEvery;
    private readonly Queue<string> _bannerQueue = new();   // banners shown one after another

    public Player Player { get; } = new();
    public DiverSquad? Squad { get; private set; }    // part 1 of the wave (null when done)
    public AlienFleet? Fleet { get; private set; }    // part 2 of the wave (null until the squad is cleared)
    public CityDefense? Defense { get; private set; } // part 3 of the wave (null until the fleet is cleared)
    public QueenBoss? Queen { get; private set; }     // part 4: the jellyfish queen (test mode for now)
    public List<City> Cities { get; } = new();        // kept for the whole game, damage stays between waves
    public List<Bunker> Bunkers { get; } = new();
    public Bullet? PlayerShot { get; private set; }   // the player's shot (left wing beam on the twin ship)
    public Bullet? PlayerShot2 { get; private set; }  // second beam (twin and triple ship)
    public Bullet? PlayerShot3 { get; private set; }  // third beam (triple and quad ship)
    public Bullet? PlayerShot4 { get; private set; }  // fourth beam (quad ship only)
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

        // "GET READY" first, then the scouts
        ShowBanners("GET READY", ScoutsBanner);

        // Test mode: jump straight to the city defense
        if (GameConfig.CityOnly) StartCityPhase();

        // Test mode: jump straight to the jellyfish queen
        if (GameConfig.QueenOnly)
        {
            StartQueenPhase();
            ShowBanners("QUEEN ARRIVED");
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
        if (Queen != null)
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
        CheckExtraLife();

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
        CheckExtraLife();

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

    private void UpdatePlayer(double dt, InputState input)
    {
        Player.Update(dt, input);

        // A new volley only when the previous one is gone
        if (!input.Fire || PlayerShot != null || PlayerShot2 != null || PlayerShot3 != null || PlayerShot4 != null) return;

        double y = Player.Y - Bullet.Height;
        if (Sprites.CurrentPlayer == Sprites.PlayerQuad)
        {
            // Quad ship: four beams
            PlayerShot = new Bullet(Player.X + QuadGunX[0], y, PlayerShotSpeed);
            PlayerShot2 = new Bullet(Player.X + QuadGunX[1], y, PlayerShotSpeed);
            PlayerShot3 = new Bullet(Player.X + QuadGunX[2], y, PlayerShotSpeed);
            PlayerShot4 = new Bullet(Player.X + QuadGunX[3], y, PlayerShotSpeed);
        }
        else if (Sprites.CurrentPlayer == Sprites.PlayerTriple)
        {
            // Triple ship: three beams, from both wing tips and the middle
            PlayerShot = new Bullet(Player.X + TripleGunLeftX, y, PlayerShotSpeed);
            PlayerShot2 = new Bullet(Player.X + TripleGunMiddleX, y, PlayerShotSpeed);
            PlayerShot3 = new Bullet(Player.X + TripleGunRightX, y, PlayerShotSpeed);
        }
        else if (Sprites.CurrentPlayer == Sprites.PlayerTwin)
        {
            // Twin ship: two beams, one from each wing tip
            PlayerShot = new Bullet(Player.X + TwinGunLeftX, y, PlayerShotSpeed);
            PlayerShot2 = new Bullet(Player.X + TwinGunRightX, y, PlayerShotSpeed);
        }
        else
        {
            // X-Fighter: one shot from the middle
            PlayerShot = new Bullet(Player.CenterX, y, PlayerShotSpeed);
        }
    }

    private void UpdatePlayerShots(double dt)
    {
        PlayerShot = UpdateShot(PlayerShot, dt);
        PlayerShot2 = UpdateShot(PlayerShot2, dt);
        PlayerShot3 = UpdateShot(PlayerShot3, dt);
        PlayerShot4 = UpdateShot(PlayerShot4, dt);
    }

    // Moves one player shot and checks what it hits. Returns null when the shot is used up.
    private Bullet? UpdateShot(Bullet? bullet, double dt)
    {
        if (bullet == null) return null;

        bullet.Update(dt);
        var shot = bullet.Hitbox;

        if (bullet.IsOffScreen) return null;

        // Hit a diver?
        var diver = Squad?.HitTest(shot);
        if (diver != null)
        {
            diver.Alive = false;
            _diversShot++;
            Score += diver.Points;
            Effects.Add(new Effect(diver.X, diver.Y, 0.25, diver.Type));
            if (diver.IsDiving)
                Effects.Add(new Effect(diver.X - 10, diver.Y - 12, 1.0, diver.Type, $"DOUBLE {diver.Points}")); // show the double points
            return null;
        }

        // Hit an alien in the fleet?
        var alien = Fleet?.HitTest(shot);
        if (alien != null)
        {
            alien.Alive = false;
            Score += alien.Points;
            Effects.Add(new Effect(alien.X, alien.Y, 0.25, alien.Type));
            return null;
        }

        // Hit the mystery ship?
        if (Ufo != null && Ufo.Hitbox.Intersects(shot))
        {
            Score += Ufo.Points;
            Effects.Add(new Effect(Ufo.X, Ufo.Y, 1.0, 3, Ufo.Points.ToString()));
            Ufo = null;
            ResetUfoTimer();
            return null;
        }

        // Hit the queen, her scouts or the falling ship?
        if (Queen != null && Queen.HandleShot(shot))
            return null;

        // Shot hits an alien shot: both disappear
        var enemyShot = AlienShots.FirstOrDefault(s => s.Hitbox.Intersects(shot));
        if (enemyShot != null)
        {
            AlienShots.Remove(enemyShot);
            Effects.Add(new Effect(bullet.X - 6, bullet.Y, 0.15, 4));
            return null;
        }

        // Hit a bunker?
        if (Bunkers.Any(b => b.TryHit(shot, fromAbove: false, _rng)))
            return null;

        return bullet;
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

        // Test: the queen always holds your next ship (a BONUS queen when you already fly the biggest)
        Queen = new QueenBoss(Level, Sprites.NextShip(Sprites.CurrentPlayer));
    }

    private void UpdateQueenPhase(double dt, InputState input)
    {
        if (Queen == null) return;

        UpdatePlayer(dt, input);
        UpdatePlayerShots(dt);

        Queen.Update(dt, Player.CenterX, _rng);
        AlienShots.AddRange(Queen.NewShots);
        Score += Queen.PointsEarned;
        Effects.AddRange(Queen.NewEffects);

        // Diving scouts crashing into the player
        foreach (var escort in Queen.Escorts.Where(e => e.Alive && e.IsDiving))
        {
            if (escort.Hitbox.Intersects(Player.Hitbox))
            {
                escort.Alive = false;
                Effects.Add(new Effect(escort.X, escort.Y, 0.25, escort.Type));
                KillPlayer();
                return;
            }
        }

        // Catch the freed ship by flying into it
        if (Queen.Falling != null && Queen.Falling.Hitbox.Intersects(Player.Hitbox))
            Queen.CatchShip();

        UpdateAlienShots(dt);
        if (_gameOverTimer > 0 || _respawnTimer > 0) return;
        CheckExtraLife();

        if (Queen.IsDone) EndQueenPhase();
    }

    private void EndQueenPhase()
    {
        if (Queen == null) return;

        string result = Queen.Outcome switch
        {
            QueenBoss.QueenOutcome.BonusWon => $"QUEEN BONUS {Queen.BonusPoints}",
            QueenBoss.QueenOutcome.ShipCaught => $"NEW FIGHTER: {Sprites.CannonCount(Queen.Captive!)} CANNONS!",
            QueenBoss.QueenOutcome.ShipLost => "FIGHTER LOST",
            _ => "THE QUEEN ESCAPED",
        };

        if (Queen.Outcome == QueenBoss.QueenOutcome.ShipCaught)
        {
            Sprites.CurrentPlayer = Queen.Captive!;
            Player.Reset();
        }

        Queen = null;
        ClearPlayerShots();
        AlienShots.Clear();

        // Test mode: a new queen right away
        if (GameConfig.QueenOnly)
        {
            StartQueenPhase();
            ShowBanners(result, "QUEEN ARRIVED");
        }
        else
        {
            ShowBanners(result);
        }
    }

    private void ClearPlayerShots()
    {
        PlayerShot = null;
        PlayerShot2 = null;
        PlayerShot3 = null;
        PlayerShot4 = null;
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

        CheckExtraLife();
        StartNextWave();
        if (GameConfig.CityOnly) StartCityPhase();   // test mode: skip divers and fleet

        // Show the bonus first, then the messages for what comes next ("WAVE 2", "SCOUTS ARRIVED")
        var banners = new List<string>
        {
            rebuilt ? $"CITY BONUS {bonus} - CITY REBUILT!" : $"CITY BONUS {bonus}",
            BannerText
        };
        banners.AddRange(_bannerQueue);
        ShowBanners(banners.ToArray());
    }

    // New wave: a bigger diving squad first
    private void StartNextWave()
    {
        Level++;

        // New ship on wave 4, 8 and 12
        var newShip = Sprites.ShipForWave(Level);
        bool upgraded = newShip != Sprites.CurrentPlayer;
        Sprites.CurrentPlayer = newShip;

        Fleet = null;
        Defense = null;
        Queen = null;
        Squad = new DiverSquad(Level);
        Bunkers.Clear();      // no bunkers while the divers attack
        _diversShot = 0;
        ClearPlayerShots();
        AlienShots.Clear();
        Ufo = null;
        ResetUfoTimer();
        Player.Reset();

        if (upgraded)
            ShowBanners($"WAVE {Level}", $"NEW FIGHTER: {Sprites.CannonCount(newShip)} CANNONS!", ScoutsBanner);
        else
            ShowBanners($"WAVE {Level}", ScoutsBanner);
    }

    private void CheckExtraLife()
    {
        if (Score < _nextExtraLife) return;

        // Every 5000 points: an extra life, but only if you have lost one (never more than 3)
        _nextExtraLife += GameConfig.ExtraLifeEvery;
        if (Lives >= GameConfig.MaxLives) return;

        Lives++;
        // In the city defense the ship is hidden, so show "1UP" next to the lives instead
        if (Defense != null) Effects.Add(new Effect(10, GameConfig.GroundY - 14, 1.2, 5, "1UP"));
        else Effects.Add(new Effect(Player.X - 10, Player.Y - 20, 1.2, 5, "1UP"));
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
