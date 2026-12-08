// Rengine : Snow - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;
using System.Collections.Generic;

namespace Rengine.Snow
{
    /// <summary>
    /// Snow lying on the ground and on ledges. Every pile is a <see cref="HeightField"/> that is
    /// also a world surface, so bodies roll on the snow. Snow slides down steep slopes, falls
    /// off ledge edges, melts above the melting point and turns into water.
    /// </summary>
    public class Snowpack : RengineModule
    {
        readonly List<HeightField> fields = new List<HeightField>();
        readonly HashSet<HeightField> ledges = new HashSet<HeightField>();
        readonly Dictionary<HeightField, float[]> spill = new Dictionary<HeightField, float[]>();

        public override string Name { get { return SnowInfo.Name + " / Snowpack"; } }
        public override string Version { get { return SnowInfo.Version; } }

        /// <summary>Steepest slope snow can hold (rise per run). 0.9 is about 42 degrees.</summary>
        public float ReposeSlope = 0.9f;
        /// <summary>0..1, how fast steep snow slides.</summary>
        public float SlideRate = 0.5f;
        /// <summary>Height melted per second for every degree above the melting point.</summary>
        public float MeltPerDegree = 0.35f;
        /// <summary>Used when no <see cref="WeatherSystem"/> is attached.</summary>
        public float FallbackTemperatureC = -2f;
        /// <summary>Melted snow becomes this much water (by area).</summary>
        public float WaterPerSnow = 0.3f;
        /// <summary>Repose slope on ledges. NaN = same as <see cref="ReposeSlope"/>.</summary>
        public float LedgeReposeSlope = float.NaN;
        /// <summary>
        /// Ledge snow gets a rounded end: a column may be at most
        /// LedgeEdgeBase + LedgeEdgeSlope * (columns from the nearest end) high. The excess
        /// falls off the end. Set LedgeEdgeSlope to 0 to turn this off.
        /// </summary>
        public float LedgeEdgeBase = 1.5f;
        public float LedgeEdgeSlope = 1.9f;
        /// <summary>Snow falling off a ledge end is collected until this much area, then released as one chunk.</summary>
        public float SpillChunkArea = 90f;
        /// <summary>Ledges melt this much faster than the ground (less mass, wind, warm walls).</summary>
        public float LedgeMeltFactor = 1.5f;
        /// <summary>Melting stops getting faster above this many degrees over the melting point.</summary>
        public float MaxMeltDegrees = float.MaxValue;
        /// <summary>
        /// When nothing is snowing, ground snow thinner than this slowly disappears (so no thin
        /// line stays forever). 0 = off.
        /// </summary>
        public float ThinLayerHeight = 0f;
        /// <summary>Height per second a thin layer loses.</summary>
        public float ThinLayerDecay = 0f;

        /// <summary>The main ground pile, if one was created.</summary>
        public HeightField Ground { get; private set; }
        public IList<HeightField> Fields { get { return fields.AsReadOnly(); } }

        /// <summary>Fires when snow comes loose (ledge edge, dumped ledge): (source pile, position, area).</summary>
        public event Action<HeightField, Vec2, float> SnowReleased;
        /// <summary>Fires right before a pile's snow is shaken loose (the pile is still in place).</summary>
        public event Action<HeightField> Dumping;
        /// <summary>Fires when snow melts: (field, area of snow melted).</summary>
        public event Action<HeightField, float> Melted;

        /// <summary>Creates the ground pile and adds it to the world as a surface.</summary>
        public HeightField CreateGround(float left, float baseY, float width, float cellWidth = 4f, float maxHeight = float.MaxValue)
        {
            int n = Math.Max(1, (int)Math.Ceiling(width / cellWidth));
            var f = new HeightField(left, baseY, n, cellWidth, World == null || World.Gravity.Y >= 0);
            f.MaxHeight = maxHeight;
            f.Tag = this;
            Ground = f;
            AddField(f, false);
            return f;
        }

        /// <summary>
        /// Creates a ledge pile (for example the top of a window or a roof). Snow falls off its
        /// open ends and comes loose when the ledge moves (<see cref="Dump"/>).
        /// </summary>
        public HeightField CreateLedge(float left, float top, float width, float cellWidth = 4f, float maxHeight = 40f)
        {
            int n = Math.Max(1, (int)Math.Ceiling(width / cellWidth));
            var f = new HeightField(left, top, n, cellWidth, World == null || World.Gravity.Y >= 0);
            f.MaxHeight = maxHeight;
            f.OpenEdges = true;
            f.OneWay = true;
            f.Tag = this;
            f.Spilled += (x, area) => Release(f, new Vec2(x, f.SurfaceY(x)), area);
            AddField(f, true);
            return f;
        }

        void AddField(HeightField f, bool ledge)
        {
            fields.Add(f);
            if (ledge) ledges.Add(f);
            if (World != null) World.AddSurface(f);
        }

        /// <summary>Removes a pile. With dump = true its snow comes loose first.</summary>
        public void RemoveField(HeightField f, bool dump = true)
        {
            if (!fields.Remove(f)) return;
            if (dump) Dump(f);
            ledges.Remove(f);
            spill.Remove(f);
            if (World != null) World.RemoveSurface(f);
            if (Ground == f) Ground = null;
        }

        public bool Owns(ISurface surface)
        {
            var f = surface as HeightField;
            return f != null && f.Tag == this;
        }

        public bool IsLedge(HeightField f) { return ledges.Contains(f); }

        /// <summary>
        /// Moves a ledge. Small moves carry the snow along; big jumps (more than
        /// <paramref name="keepTolerance"/>) shake all of it loose.
        /// </summary>
        public void MoveLedge(HeightField f, float left, float top, float dt, float keepTolerance = 6f)
        {
            float dx = left - f.Left, dy = top - f.BaseY;
            if (Math.Abs(dx) > keepTolerance || Math.Abs(dy) > keepTolerance) Dump(f);
            f.Velocity = dt > 0 ? new Vec2(dx / dt, dy / dt) : Vec2.Zero;
            f.Left = left;
            f.BaseY = top;
        }

        /// <summary>Shakes loose all (or a fraction) of the snow of a pile.</summary>
        public float Dump(HeightField f, float fraction = 1f)
        {
            fraction = RMath.Clamp01(fraction);
            var dh = Dumping;
            if (dh != null) dh(f);
            float total = 0;
            var h = f.Columns;
            // Release in clumps of a few columns so the falling snow looks like chunks.
            int clump = Math.Max(1, (int)(12f / f.CellWidth));
            for (int i = 0; i < h.Length; i += clump)
            {
                float area = 0;
                int end = Math.Min(h.Length, i + clump);
                for (int j = i; j < end; j++)
                {
                    float take = h[j] * fraction;
                    h[j] -= take;
                    area += take * f.CellWidth;
                }
                if (area <= 0) continue;
                total += area;
                float x = f.Left + (i + end) * 0.5f * f.CellWidth;
                Release(f, new Vec2(x, f.SurfaceY(x)), area);
            }
            return total;
        }

        internal void Release(HeightField f, Vec2 pos, float area)
        {
            var h = SnowReleased;
            if (h != null) h(f, pos, area);
        }

        /// <summary>
        /// Adds snow at a point. The snow goes to the highest pile under the point that is not
        /// above the point (within <paramref name="tolerance"/>). Returns the area added.
        /// </summary>
        public float Deposit(Vec2 position, float area, float tolerance = 2f)
        {
            var f = FieldUnder(position, tolerance);
            return f == null ? 0 : f.AddArea(position.X, area);
        }

        /// <summary>Like <see cref="Deposit(Vec2, float, float)"/>, but spreads the snow as a mound of the given radius.</summary>
        public float Deposit(Vec2 position, float area, float tolerance, float spreadRadius)
        {
            var f = FieldUnder(position, tolerance);
            return f == null ? 0 : f.AddArea(position.X, area, spreadRadius);
        }

        /// <summary>The pile whose surface is closest below the point, or null.</summary>
        public HeightField FieldUnder(Vec2 position, float tolerance = 2f)
        {
            HeightField best = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < fields.Count; i++)
            {
                var f = fields[i];
                if (!f.Enabled || !f.IsSolidAt(position.X)) continue;
                float sy = f.SurfaceY(position.X);
                float below = f.YDown ? sy - position.Y : position.Y - sy; // distance from point down to the surface
                if (below < -tolerance) continue;
                if (below < bestDist) { bestDist = below; best = f; }
            }
            return best;
        }

        /// <summary>
        /// The pile a point is on or in: the point is inside its snow, or at most
        /// <paramref name="grab"/> above the surface. Null when there is none.
        /// </summary>
        public HeightField FieldAt(Vec2 point, float grab = 8f)
        {
            HeightField best = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < fields.Count; i++)
            {
                var f = fields[i];
                if (!f.Enabled || !f.IsSolidAt(point.X)) continue;
                float sy = f.SurfaceY(point.X);
                bool inside = f.YDown ? point.Y >= sy - grab && point.Y <= f.BaseY + 2f
                                      : point.Y <= sy + grab && point.Y >= f.BaseY - 2f;
                if (!inside) continue;
                float d = Math.Abs(point.Y - sy);
                if (d < bestDist) { bestDist = d; best = f; }
            }
            return best;
        }

        /// <summary>
        /// Pushes snow like a shovel or plow blade that moves from <paramref name="fromX"/> to
        /// <paramref name="toX"/> at height <paramref name="bladeY"/>: snow above the blade is
        /// cut off and piled up in front of it. Pushed past an open ledge end, it falls off.
        /// Call it every step while the blade moves. Returns the snow area moved.
        /// </summary>
        public float Shovel(HeightField f, float fromX, float toX, float bladeY)
        {
            if (f == null || toX == fromX) return 0;
            int dir = toX > fromX ? 1 : -1;
            float level = Math.Max(0, f.YDown ? f.BaseY - bladeY : bladeY - f.BaseY);
            float lo = Math.Max(f.Left, Math.Min(fromX, toX)), hi = Math.Min(f.Right - 1e-3f, Math.Max(fromX, toX));
            if (hi < lo) return 0;
            int i0 = f.ColumnAt(lo), i1 = f.ColumnAt(hi);
            var h = f.Columns;
            float cut = 0;
            for (int i = i0; i <= i1; i++)
            {
                if (f.IsHidden(i) || h[i] <= level) continue;
                cut += h[i] - level;
                h[i] = level;
            }
            cut *= f.CellWidth;
            if (cut <= 0) return 0;
            // the pile goes right in front of the blade, never behind it
            float r = Math.Max(f.CellWidth * 2f, (float)Math.Sqrt(cut) * 0.8f);
            float cx = toX + dir * (r + f.CellWidth);
            float rest = cut;
            if (!f.OpenEdges || (cx < f.Right && cx >= f.Left))
            {
                rest -= f.AddArea(cx, cut, r);
                if (rest > 1e-3f) rest -= f.AddArea(cx + dir * r, rest, r * 2f);   // pile full: spill forward
            }
            if (rest > 1e-3f)
            {
                if (f.OpenEdges)
                {
                    float ex = dir > 0 ? f.Right + 3f : f.Left - 3f;
                    Release(f, new Vec2(ex, f.YDown ? f.BaseY - 3f : f.BaseY + 3f), rest);
                }
                else
                {
                    // closed pile with no room ahead: put it back where it was cut
                    for (int i = i0; i <= i1 && rest > 1e-3f; i++)
                        rest -= f.AddToColumn(i, rest / f.CellWidth) * f.CellWidth;
                }
            }
            return cut - Math.Max(0, rest);
        }

        /// <summary>
        /// Shovel on whatever pile the blade is on (see <see cref="FieldAt"/>).
        /// Returns the snow area moved.
        /// </summary>
        public float Shovel(Vec2 from, Vec2 to, float grab = 8f)
        {
            var f = FieldAt(to, grab) ?? FieldAt(from, grab);
            return f == null ? 0 : Shovel(f, from.X, to.X, to.Y);
        }

        /// <summary>Snow depth at x on the ground pile.</summary>
        public float DepthAt(float x) { return Ground == null ? 0 : Ground.HeightAt(x); }

        public float TotalArea
        {
            get
            {
                float s = 0;
                for (int i = 0; i < fields.Count; i++) s += fields[i].TotalArea;
                return s;
            }
        }

        protected override void Attached(World world)
        {
            for (int i = 0; i < fields.Count; i++)
                if (!world.Surfaces.Contains(fields[i])) world.AddSurface(fields[i]);
        }

        protected override void Detached(World world)
        {
            for (int i = 0; i < fields.Count; i++) world.RemoveSurface(fields[i]);
        }

        public override void PostStep(World world, float dt)
        {
            var weather = world.GetModule<WeatherSystem>();
            float temp = weather != null ? weather.Current.TemperatureC : FallbackTemperatureC;
            float meltPoint = weather != null ? weather.MeltPointC : 0.5f;
            float melt = temp > meltPoint ? (temp - meltPoint) * MeltPerDegree * dt : 0f;
            if (melt > 0 && temp - meltPoint > MaxMeltDegrees) melt = MaxMeltDegrees * MeltPerDegree * dt;
            var water = world.GetModule<WaterFlow>();
            bool snowing = weather != null && weather.Current.Snow > 0.001f;

            if (!snowing && Ground != null && ThinLayerHeight > 0 && ThinLayerDecay > 0)
            {
                var gh = Ground.Columns;
                float d = ThinLayerDecay * dt;
                for (int i = 0; i < gh.Length; i++)
                    if (gh[i] > 0 && gh[i] < ThinLayerHeight) gh[i] = Math.Max(0, gh[i] - d);
            }

            for (int i = 0; i < fields.Count; i++)
            {
                var f = fields[i];
                if (!f.Enabled) continue;
                bool ledge = IsLedge(f);
                f.Relax(ledge && !float.IsNaN(LedgeReposeSlope) ? LedgeReposeSlope : ReposeSlope, SlideRate);
                if (ledge && LedgeEdgeSlope > 0) TaperEdges(f);
                if (melt > 0)
                {
                    float m = ledge ? melt * LedgeMeltFactor : melt;
                    if (water != null && water.Floor == f) MeltInto(f, m, water);
                    else
                    {
                        float area = f.RemoveEverywhere(m);
                        if (area > 0 && water != null && IsLedge(f))
                        {
                            // Ledge meltwater drips off both ends onto the ground.
                            water.AddWater(f.Left, area * WaterPerSnow * 0.5f);
                            water.AddWater(f.Right, area * WaterPerSnow * 0.5f);
                        }
                        RaiseMelted(f, area);
                    }
                }
            }
        }

        void TaperEdges(HeightField f)
        {
            var c = f.Columns;
            int n = c.Length;
            float[] acc;
            if (!spill.TryGetValue(f, out acc)) { acc = new float[2]; spill[f] = acc; }
            for (int i = 0; i < n; i++)
            {
                int e = Math.Min(i, n - 1 - i);
                float lim = LedgeEdgeBase + LedgeEdgeSlope * e;
                if (c[i] <= lim) continue;
                float ex = (c[i] - lim) * f.CellWidth;
                c[i] = lim;
                acc[i < n / 2 ? 0 : 1] += ex;
            }
            for (int side = 0; side < 2; side++)
            {
                if (acc[side] <= SpillChunkArea) continue;
                int col = side == 0 ? 0 : n - 1;
                if (!f.IsHidden(col))
                {
                    float x = side == 0 ? f.Left - 3f : f.Right + 3f;
                    float y = f.YDown ? f.BaseY - 3f : f.BaseY + 3f;
                    Release(f, new Vec2(x, y), acc[side]);
                }
                acc[side] = 0;
            }
        }

        void MeltInto(HeightField f, float melt, WaterFlow water)
        {
            var h = f.Columns;
            float total = 0;
            for (int i = 0; i < h.Length; i++)
            {
                float r = Math.Min(h[i], melt);
                if (r <= 0) continue;
                h[i] -= r;
                total += r;
                water.AddToColumn(i, r * WaterPerSnow);
            }
            RaiseMelted(f, total * f.CellWidth);
        }

        void RaiseMelted(HeightField f, float area)
        {
            if (area <= 0) return;
            var h = Melted;
            if (h != null) h(f, area);
        }
    }
}
