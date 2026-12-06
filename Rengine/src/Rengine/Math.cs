// Rengine - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;
using System.Globalization;

namespace Rengine
{
    /// <summary>A 2D vector of floats.</summary>
    [Serializable]
    public struct Vec2 : IEquatable<Vec2>
    {
        public float X;
        public float Y;

        public Vec2(float x, float y) { X = x; Y = y; }

        public static readonly Vec2 Zero = new Vec2(0, 0);
        public static readonly Vec2 One = new Vec2(1, 1);
        public static readonly Vec2 UnitX = new Vec2(1, 0);
        public static readonly Vec2 UnitY = new Vec2(0, 1);

        public float Length { get { return (float)Math.Sqrt(X * X + Y * Y); } }
        public float LengthSquared { get { return X * X + Y * Y; } }

        /// <summary>Unit vector in the same direction, or zero for a (near) zero vector.</summary>
        public Vec2 Normalized
        {
            get
            {
                float l = Length;
                return l > 1e-12f ? new Vec2(X / l, Y / l) : Zero;
            }
        }

        /// <summary>The vector rotated 90 degrees (counter-clockwise in a Y-up frame).</summary>
        public Vec2 Perp { get { return new Vec2(-Y, X); } }

        public static Vec2 operator +(Vec2 a, Vec2 b) { return new Vec2(a.X + b.X, a.Y + b.Y); }
        public static Vec2 operator -(Vec2 a, Vec2 b) { return new Vec2(a.X - b.X, a.Y - b.Y); }
        public static Vec2 operator -(Vec2 a) { return new Vec2(-a.X, -a.Y); }
        public static Vec2 operator *(Vec2 a, float k) { return new Vec2(a.X * k, a.Y * k); }
        public static Vec2 operator *(float k, Vec2 a) { return new Vec2(a.X * k, a.Y * k); }
        public static Vec2 operator /(Vec2 a, float k) { return new Vec2(a.X / k, a.Y / k); }
        public static bool operator ==(Vec2 a, Vec2 b) { return a.X == b.X && a.Y == b.Y; }
        public static bool operator !=(Vec2 a, Vec2 b) { return !(a == b); }

        public static float Dot(Vec2 a, Vec2 b) { return a.X * b.X + a.Y * b.Y; }
        /// <summary>2D cross product (z component of the 3D cross product).</summary>
        public static float Cross(Vec2 a, Vec2 b) { return a.X * b.Y - a.Y * b.X; }
        public static float Distance(Vec2 a, Vec2 b) { return (a - b).Length; }
        public static float DistanceSquared(Vec2 a, Vec2 b) { return (a - b).LengthSquared; }
        public static Vec2 Lerp(Vec2 a, Vec2 b, float t) { return new Vec2(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t); }
        public static Vec2 Min(Vec2 a, Vec2 b) { return new Vec2(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)); }
        public static Vec2 Max(Vec2 a, Vec2 b) { return new Vec2(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)); }

        /// <summary>Unit vector at the given angle in radians.</summary>
        public static Vec2 FromAngle(float radians) { return new Vec2((float)Math.Cos(radians), (float)Math.Sin(radians)); }

        public Vec2 Rotate(float radians)
        {
            float c = (float)Math.Cos(radians), s = (float)Math.Sin(radians);
            return new Vec2(X * c - Y * s, X * s + Y * c);
        }

        /// <summary>The vector shortened to at most <paramref name="max"/> length.</summary>
        public Vec2 ClampLength(float max)
        {
            float l2 = LengthSquared;
            if (l2 <= max * max || l2 < 1e-24f) return this;
            return this * (max / (float)Math.Sqrt(l2));
        }

        public bool Equals(Vec2 other) { return X == other.X && Y == other.Y; }
        public override bool Equals(object obj) { return obj is Vec2 && Equals((Vec2)obj); }
        public override int GetHashCode() { unchecked { return (X.GetHashCode() * 397) ^ Y.GetHashCode(); } }

        public override string ToString()
        {
            return "(" + X.ToString("0.###", CultureInfo.InvariantCulture) + ", " + Y.ToString("0.###", CultureInfo.InvariantCulture) + ")";
        }
    }

    /// <summary>An axis-aligned rectangle.</summary>
    [Serializable]
    public struct RRect
    {
        public float Left, Top, Right, Bottom;

        public RRect(float left, float top, float right, float bottom)
        {
            Left = left; Top = top; Right = right; Bottom = bottom;
        }

        public static RRect FromSize(float x, float y, float width, float height) { return new RRect(x, y, x + width, y + height); }

        public float Width { get { return Right - Left; } }
        public float Height { get { return Bottom - Top; } }
        public Vec2 Center { get { return new Vec2((Left + Right) * 0.5f, (Top + Bottom) * 0.5f); } }

        public bool Contains(Vec2 p) { return p.X >= Left && p.X <= Right && p.Y >= Top && p.Y <= Bottom; }

        public bool Intersects(RRect o) { return Left < o.Right && o.Left < Right && Top < o.Bottom && o.Top < Bottom; }

        public RRect Offset(Vec2 d) { return new RRect(Left + d.X, Top + d.Y, Right + d.X, Bottom + d.Y); }

        public override string ToString()
        {
            return "[" + Left.ToString(CultureInfo.InvariantCulture) + ", " + Top.ToString(CultureInfo.InvariantCulture) + " - " +
                   Right.ToString(CultureInfo.InvariantCulture) + ", " + Bottom.ToString(CultureInfo.InvariantCulture) + "]";
        }
    }

    /// <summary>Small math helpers.</summary>
    public static class RMath
    {
        public const float Pi = (float)Math.PI;
        public const float TwoPi = (float)(Math.PI * 2);
        public const float Deg2Rad = (float)(Math.PI / 180);
        public const float Rad2Deg = (float)(180 / Math.PI);

        public static float Clamp(float v, float min, float max) { return v < min ? min : (v > max ? max : v); }
        public static int Clamp(int v, int min, int max) { return v < min ? min : (v > max ? max : v); }
        public static float Clamp01(float v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }
        public static float Lerp(float a, float b, float t) { return a + (b - a) * t; }

        /// <summary>Moves <paramref name="value"/> toward <paramref name="target"/> by at most <paramref name="maxDelta"/>.</summary>
        public static float Approach(float value, float target, float maxDelta)
        {
            if (value < target) return Math.Min(value + maxDelta, target);
            return Math.Max(value - maxDelta, target);
        }

        public static float SmoothStep(float edge0, float edge1, float x)
        {
            float t = Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3 - 2 * t);
        }

        /// <summary>Frame-rate independent exponential smoothing factor for a time constant in seconds.</summary>
        public static float SmoothFactor(float dt, float timeConstant)
        {
            if (timeConstant <= 0) return 1;
            return 1 - (float)Math.Exp(-dt / timeConstant);
        }

        /// <summary>Smooth 1D value noise in about [-1, 1]. Same input, same output.</summary>
        public static float Noise1(float x, int seed)
        {
            int i = (int)Math.Floor(x);
            float f = x - i;
            float a = Hash(i, seed), b = Hash(i + 1, seed);
            float t = f * f * (3 - 2 * f);
            return a + (b - a) * t;
        }

        static float Hash(int n, int seed)
        {
            unchecked
            {
                uint h = (uint)n * 374761393u + (uint)seed * 668265263u;
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / (float)0x7FFFFF - 1f;
            }
        }
    }

    /// <summary>
    /// Fast deterministic random numbers (xorshift128+). The same seed always gives the same
    /// sequence on every platform, so simulations can be replayed.
    /// </summary>
    public sealed class RandomX
    {
        ulong s0, s1;

        public RandomX(ulong seed) { Reseed(seed); }

        public RandomX() : this((ulong)DateTime.UtcNow.Ticks) { }

        public void Reseed(ulong seed)
        {
            // splitmix64 to spread the seed bits
            s0 = SplitMix(ref seed);
            s1 = SplitMix(ref seed);
            if (s0 == 0 && s1 == 0) s1 = 1;
        }

        static ulong SplitMix(ref ulong x)
        {
            unchecked
            {
                ulong z = (x += 0x9E3779B97F4A7C15UL);
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        public ulong NextULong()
        {
            unchecked
            {
                ulong x = s0, y = s1;
                s0 = y;
                x ^= x << 23;
                s1 = x ^ y ^ (x >> 17) ^ (y >> 26);
                return s1 + y;
            }
        }

        /// <summary>Float in [0, 1).</summary>
        public float NextFloat() { return (NextULong() >> 40) * (1f / (1UL << 24)); }

        /// <summary>Float in [min, max).</summary>
        public float Range(float min, float max) { return min + (max - min) * NextFloat(); }

        /// <summary>Int in [min, max).</summary>
        public int Range(int min, int max)
        {
            if (max <= min) return min;
            return min + (int)(NextULong() % (ulong)(max - min));
        }

        public bool Chance(float probability) { return NextFloat() < probability; }

        public float Sign() { return (NextULong() & 1) == 0 ? -1f : 1f; }

        /// <summary>Normally distributed float (mean 0, standard deviation 1).</summary>
        public float Gaussian()
        {
            float u1 = 1f - NextFloat(), u2 = NextFloat();
            return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }

        public Vec2 InsideCircle(float radius)
        {
            float a = NextFloat() * RMath.TwoPi;
            float r = radius * (float)Math.Sqrt(NextFloat());
            return new Vec2((float)Math.Cos(a) * r, (float)Math.Sin(a) * r);
        }
    }
}
