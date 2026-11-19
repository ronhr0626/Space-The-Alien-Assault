namespace SpaceInvaders.Game;

// All pixel-art in the game, drawn as text. Two frames per alien = simple walking animation.
public static class Sprites
{
    // How big one sprite pixel is in the 640x360 game screen
    public const double AlienPixel = 1.5;
    public const double PlayerPixel = 1.5;
    public const double UfoPixel = 1.3;

    // Top row aliens (30 points)
    public static readonly Sprite[] AlienA =
    {
        new(
            "....###....",
            "..#######..",
            ".##.###.##.",
            "###########",
            ".#.#.#.#.#.",
            "#.#.#.#.#.#"),
        new(
            "....###....",
            "..#######..",
            ".##.###.##.",
            "###########",
            "#.#.#.#.#.#",
            ".#.#.#.#.#."),
    };

    // Middle row aliens (20 points): "Bat" – wings flap up and down
    public static readonly Sprite[] AlienB =
    {
        new(
            "#.........#",
            "##..###..##",
            "####.#.####",
            "###########",
            ".#..###..#.",
            "....#.#...."),
        new(
            "...........",
            "....###....",
            "..##.#.##..",
            "###########",
            "##..###..##",
            "#...#.#...#"),
    };

    // Bottom row aliens (10 points): "Spider Bot" – one eye, legs that walk
    public static readonly Sprite[] AlienC =
    {
        new(
            "....###....",
            "...#####...",
            "#.#######.#",
            ".####.####.",
            "#..#####..#",
            "..#.....#.."),
        new(
            "....###....",
            "...#####...",
            ".#########.",
            "#.###.###.#",
            ".#.#####.#.",
            ".#.......#."),
    };

    // The player's ship ("X-Fighter"): '#' = wings, '+' = body with cockpit window
    public static readonly Sprite Player = new(
        "#...........#",
        "##....+....##",
        ".##..+++..##.",
        "..##++.++##..",
        ".##..+++..##.",
        "##.........##");

    // Test ship: curved wings, gold ring with a cockpit window ('.' = see-through glass)
    public static readonly Sprite PlayerTwin = new(
        "..##....++....##..",
        ".##....+..+....##.",
        "##....+....+....##",
        "######+....+######",
        "##.....+..+.....##",
        ".##.....++.....##.",
        "..##..........##..");

    // Test ship 3: curved wings with two gold cockpit rings side by side (will fire three beams)
    public static readonly Sprite PlayerTriple = new(
        "..##....++....++....##..",
        ".##....+..+..+..+....##.",
        "##....+....++....+....##",
        "######+....++....+######",
        "##.....+..+..+..+.....##",
        ".##.....++....++.....##.",
        "..##................##..");

    // Test ship 4: curved wings with three gold cockpit rings side by side (four beams)
    public static readonly Sprite PlayerQuad = new(
        "..##....++....++....++....##..",
        ".##....+..+..+..+..+..+....##.",
        "##....+....++....++....+....##",
        "######+....++....++....+######",
        "##.....+..+..+..+..+..+.....##",
        ".##.....++....++....++.....##.",
        "..##......................##..");

    // The ship in use right now. GameWorld sets it when a wave starts.
    public static Sprite CurrentPlayer { get; set; } = Player;

    // The ship you would have when starting on a later wave (only used by GameWorld.StartWave for testing):
    // ships are won from the queen at the end of wave 3, 7 and 12
    public static Sprite ShipForWave(int wave) =>
        wave >= 13 ? PlayerQuad :
        wave >= 8 ? PlayerTriple :
        wave >= 4 ? PlayerTwin :
        Player;

    // The next ship up, or null when you already fly the biggest one
    public static Sprite? NextShip(Sprite ship) =>
        ship == Player ? PlayerTwin :
        ship == PlayerTwin ? PlayerTriple :
        ship == PlayerTriple ? PlayerQuad :
        null;

    // Number of cannons on a ship (used for the "NEW FIGHTER" banner)
    public static int CannonCount(Sprite ship) =>
        ship == PlayerQuad ? 4 :
        ship == PlayerTriple ? 3 :
        ship == PlayerTwin ? 2 :
        1;

    // The mystery ship at the top: "Cruiser" – long warship with a row of windows
    public static readonly Sprite Ufo = new(
        ".##..........##.",
        "################",
        "#.#.#.#.#.#.#.##",
        "################",
        ".##..........##.");

    // Shown when something is destroyed
    public static readonly Sprite Explosion = new(
        "#...#.#...#",
        ".#..#.#..#.",
        "..#.....#..",
        "##.......##",
        "..#.....#..",
        ".#..#.#..#.",
        "#...#.#...#");

    // Used by the menu to show sprites by name
    public static Sprite ByName(string name) => name switch
    {
        "AlienA" => AlienA[0],
        "AlienB" => AlienB[0],
        "AlienC" => AlienC[0],
        "Player" => Player,
        "PlayerTwin" => PlayerTwin,
        "PlayerTriple" => PlayerTriple,
        "PlayerQuad" => PlayerQuad,
        "Ufo" => Ufo,
        _ => Explosion,
    };
}