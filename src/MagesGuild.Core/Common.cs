using System;
using System.Collections.Generic;

namespace MagesGuild.Core;

/// <summary>Small engine-free 3D vector.</summary>
public readonly record struct V3(double X, double Y, double Z)
{
    public static V3 operator +(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static V3 operator -(V3 a, V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public double HorizontalDistanceTo(V3 o) => Math.Sqrt((X - o.X) * (X - o.X) + (Z - o.Z) * (Z - o.Z));
    public override string ToString() => $"({X:0}, {Y:0}, {Z:0})";
}

/// <summary>Seeded randomness, so a world's Guild unfolds the same way in tests and replays.</summary>
public sealed class Rng
{
    private Random rand;
    public Rng(int seed) { rand = new Random(seed); }
    public double NextDouble() => rand.NextDouble();
    public int Next(int max) => rand.Next(max);
    public int Next(int min, int max) => rand.Next(min, max);
    public bool Chance(double p) => rand.NextDouble() < p;
    public T Pick<T>(IReadOnlyList<T> items) => items[rand.Next(items.Count)];
    public double Range(double a, double b) => a + (b - a) * rand.NextDouble();
    /// <summary>Re-seed after a load so a restored Guild does not repeat its first day.</summary>
    public void Reseed(int seed) => rand = new Random(seed);
}

public static class Mathx
{
    public static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    public static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
}
