// Rengine : Snow - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;

namespace Rengine.Snow
{
    /// <summary>
    /// A thin layer of water on top of a height field (rain puddles, meltwater). Water flows
    /// to lower places, levels out, runs into an optional drain and slowly evaporates.
    /// </summary>
    public class WaterFlow : RengineModule
    {
        float[] w;
        float drained;

        public WaterFlow(HeightField floor)
        {
            if (floor == null) throw new ArgumentNullException("floor");
            Floor = floor;
            w = new float[floor.Count];
        }

        public override string Name { get { return SnowInfo.Name + " / Water"; } }
        public override string Version { get { return SnowInfo.Version; } }

        /// <summary>The ground the water lies on (usually the snowpack ground).</summary>
        public HeightField Floor { get; private set; }

        /// <summary>0..1, how fast water levels out per step.</summary>
        public float FlowRate = 0.45f;
        /// <summary>Water depth lost per second to evaporation and soaking in.</summary>
        public float Evaporation = 0.02f;
        /// <summary>
        /// Speed (world units per second) at which water runs toward the drain, as if the
        /// ground sloped slightly toward it.
        /// </summary>
        public float DrainFlowSpeed = 160f;

        /// <summary>X of the drain, or null for no drain.</summary>
        public float? DrainX;
        public float DrainWidth = 16f;
        /// <summary>Area of water the drain swallows per second.</summary>
        public float DrainRate = 2000f;
        /// <summary>Snow height melted per second under one unit of water depth.</summary>
        public float MeltSnowPerDepth = 0.3f;
        /// <summary>Water running into the drain melts snow around it (height per unit of water swallowed).</summary>
        public float DrainSnowMelt = 1.5f;

        /// <summary>Direct access to the water depth of each column.</summary>
        public float[] Depths { get { return w; } }

        /// <summary>Total water drained so far (area).</summary>
        public float Drained { get { return drained; } }

        public float TotalArea
        {
            get
            {
                double s = 0;
                for (int i = 0; i < w.Length; i++) s += w[i];
                return (float)(s * Floor.CellWidth);
            }
        }

        public float DepthAt(float x) { return w[Floor.ColumnAt(x)]; }

        /// <summary>Y of the water surface at x.</summary>
        public float SurfaceY(float x)
        {
            float d = DepthAt(x);
            return Floor.YDown ? Floor.SurfaceY(x) - d : Floor.SurfaceY(x) + d;
        }

        public void AddWater(float x, float area)
        {
            if (area <= 0) return;
            w[Floor.ColumnAt(x)] += area / Floor.CellWidth;
        }

        public void AddToColumn(int i, float depth)
        {
            if (depth <= 0 || i < 0 || i >= w.Length) return;
            w[i] += depth;
        }

        public void Clear() { Array.Clear(w, 0, w.Length); }

        /// <summary>Places the drain at a random x on the floor.</summary>
        public void PlaceDrainRandomly(RandomX random, float margin = 40f)
        {
            float lo = Floor.Left + margin, hi = Floor.Right - margin;
            if (hi <= lo) { lo = Floor.Left; hi = Floor.Right; }
            DrainX = random.Range(lo, hi);
        }

        public override void PostStep(World world, float dt)
        {
            if (Floor.Count != w.Length) Array.Resize(ref w, Floor.Count);
            var h = Floor.Columns;
            int n = w.Length;
            float rate = RMath.Clamp01(FlowRate) * 0.5f;

            // Level out: water moves from the higher water surface to the lower one.
            for (int pass = 0; pass < 2; pass++)
            {
                for (int k = 0; k < n - 1; k++)
                {
                    int i = pass == 0 ? k : n - 2 - k;
                    float a = h[i] + w[i], b = h[i + 1] + w[i + 1];
                    float diff = a - b;
                    float move = diff * rate;
                    if (move > 0) move = Math.Min(move, w[i]);
                    else move = Math.Max(move, -w[i + 1]);
                    w[i] -= move;
                    w[i + 1] += move;
                }
            }

            if (DrainX.HasValue)
            {
                int d = Floor.ColumnAt(DrainX.Value);
                // Run toward the drain (upwind order: nearest columns first, so water moves at
                // most one column per step and the speed stays DrainFlowSpeed).
                float frac = Math.Min(1f, DrainFlowSpeed * dt / Floor.CellWidth);
                for (int i = d - 1; i >= 0; i--)
                {
                    float move = w[i] * frac;
                    w[i] -= move;
                    w[i + 1] += move;
                }
                for (int i = d + 1; i < n; i++)
                {
                    float move = w[i] * frac;
                    w[i] -= move;
                    w[i - 1] += move;
                }
                // Swallow.
                int half = Math.Max(0, (int)(DrainWidth * 0.5f / Floor.CellWidth));
                float budget = DrainRate * dt / Floor.CellWidth;
                float swallowed = 0;
                for (int i = Math.Max(0, d - half); i <= Math.Min(n - 1, d + half) && budget > 0; i++)
                {
                    float take = Math.Min(w[i], budget);
                    w[i] -= take;
                    budget -= take;
                    swallowed += take;
                }
                drained += swallowed * Floor.CellWidth;
                if (swallowed > 0 && DrainSnowMelt > 0)
                {
                    int wide = half * 2 + 2;
                    float melt = swallowed * DrainSnowMelt / (2 * wide + 1);
                    for (int i = Math.Max(0, d - wide); i <= Math.Min(n - 1, d + wide); i++) h[i] = Math.Max(0, h[i] - melt);
                }
            }

            if (MeltSnowPerDepth > 0)
            {
                float k = MeltSnowPerDepth * dt;
                for (int i = 0; i < n; i++)
                    if (w[i] > 0 && h[i] > 0) h[i] = Math.Max(0, h[i] - w[i] * k);
            }

            if (Evaporation > 0)
            {
                float e = Evaporation * dt;
                for (int i = 0; i < n; i++) w[i] = w[i] > e ? w[i] - e : 0f;
            }
        }
    }
}
