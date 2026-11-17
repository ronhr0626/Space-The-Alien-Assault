using System;

namespace SpaceInvaders.Game;

// A small city on the ground, protected by a yellow energy dome.
// Everything is made of small blocks, so damage only happens where a beam hits.
// Order of damage: dome (3 hits per block) -> buildings -> gray foundation -> green line (3 hits) -> BOOM.
public class City
{
    public const double CellSize = 1.5;
    public const int Columns = 35;
    public const int Rows = 20;
    public const int MaxLineHp = 3;
    public const int MaxDomeHp = 3;

    public enum CellType : byte { Empty, Dome, Building, Window, Foundation }

    // The buildings: '#' = wall, '+' = lit window, '=' = gray foundation (2 full rows)
    private static readonly string[] Buildings =
    {
        "..........#...........",
        "....##...#...##.......",
        "....##..###..##...#...",
        "..####..#+#..####.#...",
        "..#+##..###..#+##.##..",
        "######.##+##.#########",
        "#+#+##.#####.#+##+#+##",
        "======================",
        "======================",
    };

    private static readonly int BuildingCols = Buildings[0].Length;
    private static readonly int BuildingStartCol = (Columns - BuildingCols) / 2;
    private static readonly int BuildingStartRow = Rows - Buildings.Length;

    private readonly CellType[,] _type = new CellType[Rows, Columns];
    private readonly int[,] _hp = new int[Rows, Columns];

    public double CenterX { get; }
    public double BottomY { get; }   // top of the green line

    public double X => CenterX - Columns * CellSize / 2;
    public double Y => BottomY - Rows * CellSize;
    public double Width => Columns * CellSize;

    public int LineHp { get; private set; }
    public bool IsDestroyed => LineHp <= 0;
    public bool IsIntact => LineHp == MaxLineHp;

    // The green line under the buildings
    public Hitbox LineBox => new(X + BuildingStartCol * CellSize, BottomY, BuildingCols * CellSize, 2);

    public City(double centerX, double bottomY)
    {
        CenterX = centerX;
        BottomY = bottomY;
        Rebuild();
    }

    public CellType TypeAt(int row, int col) => _type[row, col];
    public int HpAt(int row, int col) => _hp[row, col];

    // Builds the whole city again (also used when a destroyed city is rebuilt)
    public void Rebuild()
    {
        for (int r = 0; r < Rows; r++)
            for (int c = 0; c < Columns; c++)
            {
                _type[r, c] = CellType.Empty;
                _hp[r, c] = 0;
            }

        // Buildings and foundation
        for (int r = 0; r < Buildings.Length; r++)
            for (int c = 0; c < BuildingCols; c++)
            {
                var type = Buildings[r][c] switch
                {
                    '#' => CellType.Building,
                    '+' => CellType.Window,
                    '=' => CellType.Foundation,
                    _ => CellType.Empty,
                };
                _type[BuildingStartRow + r, BuildingStartCol + c] = type;
            }

        RestoreDome();
        LineHp = MaxLineHp;
    }

    // Puts the full dome back (done after each defended wave)
    public void RestoreDome()
    {
        for (int r = 0; r < Rows; r++)
            for (int c = 0; c < Columns; c++)
            {
                if (!IsDomeShape(r, c)) continue;
                _type[r, c] = CellType.Dome;
                _hp[r, c] = MaxDomeHp;
            }
    }

    // A ring shaped like the top half of an ellipse, about 2 blocks thick
    private static bool IsDomeShape(int row, int col)
    {
        double dx = (col + 0.5 - Columns / 2.0) / (Columns / 2.0);
        double dy = (Rows - row - 0.5) / Rows;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        return distance >= 0.87 && distance <= 1.0;
    }

    private Hitbox CellBox(int r, int c) => new(X + c * CellSize, Y + r * CellSize, CellSize, CellSize);

    // A beam from a whale hits the city. Returns true if the beam was stopped.
    // exploded = true when this hit destroyed the city.
    public bool TryHit(Hitbox beam, Random rng, out bool exploded)
    {
        exploded = false;
        if (IsDestroyed) return false;
        if (beam.X + beam.Width < X || beam.X > X + Width) return false;

        // Find the first block from the top that the beam touches
        for (int r = 0; r < Rows; r++)
        {
            bool hitRow = false;
            for (int c = 0; c < Columns; c++)
            {
                if (_type[r, c] == CellType.Empty || !CellBox(r, c).Intersects(beam)) continue;
                hitRow = true;
            }
            if (!hitRow) continue;

            DamageRow(r, beam, rng);
            return true;
        }

        // Nothing left above: the beam hits the green line
        if (LineBox.Intersects(beam))
        {
            LineHp--;
            exploded = IsDestroyed;
            if (exploded) Wipe();
            return true;
        }

        return false;
    }

    // An alien flies into the city and explodes.
    // It only explodes when it touches something, and then blasts a round hole.
    // The next alien marching the same way goes through the hole and blasts deeper.
    // Returns true if it hit something. exploded = true when the city was destroyed.
    public bool Impact(Hitbox alien, out bool exploded)
    {
        exploded = false;
        if (IsDestroyed) return false;
        if (alien.X + alien.Width < X || alien.X > X + Width || alien.Y + alien.Height < Y) return false;

        // Did it touch anything?
        bool touched = LineBox.Intersects(alien);
        for (int r = 0; r < Rows && !touched; r++)
            for (int c = 0; c < Columns && !touched; c++)
                if (_type[r, c] != CellType.Empty && CellBox(r, c).Intersects(alien)) touched = true;
        if (!touched) return false;

        // Blast a round hole around the alien
        const double BlastRadius = 8;
        double centerX = alien.X + alien.Width / 2;
        double centerY = alien.Y + alien.Height / 2;
        for (int r = 0; r < Rows; r++)
            for (int c = 0; c < Columns; c++)
            {
                double dx = X + (c + 0.5) * CellSize - centerX;
                double dy = Y + (r + 0.5) * CellSize - centerY;
                if (dx * dx + dy * dy <= BlastRadius * BlastRadius) _type[r, c] = CellType.Empty;
            }

        // The blast reaches the green line: the city takes a hit
        var line = LineBox;
        bool lineInBlast = centerY + BlastRadius >= line.Y && centerX >= line.X - BlastRadius && centerX <= line.X + line.Width + BlastRadius;
        if (lineInBlast)
        {
            LineHp--;
            exploded = IsDestroyed;
            if (exploded) Wipe();
        }

        return true;
    }

    private void DamageRow(int row, Hitbox beam, Random rng)
    {
        for (int c = 0; c < Columns; c++)
        {
            if (_type[row, c] == CellType.Empty || !CellBox(row, c).Intersects(beam)) continue;

            switch (_type[row, c])
            {
                case CellType.Dome:
                    // The dome weakens block by block: yellow -> orange -> red -> hole
                    _hp[row, c]--;
                    if (_hp[row, c] <= 0) _type[row, c] = CellType.Empty;
                    break;

                case CellType.Foundation:
                    // The gray foundation only loses the blocks that were hit
                    _type[row, c] = CellType.Empty;
                    break;

                default:
                    // Buildings crumble a bit around the hit
                    Crumble(row, c, rng);
                    break;
            }
        }
    }

    private void Crumble(int row, int col, Random rng)
    {
        for (int r = row - 1; r <= row + 1; r++)
            for (int c = col - 1; c <= col + 1; c++)
            {
                if (r < 0 || r >= Rows || c < 0 || c >= Columns) continue;
                var type = _type[r, c];
                if (type != CellType.Building && type != CellType.Window) continue;

                bool center = r == row && c == col;
                if (center || rng.NextDouble() < 0.4) _type[r, c] = CellType.Empty;
            }
    }

    // A destroyed city leaves nothing but the dark line
    private void Wipe()
    {
        for (int r = 0; r < Rows; r++)
            for (int c = 0; c < Columns; c++)
                _type[r, c] = CellType.Empty;
    }
}