// Rengine - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;

namespace Rengine
{
    /// <summary>Result of a circle touching a surface.</summary>
    public struct SurfaceContact
    {
        /// <summary>Unit normal pointing out of the surface.</summary>
        public Vec2 Normal;
        /// <summary>How deep the circle is inside the surface.</summary>
        public float Depth;
        /// <summary>Point on the surface.</summary>
        public Vec2 Point;
        /// <summary>Velocity of the surface at the point (for moving platforms).</summary>
        public Vec2 SurfaceVelocity;
    }

    /// <summary>
    /// Static or moving world geometry that bodies and particles collide with: ground,
    /// terrain, platforms, slopes. Surfaces are not bodies; they are never pushed.
    /// </summary>
    public interface ISurface
    {
        bool Enabled { get; }
        float Friction { get; }
        object Tag { get; }

        /// <summary>Returns true and fills the contact when a circle overlaps the surface.</summary>
        bool Collide(Vec2 center, float radius, out SurfaceContact contact);
    }

    /// <summary>
    /// A surface that only stops things coming from above. The world ignores a body that was
    /// already deep inside such a surface when the step began (it came from below, or the
    /// surface moved onto it), so it is not shot out of the top.
    /// </summary>
    public interface IOneWaySurface
    {
        bool IsOneWay { get; }
    }

    /// <summary>
    /// A 1D height map: columns of material standing on a base line. Works as terrain and as a
    /// pile of loose material (snow, sand) that can be added, taken and that slides down
    /// slopes steeper than the angle of repose.
    /// </summary>
    public class HeightField : ISurface, IOneWaySurface
    {
        float[] h;
        float cellWidth;

        /// <summary>
        /// Creates a height field from <paramref name="left"/> to left + count * cellWidth whose
        /// base line is at <paramref name="baseY"/>.
        /// </summary>
        public HeightField(float left, float baseY, int count, float cellWidth, bool yDown = true)
        {
            if (count < 1) throw new ArgumentOutOfRangeException("count");
            if (cellWidth <= 0) throw new ArgumentOutOfRangeException("cellWidth");
            h = new float[count];
            this.cellWidth = cellWidth;
            Left = left;
            BaseY = baseY;
            YDown = yDown;
            Enabled = true;
            Friction = 0.6f;
        }

        public bool Enabled { get; set; }
        public float Friction { get; set; }
        public object Tag { get; set; }

        public float Left;
        public float BaseY;
        /// <summary>True for screen coordinates (Y grows downward, material grows toward -Y).</summary>
        public bool YDown;
        /// <summary>Velocity of the whole field, for fields that ride on moving things.</summary>
        public Vec2 Velocity;
        /// <summary>Columns never grow above this height.</summary>
        public float MaxHeight = float.MaxValue;
        /// <summary>
        /// When true, material that slides past the first or last column falls off and is
        /// reported through <see cref="Spilled"/>. When false, the ends are walls.
        /// </summary>
        public bool OpenEdges;
        /// <summary>
        /// When true the field is a ledge: things land on it from above but pass under it.
        /// When false (ground) everything below the surface is solid.
        /// </summary>
        public bool OneWay;
        bool IOneWaySurface.IsOneWay { get { return OneWay; } }
        /// <summary>
        /// Optional per-column mask. Hidden columns are holes: nothing collides with them
        /// (for example the part of a ledge covered by something in front).
        /// </summary>
        public bool[] Hidden;

        public bool IsHidden(int column) { return Hidden != null && column >= 0 && column < Hidden.Length && Hidden[column]; }

        /// <summary>True when x is over the field and its column is not hidden.</summary>
        public bool IsSolidAt(float x) { return ContainsX(x) && !IsHidden(ColumnAt(x)); }

        /// <summary>Fires when material falls off an open edge: (x, amount as area).</summary>
        public event Action<float, float> Spilled;

        public int Count { get { return h.Length; } }
        public float CellWidth { get { return cellWidth; } }
        public float Right { get { return Left + h.Length * cellWidth; } }
        public float Width { get { return h.Length * cellWidth; } }

        public float this[int i]
        {
            get { return h[i]; }
            set { h[i] = Math.Max(0, Math.Min(MaxHeight, value)); }
        }

        /// <summary>Direct access to the columns (for fast loops and rendering).</summary>
        public float[] Columns { get { return h; } }

        /// <summary>Column index under x, clamped to the field.</summary>
        public int ColumnAt(float x) { return RMath.Clamp((int)Math.Floor((x - Left) / cellWidth), 0, h.Length - 1); }

        public float ColumnCenter(int i) { return Left + (i + 0.5f) * cellWidth; }

        public bool ContainsX(float x) { return x >= Left && x < Right; }

        /// <summary>Height at x, interpolated between column centers.</summary>
        public float HeightAt(float x)
        {
            float f = (x - Left) / cellWidth - 0.5f;
            int i = (int)Math.Floor(f);
            float t = f - i;
            if (i < 0) return h[0];
            if (i >= h.Length - 1) return h[h.Length - 1];
            return h[i] + (h[i + 1] - h[i]) * t;
        }

        /// <summary>Slope dh/dx at x.</summary>
        public float SlopeAt(float x)
        {
            float f = (x - Left) / cellWidth - 0.5f;
            int i = RMath.Clamp((int)Math.Floor(f), 0, h.Length - 2);
            if (h.Length < 2) return 0;
            return (h[i + 1] - h[i]) / cellWidth;
        }

        /// <summary>Y of the top of the material at x.</summary>
        public float SurfaceY(float x) { return YDown ? BaseY - HeightAt(x) : BaseY + HeightAt(x); }

        /// <summary>Total material as area (height * width).</summary>
        public float TotalArea
        {
            get
            {
                double s = 0;
                for (int i = 0; i < h.Length; i++) s += h[i];
                return (float)(s * cellWidth);
            }
        }

        public float MaxColumnHeight
        {
            get
            {
                float m = 0;
                for (int i = 0; i < h.Length; i++) if (h[i] > m) m = h[i];
                return m;
            }
        }

        public void Clear() { Array.Clear(h, 0, h.Length); }

        public void Fill(float height)
        {
            for (int i = 0; i < h.Length; i++) h[i] = Math.Max(0, Math.Min(MaxHeight, height));
        }

        /// <summary>
        /// Adds material of the given area at x, split between the two nearest columns.
        /// Returns the area actually added (less when MaxHeight is reached).
        /// </summary>
        public float AddArea(float x, float area)
        {
            if (area <= 0) return 0;
            float f = (x - Left) / cellWidth - 0.5f;
            int i = (int)Math.Floor(f);
            float t = f - i;
            float added = 0;
            added += AddToColumn(i, area * (1 - t) / cellWidth);
            added += AddToColumn(i + 1, area * t / cellWidth);
            return added * cellWidth;
        }

        /// <summary>
        /// Adds material as a smooth mound <paramref name="radius"/> wide on each side of x
        /// (for example the snow of a burst snowball). Returns the area actually added.
        /// </summary>
        public float AddArea(float x, float area, float radius)
        {
            if (area <= 0) return 0;
            if (radius <= cellWidth) return AddArea(x, area);
            int i0 = ColumnAt(x - radius), i1 = ColumnAt(x + radius);
            float wsum = 0;
            for (int i = i0; i <= i1; i++) wsum += MoundWeight(ColumnCenter(i) - x, radius);
            if (wsum <= 0) return AddArea(x, area);
            float added = 0;
            for (int i = i0; i <= i1; i++)
            {
                float w = MoundWeight(ColumnCenter(i) - x, radius) / wsum;
                if (w > 0) added += AddToColumn(i, area * w / cellWidth);
            }
            return added * cellWidth;
        }

        static float MoundWeight(float dx, float radius)
        {
            float u = Math.Abs(dx) / radius;
            return u >= 1 ? 0 : 0.5f + 0.5f * (float)Math.Cos(u * RMath.Pi);
        }

        /// <summary>Adds height to one column, returns the height actually added.</summary>
        public float AddToColumn(int i, float height)
        {
            i = RMath.Clamp(i, 0, h.Length - 1);
            float before = h[i];
            h[i] = Math.Min(MaxHeight, h[i] + height);
            return h[i] - before;
        }

        /// <summary>
        /// Removes up to <paramref name="maxArea"/> of material from columns within
        /// <paramref name="radius"/> of x (closest columns first). Returns the area removed.
        /// </summary>
        public float TakeArea(float x, float radius, float maxArea)
        {
            if (maxArea <= 0) return 0;
            int a = ColumnAt(x - radius), b = ColumnAt(x + radius);
            float available = 0;
            for (int i = a; i <= b; i++) available += h[i];
            available *= cellWidth;
            if (available <= 0) return 0;
            float frac = Math.Min(1f, maxArea / available);
            for (int i = a; i <= b; i++) h[i] -= h[i] * frac;
            return available * frac;
        }

        /// <summary>Removes material above a level everywhere (for example when melting).</summary>
        public float RemoveEverywhere(float height)
        {
            if (height <= 0) return 0;
            float removed = 0;
            for (int i = 0; i < h.Length; i++)
            {
                float r = Math.Min(h[i], height);
                h[i] -= r;
                removed += r;
            }
            return removed * cellWidth;
        }

        /// <summary>
        /// Lets material slide down slopes steeper than <paramref name="maxSlope"/> (rise per run,
        /// e.g. 0.8 for about 39 degrees). Material is conserved, except what falls off open edges.
        /// <paramref name="rate"/> (0..1) is how much of the excess moves per call.
        /// </summary>
        public void Relax(float maxSlope, float rate = 0.5f)
        {
            float allowed = maxSlope * cellWidth;
            rate = RMath.Clamp01(rate) * 0.5f;
            // Alternate sweep direction so material does not drift to one side.
            relaxFlip = !relaxFlip;
            int n = h.Length;
            for (int k = 0; k < n - 1; k++)
            {
                int i = relaxFlip ? k : n - 2 - k;
                float diff = h[i] - h[i + 1];
                float ex = Math.Abs(diff) - allowed;
                if (ex <= 0) continue;
                float move = ex * rate;
                if (diff > 0) { h[i] -= move; h[i + 1] += move; }
                else { h[i + 1] -= move; h[i] += move; }
            }
            if (OpenEdges)
            {
                SpillEdge(0, Left);
                SpillEdge(n - 1, Right);
            }
        }

        bool relaxFlip;

        void SpillEdge(int i, float x)
        {
            // An open edge acts as a neighbor of height 0.
            float ex = h[i] - allowedEdge();
            if (ex <= 0) return;
            float move = ex * 0.25f;
            h[i] -= move;
            var s = Spilled;
            if (s != null) s(x, move * cellWidth);
        }

        float allowedEdge() { return cellWidth * 0.8f; }

        public bool Collide(Vec2 center, float radius, out SurfaceContact contact)
        {
            contact = default(SurfaceContact);
            if (center.X < Left - radius || center.X > Right + radius) return false;
            if (OneWay)
            {
                if (center.X < Left || center.X >= Right) return false;
                if (YDown ? center.Y > BaseY : center.Y < BaseY) return false;
            }
            float x = RMath.Clamp(center.X, Left, Right - 1e-3f);
            if (Hidden != null && IsHidden(ColumnAt(x))) return false;
            float top = SurfaceY(x);
            float slope = SlopeAt(x);
            Vec2 n;
            float pen;
            if (YDown)
            {
                // surface y = BaseY - h(x)  ->  dy/dx = -slope; normal (dy/dx, -1)
                n = new Vec2(-slope, -1).Normalized;
                pen = (center.Y + radius) - top;
            }
            else
            {
                n = new Vec2(-slope, 1).Normalized;
                pen = top - (center.Y - radius);
            }
            if (pen <= 0) return false;
            contact.Normal = n;
            contact.Depth = pen * Math.Abs(n.Y);
            contact.Point = new Vec2(center.X, top);
            contact.SurfaceVelocity = Velocity;
            return true;
        }
    }

    /// <summary>
    /// A one-way horizontal platform (like the top edge of a window): things land on it from
    /// above and pass through from below. Move it with <see cref="MoveTo"/> to carry bodies.
    /// </summary>
    public class PlatformSurface : ISurface, IOneWaySurface
    {
        public PlatformSurface(float left, float top, float right, bool yDown = true)
        {
            Left = left; Top = top; Right = right; YDown = yDown;
            Enabled = true;
            Friction = 0.6f;
        }

        public bool Enabled { get; set; }
        public float Friction { get; set; }
        public object Tag { get; set; }

        public float Left, Right, Top;
        public bool YDown;
        public Vec2 Velocity;

        public float Width { get { return Right - Left; } }
        public bool IsOneWay { get { return true; } }

        /// <summary>Moves the platform and sets its velocity from the movement over dt seconds.</summary>
        public void MoveTo(float left, float top, float width, float dt)
        {
            if (dt > 0) Velocity = new Vec2((left - Left) / dt, (top - Top) / dt);
            Left = left; Top = top; Right = left + width;
        }

        public bool Collide(Vec2 center, float radius, out SurfaceContact contact)
        {
            contact = default(SurfaceContact);
            if (center.X < Left || center.X > Right) return false;
            float pen;
            if (YDown)
            {
                if (center.Y > Top) return false; // below the line: pass through
                pen = center.Y + radius - Top;
                contact.Normal = new Vec2(0, -1);
            }
            else
            {
                if (center.Y < Top) return false;
                pen = Top - (center.Y - radius);
                contact.Normal = new Vec2(0, 1);
            }
            if (pen <= 0) return false;
            contact.Depth = pen;
            contact.Point = new Vec2(center.X, Top);
            contact.SurfaceVelocity = Velocity;
            return true;
        }
    }

    /// <summary>A solid line segment (two-sided): slopes, ramps, walls.</summary>
    public class SegmentSurface : ISurface
    {
        public SegmentSurface(Vec2 a, Vec2 b)
        {
            A = a; B = b;
            Enabled = true;
            Friction = 0.5f;
        }

        public bool Enabled { get; set; }
        public float Friction { get; set; }
        public object Tag { get; set; }
        public Vec2 A, B;
        public Vec2 Velocity;

        public Vec2 ClosestPoint(Vec2 p)
        {
            Vec2 ab = B - A;
            float l2 = ab.LengthSquared;
            if (l2 < 1e-12f) return A;
            float t = RMath.Clamp01(Vec2.Dot(p - A, ab) / l2);
            return A + ab * t;
        }

        public bool Collide(Vec2 center, float radius, out SurfaceContact contact)
        {
            contact = default(SurfaceContact);
            Vec2 q = ClosestPoint(center);
            Vec2 d = center - q;
            float dist2 = d.LengthSquared;
            if (dist2 >= radius * radius) return false;
            float dist = (float)Math.Sqrt(dist2);
            Vec2 n = dist > 1e-6f ? d / dist : (B - A).Perp.Normalized;
            contact.Normal = n;
            contact.Depth = radius - dist;
            contact.Point = q;
            contact.SurfaceVelocity = Velocity;
            return true;
        }
    }
}
