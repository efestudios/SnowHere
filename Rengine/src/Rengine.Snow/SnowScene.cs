// Rengine : Snow - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

namespace Rengine.Snow
{
    /// <summary>
    /// Sets up a complete snowy world in one call: weather, ground snowpack, precipitation,
    /// water, snowballs, snowmen and icicles, wired together.
    /// <code>
    /// var scene = SnowScene.Create(new RRect(0, 0, 1920, 1080));
    /// scene.Weather.Set(WmoWeather.FromCode(73, -2, 12, 270));
    /// // every frame:
    /// scene.World.Update(deltaSeconds);
    /// </code>
    /// </summary>
    public class SnowScene
    {
        public World World { get; private set; }
        public WeatherSystem Weather { get; private set; }
        public Snowpack Snowpack { get; private set; }
        public HeightField Ground { get; private set; }
        public Precipitation Precipitation { get; private set; }
        public WaterFlow Water { get; private set; }
        public SnowballSystem Snowballs { get; private set; }
        public SnowmanBuilder Snowmen { get; private set; }
        public IcicleSystem Icicles { get; private set; }
        /// <summary>Blowing snow in strong wind.</summary>
        public SnowDrift Drift { get; private set; }
        /// <summary>Leaves, bags and paper the wind carries (spawn them with <see cref="WindBlownSystem.Spawn"/>).</summary>
        public WindBlownSystem WindBlown { get; private set; }
        /// <summary>Loose ledge snow keeps this much of the ledge's speed.</summary>
        public float ReleaseVelocityScale = 0.5f;
        /// <summary>Loose ledge snow flies at most this fast.</summary>
        public float MaxReleaseSpeed = 420f;

        /// <param name="screen">Visible area in screen coordinates (Y down). The ground is its bottom edge.</param>
        /// <param name="scale">Screen scale (1 at 96 dpi, 1.5 at 144 dpi). Sizes and speeds follow it.</param>
        /// <param name="seed">Random seed. Same seed and same inputs give the same simulation.</param>
        public static SnowScene Create(RRect screen, float scale = 1f, ulong seed = 12345)
        {
            var s = new SnowScene();
            var w = new World(new Vec2(0, 980f * scale));
            w.Random = new RandomX(seed);
            w.Bounds = new RRect(screen.Left - 200 * scale, screen.Top - 2000 * scale, screen.Right + 200 * scale, screen.Bottom);
            w.ImpactThreshold = 120f * scale;
            w.RestitutionThreshold = 60f * scale;
            w.MaxSeparationSpeed = 900f * scale;
            s.World = w;

            s.Weather = w.AddModule(new WeatherSystem());
            s.Weather.WindUnitsPerKmh = 4.8f * scale;

            s.Snowpack = w.AddModule(new Snowpack());
            s.Ground = s.Snowpack.CreateGround(screen.Left, screen.Bottom, screen.Width, 4f * scale, screen.Height * 0.3f);

            s.Water = w.AddModule(new WaterFlow(s.Ground));
            s.Water.DrainWidth = 16f * scale;

            int capacity = System.Math.Max(4000, (int)(screen.Width * screen.Height / 160f));
            s.Precipitation = w.AddModule(new Precipitation(screen, capacity));
            s.Precipitation.Scale = scale;

            s.Snowballs = w.AddModule(new SnowballSystem());
            s.Snowballs.ShatterSpeed = 780f * scale;
            s.Snowballs.MinShatterRadius = 6f * scale;
            s.Snowballs.MaxRadius = 90f * scale;
            s.Snowballs.Density = 0.001f / (scale * scale);
            s.Snowballs.ChunkSpeed = 120f * scale;
            s.Snowballs.MinChunkRadius = 1.5f * scale;
            s.Snowballs.MaxChunkRadius = 9f * scale;
            s.Snowballs.HoldSink = 4f * scale;
            s.Snowballs.MaxTakePerStep = 8f * scale;
            s.Snowballs.MaxThrowSpeed = 1350f * scale;
            s.Snowpack.LedgeEdgeBase = 1.5f * scale;
            s.Snowpack.LedgeEdgeSlope = 1.9f * scale;
            s.Snowpack.SpillChunkArea = 90f * scale * scale;

            s.Snowmen = w.AddModule(new SnowmanBuilder());
            s.Snowmen.MinRadius = 18f * scale;
            s.Snowmen.StickSpeed = 180f * scale;
            s.Snowmen.BreakExtra = 5f * scale;

            s.Icicles = w.AddModule(new IcicleSystem());
            s.Icicles.Spacing = 28f * scale;
            s.Icicles.MaxLength = 40f * scale;

            s.Drift = w.AddModule(new SnowDrift());
            s.Drift.ThresholdSpeed = 30f * s.Weather.WindUnitsPerKmh;   // snow blows from about 30 km/h
            s.Drift.ErosionPerSecond = 2f * scale;
            s.Drift.ShelterHeight = 2.5f * scale;
            s.Drift.PuffSize = 3f * scale;
            s.Drift.BlowOffChunkArea = 40f * scale * scale;

            s.WindBlown = w.AddModule(new WindBlownSystem());
            s.WindBlown.Wind = s.Weather.Wind;
            s.WindBlown.TakeOffSpeed = 60f * scale;
            s.WindBlown.KillBounds = new RRect(screen.Left - 300 * scale, screen.Top - 600 * scale, screen.Right + 300 * scale, screen.Bottom + 100 * scale);

            // Loose snow from ledges falls as chunks that land back on the snowpack.
            var precip = s.Precipitation;
            s.MaxReleaseSpeed = 420f * scale;
            s.Snowpack.SnowReleased += (field, pos, area) =>
            {
                Vec2 v = (field.Velocity * s.ReleaseVelocityScale).ClampLength(s.MaxReleaseSpeed);
                if (v.Y > 0) v.Y = 0; // a ledge moving down leaves its snow behind
                v += new Vec2(w.Random.Range(-20f, 20f) * scale, w.Random.Range(-30f, 15f) * scale);
                // Big releases fall as several clumps.
                int parts = RMath.Clamp((int)(area / (120f * scale * scale)), 1, 8);
                for (int i = 0; i < parts; i++)
                    precip.SpawnChunk(pos + new Vec2(w.Random.Range(-6f, 6f) * scale, -i * 3f * scale), v + new Vec2(w.Random.Range(-15f, 15f) * scale, 0), area / parts, field);
            };
            return s;
        }

        /// <summary>Adds a ledge (window top, roof, shelf) that collects snow.</summary>
        public HeightField AddLedge(float left, float top, float width)
        {
            float scale = Precipitation.Scale;
            return Snowpack.CreateLedge(left, top, width, 4f * scale, 40f * scale);
        }
    }
}
