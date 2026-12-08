// Rengine : Snow - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;
using System.Collections.Generic;

namespace Rengine.Snow
{
    /// <summary>
    /// Blowing snow: strong wind lifts snow from the surface of every pile and carries it
    /// downwind. Snow builds drifts against walls (closed pile ends) and in the lee of
    /// higher snow, and blows off open ledge ends. The moving snow is shown as puffs of
    /// <see cref="PrecipitationKind.Drift"/> particles.
    /// </summary>
    public class SnowDrift : RengineModule
    {
        readonly Dictionary<HeightField, float> blownOff = new Dictionary<HeightField, float>();
        float puffDebt;

        public override string Name { get { return SnowInfo.Name + " / Drift"; } }
        public override string Version { get { return SnowInfo.Version; } }

        /// <summary>Wind speed (world units per second) at which snow starts to blow.</summary>
        public float ThresholdSpeed = 120f;
        /// <summary>Snow height per second the wind lifts at twice the threshold speed.</summary>
        public float ErosionPerSecond = 2f;
        /// <summary>A column in the lee of an upwind column this much higher keeps its snow.</summary>
        public float ShelterHeight = 2.5f;
        /// <summary>Drift puffs per unit of snow area moved.</summary>
        public float PuffsPerArea = 0.25f;
        /// <summary>Most puffs per second, whatever the wind.</summary>
        public float MaxPuffsPerSecond = 400f;
        /// <summary>Size of a drift puff.</summary>
        public float PuffSize = 3f;
        /// <summary>Snow blown off an open ledge end is released in clumps of this area.</summary>
        public float BlowOffChunkArea = 40f;
        /// <summary>When false, only the ground pile drifts.</summary>
        public bool IncludeLedges = true;

        /// <summary>Snow area moved by the wind in the last step.</summary>
        public float LastMoved { get; private set; }

        public override void PostStep(World world, float dt)
        {
            LastMoved = 0;
            var pack = world.GetModule<Snowpack>();
            var weather = world.GetModule<WeatherSystem>();
            if (pack == null || weather == null || ThresholdSpeed <= 0) return;
            var wind = weather.Wind;
            if (wind == null || !wind.Enabled) return;
            float baseW = wind.Velocity.X;
            if (Math.Abs(baseW) * (1f + wind.Gustiness) < ThresholdSpeed) return;
            int dir = baseW > 0 ? 1 : -1;
            var precip = world.GetModule<Precipitation>();
            var fields = pack.Fields;
            float moved = 0;

            for (int fi = 0; fi < fields.Count; fi++)
            {
                var f = fields[fi];
                if (!f.Enabled) continue;
                bool ledge = pack.IsLedge(f);
                if (ledge && !IncludeLedges) continue;
                var h = f.Columns;
                int n = h.Length;
                float cw = f.CellWidth;
                float fieldMoved = 0;
                // walk from the downwind end, so each bit of snow moves one column per step
                for (int k = 0; k < n; k++)
                {
                    int i = dir > 0 ? n - 1 - k : k;
                    if (h[i] <= 0 || f.IsHidden(i)) continue;
                    float x = f.ColumnCenter(i);
                    float u = Math.Abs(baseW) * wind.GustFactor(new Vec2(x, f.BaseY), world.Time);
                    float ex = u / ThresholdSpeed - 1f;
                    if (ex <= 0) continue;
                    int up = i - dir;
                    if (up >= 0 && up < n && !f.IsHidden(up) && h[up] - h[i] > ShelterHeight) continue; // lee
                    float e = Math.Min(h[i], ErosionPerSecond * Math.Min(ex, 3f) * dt);
                    if (e <= 0) continue;
                    int to = i + dir;
                    if (to < 0 || to >= n || f.IsHidden(to))
                    {
                        if (!f.OpenEdges) continue;   // closed end: a wall, snow piles up against it
                        h[i] -= e;
                        float acc;
                        blownOff.TryGetValue(f, out acc);
                        acc += e * cw;
                        if (acc >= BlowOffChunkArea)
                        {
                            float ex2 = dir > 0 ? f.Right + 2f : f.Left - 2f;
                            if (to >= 0 && to < n) ex2 = f.ColumnCenter(to);
                            pack.Release(f, new Vec2(ex2, f.SurfaceY(x)), acc);
                            acc = 0;
                        }
                        blownOff[f] = acc;
                    }
                    else
                    {
                        float room = f.MaxHeight - h[to];
                        if (room <= 0) continue;
                        if (e > room) e = room;
                        h[i] -= e;
                        h[to] += e;
                    }
                    fieldMoved += e * cw;
                }
                moved += fieldMoved;

                // puffs of blowing snow over this pile
                if (precip != null && fieldMoved > 0)
                {
                    puffDebt += Math.Min(fieldMoved * PuffsPerArea, MaxPuffsPerSecond * dt);
                    int tries = 0;
                    while (puffDebt >= 1f && tries++ < 64)
                    {
                        int i = world.Random.Range(0, n);
                        if (h[i] < 0.5f || f.IsHidden(i)) continue;
                        puffDebt -= 1f;
                        float x = f.ColumnCenter(i) + world.Random.Range(-cw, cw);
                        Vec2 up = f.YDown ? new Vec2(0, -1) : new Vec2(0, 1);
                        Vec2 pos = new Vec2(x, f.SurfaceY(x)) + up * world.Random.Range(0f, PuffSize * 2f);
                        Vec2 v = new Vec2(baseW * world.Random.Range(0.5f, 1.1f), 0) + up * world.Random.Range(10f, 60f) * (PuffSize / 3f);
                        precip.SpawnDrift(pos, v, PuffSize * world.Random.Range(0.6f, 1.4f), world.Random.Range(0.5f, 1.6f));
                    }
                    if (puffDebt > 8f) puffDebt = 8f;
                }
            }
            LastMoved = moved;
        }
    }
}
