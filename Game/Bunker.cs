using System;
using System.Collections.Generic;

namespace SpaceInvaders.Game;

// An ice igloo shield the player can hide behind. It is made of small blocks that break when hit.
// Each wave level gives a thicker igloo (one extra row per level, max level 8).
public class Bunker
{
    public const double CellSize = 2;
    public const int MaxLevel = 8;

    // Level 1 igloo. '#' = ice brick, '+' = darker seam (both solid), '.' = empty.
    private static readonly string[] BaseShape =
    {
        "........##+####+##........",
        "......####+####+####......",
        "....++++++++++++++++++....",
        "..+####+####+####+####+#..",
        ".#+####+####+####+####+##.",
        "+++++++++........+++++++++",
        "+####+##..........##+####+",
        "+####+#............#+####+",
    };

    // Rows added in the middle for higher levels
    private const string BrickRowA = ".#+####+####+####+####+##.";
    private const string BrickRowB = ".####+####+####+####+####.";
    private const string SeamRow   = ".++++++++++++++++++++++++.";

    public static int Columns => BaseShape[0].Length;

    // Builds the igloo shape for a level: level 1 = 8 rows, level 8 = 15 rows
    public static string[] ShapeFor(int level)
    {
        level = Math.Clamp(level, 1, MaxLevel);

        var extra = new List<string>();
        int band = 0;
        for (int i = 0; i < level - 1; i++)
        {
            if (i % 3 == 2)
            {
                band++;
                extra.Add(SeamRow);
            }
            else
            {
                extra.Add(band % 2 == 0 ? BrickRowB : BrickRowA);
            }
        }

        var rows = new List<string>();
        rows.AddRange(BaseShape[..5]);   // top of the dome
        rows.AddRange(extra);            // extra thickness
        rows.AddRange(BaseShape[5..]);   // entrance part
        return rows.ToArray();
    }

    private readonly string[] _shape;
    private readonly bool[,] _cells;

    public int Level { get; }
    public int RowCount => _shape.Length;
    public double Width => Columns * CellSize;
    public double Height => RowCount * CellSize;

    public double X { get; }
    public double Y { get; }

    public Hitbox Hitbox => new(X, Y, Width, Height);

    // centerX = middle of the igloo, bottomY = where the igloo stands
    public Bunker(double centerX, double bottomY, int level)
    {
        Level = Math.Clamp(level, 1, MaxLevel);
        _shape = ShapeFor(Level);
        _cells = new bool[RowCount, Columns];

        X = centerX - Width / 2;
        Y = bottomY - Height;

        for (int r = 0; r < RowCount; r++)
            for (int c = 0; c < Columns; c++)
                _cells[r, c] = _shape[r][c] != '.';
    }

    public bool IsSolid(int row, int col) => _cells[row, col];

    // True if this block is a seam between ice bricks (drawn darker)
    public bool IsSeam(int row, int col) => _shape[row][col] == '+';

    // Removes the top rows so only part of the igloo is built.
    // build = 1 -> whole igloo, 0.5 -> bottom half, 0 -> nothing.
    public void BuildTo(double build)
    {
        int rowsToKeep = (int)Math.Round(RowCount * Math.Clamp(build, 0, 1));
        for (int r = 0; r < RowCount - rowsToKeep; r++)
            for (int c = 0; c < Columns; c++)
                _cells[r, c] = false;
    }

    // Checks if a shot hits a solid block. If so, blows a small hole and returns true.
    public bool TryHit(Hitbox shot, bool fromAbove, Random rng)
    {
        if (!Hitbox.Intersects(shot)) return false;

        // Search from the side the shot is coming from
        for (int i = 0; i < RowCount; i++)
        {
            int r = fromAbove ? i : RowCount - 1 - i;
            for (int c = 0; c < Columns; c++)
            {
                if (!_cells[r, c] || !CellBox(r, c).Intersects(shot)) continue;

                Blast(r, c, rng);
                return true;
            }
        }
        return false;
    }

    // Aliens that walk into the igloo erase it
    public void Erase(Hitbox area)
    {
        if (!Hitbox.Intersects(area)) return;

        for (int r = 0; r < RowCount; r++)
            for (int c = 0; c < Columns; c++)
                if (_cells[r, c] && CellBox(r, c).Intersects(area))
                    _cells[r, c] = false;
    }

    private Hitbox CellBox(int r, int c) => new(X + c * CellSize, Y + r * CellSize, CellSize, CellSize);

    // Removes blocks around the hit point, a bit random so holes look ragged
    private void Blast(int row, int col, Random rng)
    {
        for (int r = row - 2; r <= row + 2; r++)
        {
            for (int c = col - 2; c <= col + 2; c++)
            {
                if (r < 0 || r >= RowCount || c < 0 || c >= Columns) continue;

                int distance = Math.Abs(r - row) + Math.Abs(c - col);
                if (distance <= 1 || (distance <= 3 && rng.NextDouble() < 0.5))
                    _cells[r, c] = false;
            }
        }
    }
}