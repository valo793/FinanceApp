using System.Numerics;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// The AI Lab star: a 3D mesh lit like polished metal and written in characters. Same drawing as the AI Lab
/// (starDrawing.ts), so both apps show the same mark.
/// </summary>
internal static class StarDrawing
{
    /// <summary>One character of the grid. Pink and Strength run from 0 to 1; an empty cell is a space.</summary>
    public readonly record struct Letter(char Glyph, float Pink, float Strength);

    private readonly record struct Vertex(Vector3 At, Vector3 Normal);

    private const string Ramp = " .,:;-=+*#%@"; // from faint to bright
    private static readonly float[] Rings = [0, .07f, .16f, .28f, .44f, .66f, 1];
    private static readonly Vertex[] Mesh = BuildMesh();

    /// <summary>Each point of the star is a four-sided blade that tapers in a curve. Three vertices make a triangle.</summary>
    private static Vertex[] BuildMesh()
    {
        var vertices = new List<Vertex>();
        void Spike(Vector3 axis, float length, float radius)
        {
            var b = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Y) > .9f ? Vector3.UnitX : Vector3.UnitY));
            var c = Vector3.Cross(axis, b);
            Vector3[] corners = [b, c, -b, -c];
            for (var face = 0; face < 4; face++)
            {
                Vector3 from = corners[face], to = corners[(face + 1) % 4];
                Vertex At(float t, Vector3 side) => new(
                    axis * (t * length) + side * (radius * MathF.Pow(1 - t, 1.8f)),
                    Vector3.Normalize(from + to + axis * (1.8f * radius * MathF.Pow(1 - t, .8f) / length)));
                for (var ring = 1; ring < Rings.Length; ring++)
                {
                    float start = Rings[ring - 1], end = Rings[ring];
                    vertices.AddRange([At(start, from), At(start, to), At(end, from), At(start, to), At(end, to), At(end, from)]);
                }
            }
        }

        foreach (var sign in new[] { 1f, -1f })
        {
            Spike(Vector3.UnitX * sign, .96f, .25f);
            Spike(Vector3.UnitY * sign, 1, .25f);
            Spike(Vector3.UnitZ * sign, .96f, .25f);
        }
        var d = MathF.Sqrt(.5f);
        foreach (var (x, y) in new[] { (d, d), (d, -d), (-d, d), (-d, -d) })
        {
            Spike(new Vector3(x, y, 0), .64f, .2f);
            Spike(new Vector3(0, x, y), .64f, .2f);
        }
        return [.. vertices];
    }

    private static float Smooth(float from, float to, float x)
    {
        var t = Math.Clamp((x - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Studio light: white from the upper left, rose from the lower right and slow moving bands.</summary>
    private static (float Light, float Rose) Shade(Vector3 n, float x, float y, float time)
    {
        float rx = 2 * n.Z * n.X, ry = 2 * n.Z * n.Y, rz = 2 * n.Z * n.Z - 1;
        var white = Smooth(.35f, .95f, -.62f * rx + .62f * ry + .48f * rz);
        var rose = Smooth(.25f, .9f, .66f * rx - .6f * ry + .45f * rz);
        var band = MathF.Pow(.5f + .5f * MathF.Sin(3.4f * ry - 2.3f * rx + 2.6f * x - 1.4f * y + time * .5f), 5);
        return (MathF.Min(1, .16f + .85f * white + .34f * band + .28f * MathF.Pow(1 - n.Z, 2.2f) + .62f * rose), rose);
    }

    /// <summary>The star in <paramref name="rows"/> rows of twice as many columns, row after row.</summary>
    public static Letter[] Draw(int rows, float yaw, float time)
    {
        const int across = 2, down = 4; // samples in each character, which is twice as tall as wide
        int columns = rows * 2, width = columns * across, height = rows * down;
        var depth = new float[width * height];
        var lit = new (float Light, float Rose)[width * height];
        Array.Fill(depth, float.NegativeInfinity);
        float c = MathF.Cos(yaw), s = MathF.Sin(yaw), ct = MathF.Cos(.05f), st = MathF.Sin(.05f), scale = rows * 1.94f;
        Vector3 Turn(Vector3 v)
        {
            float x = c * v.X + s * v.Z, z = c * v.Z - s * v.X;
            return new(x, ct * v.Y - st * z, st * v.Y + ct * z);
        }
        (float X, float Y, Vector3 At, Vector3 Normal) Project(Vertex vertex)
        {
            var at = Turn(vertex.At);
            var near = 5 / (5 - at.Z);
            return (width / 2f + at.X * near * scale, height / 2f - at.Y * near * scale, at, Turn(vertex.Normal));
        }

        for (var i = 0; i < Mesh.Length; i += 3)
        {
            var (p, q, r) = (Project(Mesh[i]), Project(Mesh[i + 1]), Project(Mesh[i + 2]));
            var area = (q.X - p.X) * (r.Y - p.Y) - (r.X - p.X) * (q.Y - p.Y);
            if (MathF.Abs(area) < 1e-9f || p.Normal.Z + q.Normal.Z + r.Normal.Z <= 0) continue;
            int left = Math.Max(0, (int)MathF.Floor(MathF.Min(p.X, MathF.Min(q.X, r.X)))), right = Math.Min(width - 1, (int)MathF.Ceiling(MathF.Max(p.X, MathF.Max(q.X, r.X))));
            int top = Math.Max(0, (int)MathF.Floor(MathF.Min(p.Y, MathF.Min(q.Y, r.Y)))), bottom = Math.Min(height - 1, (int)MathF.Ceiling(MathF.Max(p.Y, MathF.Max(q.Y, r.Y))));
            for (var row = top; row <= bottom; row++)
                for (var column = left; column <= right; column++)
                {
                    float x = column + .5f, y = row + .5f;
                    var a = ((q.X - x) * (r.Y - y) - (r.X - x) * (q.Y - y)) / area;
                    var b = ((r.X - x) * (p.Y - y) - (p.X - x) * (r.Y - y)) / area;
                    var d = 1 - a - b;
                    if (a < 0 || b < 0 || d < 0) continue;
                    var at = a * p.At + b * q.At + d * r.At;
                    var index = row * width + column;
                    if (at.Z <= depth[index]) continue;
                    var normal = Vector3.Normalize(a * p.Normal + b * q.Normal + d * r.Normal);
                    depth[index] = at.Z;
                    lit[index] = Shade(normal with { Z = MathF.Max(0, normal.Z) }, at.X, at.Y, time);
                }
        }

        var letters = new Letter[rows * columns];
        for (var y = 0; y < rows; y++)
            for (var x = 0; x < columns; x++)
            {
                float light = 0, rose = 0;
                var hits = 0;
                for (var part = 0; part < across * down; part++)
                {
                    var index = (y * down + part / across) * width + x * across + part % across;
                    if (float.IsNegativeInfinity(depth[index])) continue;
                    hits++;
                    light += lit[index].Light;
                    rose += lit[index].Rose;
                }
                var strength = hits == 0 ? 0 : light / hits * MathF.Min(1, MathF.Pow(hits / (float)(across * down) * 1.7f, .7f));
                var glyph = hits == 0 ? ' ' : Ramp[Math.Min(Ramp.Length - 1, (int)(strength * Ramp.Length + Grain(x, y) * .5f))];
                letters[y * columns + x] = glyph == ' ' ? new(' ', 0, 0) : new(glyph, MathF.Min(1, rose / hits * .95f), MathF.Min(1, strength));
            }
        return letters;
    }

    /// <summary>Always the same number from 0 to 1 for a cell, so neighbours of equal light do not all pick one letter.</summary>
    private static float Grain(int x, int y)
    {
        unchecked
        {
            var n = ((x + 11) * 374761393) ^ ((y + 7) * 668265263) ^ (12 * 1274126177);
            n = (n ^ (int)((uint)n >> 13)) * 1103515245;
            return (uint)(n ^ (int)((uint)n >> 16)) / 4294967296f;
        }
    }
}
