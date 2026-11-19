namespace SpaceInvaders.Game;

// All fixed sizes and positions in one place.
// The game is drawn in a 640x360 "virtual" screen that is scaled up to fit the window.
public static class GameConfig
{
    public const double Width = 640;
    public const double Height = 360;

    public const double GroundY = 338;      // the green line at the bottom
    public const double PlayerY = 318;      // top of the player ship
    public const double BunkerBottomY = 310; // where the igloos stand (they grow upwards)
    public const double UfoY = 26;          // the mystery ship flies here

    public const double SidePadding = 10;   // how close things may get to the screen edge

    public const int StartLives = 3;
    public const int MaxLives = 3;          // you can never have more than this
    public const int ExtraLifeEvery = 5000; // points needed for an extra life

    // Test mode: skip the divers and the fleet, play only the city defense (set by "dotnet run -- city")
    public static bool CityOnly { get; set; }

    // Test mode: play only the jellyfish queen, again and again (set by "dotnet run -- queen")
    public static bool QueenOnly { get; set; }=true;
}
