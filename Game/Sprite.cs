using System.Collections.Generic;
using System.Linq;

namespace SpaceInvaders.Game;

// A tiny pixel-art image made from text.
// '#' = main color, '+' = accent color (second color), '.' = empty.
public sealed class Sprite
{
    public int Width { get; }
    public int Height { get; }

    // Horizontal runs of pixels: (row, start column, length).
    // Drawing one rectangle per run is much faster than one per pixel.
    public IReadOnlyList<(int Row, int Col, int Length)> Runs { get; }        // '#' pixels
    public IReadOnlyList<(int Row, int Col, int Length)> AccentRuns { get; }  // '+' pixels

    private readonly string[] _rows;

    public Sprite(params string[] rows)
    {
        _rows = rows;
        Height = rows.Length;
        Width = rows[0].Length;

        Runs = FindRuns(rows, '#');
        AccentRuns = FindRuns(rows, '+');
    }

    // Returns a copy flipped left-right (used so ships can face the way they fly)
    public Sprite Mirrored() => new(_rows.Select(r => new string(r.Reverse().ToArray())).ToArray());

    // Finds all horizontal runs of one character
    private static List<(int, int, int)> FindRuns(string[] rows, char pixel)
    {
        var runs = new List<(int, int, int)>();
        for (int r = 0; r < rows.Length; r++)
        {
            int c = 0;
            while (c < rows[r].Length)
            {
                if (rows[r][c] != pixel) { c++; continue; }

                int start = c;
                while (c < rows[r].Length && rows[r][c] == pixel) c++;
                runs.Add((r, start, c - start));
            }
        }
        return runs;
    }
}