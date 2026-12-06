// Rengine : Snow - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;
using System.Collections.Generic;

namespace Rengine.Snow
{
    /// <summary>One icicle hanging under a ledge.</summary>
    public class Icicle
    {
        public HeightField Ledge { get; internal set; }
        /// <summary>Position along the ledge, relative to its left end.</summary>
        public float OffsetX;
        public float Length;
        public float MaxLength;
        public float Width;
        /// <summary>World X of the icicle.</summary>
        public float X { get { return Ledge.Left + OffsetX; } }
        /// <summary>World Y where the icicle hangs from (bottom of the ledge).</summary>
        public float RootY { get { return Ledge.BaseY; } }
    }

    /// <summary>
    /// Grows icicles under snowy ledges when it is around freezing (meltwater refreezes),
    /// melts them when it is warm, and drops them when their ledge loses its snow.
    /// </summary>
    public class IcicleSystem : RengineModule
    {
        readonly List<Icicle> icicles = new List<Icicle>();

        public override string Name { get { return SnowInfo.Name + " / Icicles"; } }
        public override string Version { get { return SnowInfo.Version; } }

        /// <summary>Icicles grow between these temperatures.</summary>
        public float GrowMinC = -8f, GrowMaxC = 1.5f;
        /// <summary>Length grown per second in ideal conditions.</summary>
        public float GrowthPerSecond = 0.6f;
        public float MeltPerSecond = 1.5f;
        /// <summary>A ledge needs this much snow (average height) to grow icicles.</summary>
        public float MinSnowDepth = 3f;
        /// <summary>Average spacing between icicles.</summary>
        public float Spacing = 28f;
        public float MaxLength = 40f;
        /// <summary>New icicles start at a random max length between this fraction and 1 of MaxLength.</summary>
        public float MinLengthFraction = 0.25f;
        /// <summary>Width range of new icicles.</summary>
        public float MinWidth = 2f, MaxWidth = 5f;
        /// <summary>Chance per second that a snowy ledge gets a new icicle.</summary>
        public float SeedChancePerSecond = 0.5f;
        /// <summary>When true, icicles grow at any temperature (they still melt when warm).</summary>
        public bool IgnoreTemperature;

        public IList<Icicle> Icicles { get { return icicles.AsReadOnly(); } }

        /// <summary>Fires when an icicle falls (ledge lost its snow or was removed).</summary>
        public event Action<Icicle> Dropped;

        /// <summary>Removes all icicles without dropping them.</summary>
        public void Clear() { icicles.Clear(); }

        /// <summary>Drops every icicle of a ledge now (fires <see cref="Dropped"/>).</summary>
        public void DropAll(HeightField ledge)
        {
            for (int i = icicles.Count - 1; i >= 0; i--)
            {
                var ic = icicles[i];
                if (ic.Ledge != ledge) continue;
                icicles.RemoveAt(i);
                var h = Dropped;
                if (h != null) h(ic);
            }
        }

        Snowpack subscribed;

        void Subscribe(World world)
        {
            var pack = world.GetModule<Snowpack>();
            if (pack == subscribed) return;
            if (subscribed != null) subscribed.Dumping -= DropAll;
            subscribed = pack;
            if (pack != null) pack.Dumping += DropAll;
        }

        protected override void Attached(World world) { Subscribe(world); }
        protected override void Detached(World world) { if (subscribed != null) subscribed.Dumping -= DropAll; subscribed = null; }

        public override void PostStep(World world, float dt)
        {
            Subscribe(world);
            var pack = subscribed;
            if (pack == null) return;
            var weather = world.GetModule<WeatherSystem>();
            float temp = weather != null ? weather.Current.TemperatureC : pack.FallbackTemperatureC;
            bool grow = IgnoreTemperature ? temp <= GrowMaxC : temp >= GrowMinC && temp <= GrowMaxC;
            bool melt = temp > GrowMaxC;

            var fields = pack.Fields;
            // Drop icicles whose ledge is gone or bare.
            for (int i = icicles.Count - 1; i >= 0; i--)
            {
                var ic = icicles[i];
                bool gone = !fields.Contains(ic.Ledge) || ic.OffsetX > ic.Ledge.Width;
                bool bare = !gone && ic.Ledge.TotalArea / ic.Ledge.Width < MinSnowDepth * 0.2f;
                if (gone || bare || (melt && ic.Length <= 0))
                {
                    icicles.RemoveAt(i);
                    if (gone || bare) { var h = Dropped; if (h != null) h(ic); }
                    continue;
                }
                if (melt) ic.Length = Math.Max(0, ic.Length - MeltPerSecond * dt);
                else if (grow) ic.Length = Math.Min(ic.MaxLength, ic.Length + GrowthPerSecond * dt * world.Random.Range(0.3f, 1f));
            }

            if (!grow) return;
            // Seed new icicles on snowy ledges.
            for (int f = 0; f < fields.Count; f++)
            {
                var ledge = fields[f];
                if (!pack.IsLedge(ledge)) continue;
                if (ledge.TotalArea / ledge.Width < MinSnowDepth) continue;
                int have = 0;
                for (int i = 0; i < icicles.Count; i++) if (icicles[i].Ledge == ledge) have++;
                int want = (int)(ledge.Width / Spacing);
                if (have >= want || !world.Random.Chance(dt * SeedChancePerSecond)) continue;
                float off = world.Random.Range(ledge.CellWidth * 2f, Math.Max(ledge.CellWidth * 2f + 1f, ledge.Width - ledge.CellWidth * 2f));
                int col = ledge.ColumnAt(ledge.Left + off);
                if (ledge.IsHidden(col) || ledge.Columns[col] < MinSnowDepth * 0.66f) continue;
                var ic = new Icicle();
                ic.Ledge = ledge;
                ic.OffsetX = off;
                ic.Length = Math.Min(1f, MaxLength * 0.05f);
                ic.MaxLength = world.Random.Range(MaxLength * MinLengthFraction, MaxLength);
                ic.Width = world.Random.Range(MinWidth, MaxWidth);
                icicles.Add(ic);
            }
        }
    }
}
