// Rengine : Snow - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;

namespace Rengine.Snow
{
    /// <summary>Particle kinds used by <see cref="Precipitation"/>.</summary>
    public static class PrecipitationKind
    {
        public const int Flake = 1;
        public const int Drop = 2;
        /// <summary>A clump of loose snow (from a ledge, a shattered snowball...).</summary>
        public const int Chunk = 3;
        /// <summary>A hailstone: falls fast, bounces, knocks bodies and melts away.</summary>
        public const int Hail = 4;
        /// <summary>Blowing snow lifted by the wind (only visual, the snow itself moves in the snowpack).</summary>
        public const int Drift = 5;
    }

    /// <summary>Lets game code change a new particle before it is added (look, speed...).</summary>
    public delegate void ParticleInit(ref Particle particle);

    /// <summary>
    /// Snowflakes, raindrops and falling snow chunks. Spawns them from the current weather,
    /// lets wind carry them, and on landing adds snow to the <see cref="Snowpack"/> and water
    /// to <see cref="WaterFlow"/>.
    /// <para>
    /// Flakes and drops fall at their own speed (<see cref="Particle.C0"/>), sway sideways
    /// (amplitude <see cref="Particle.C1"/>, frequency <see cref="Particle.C2"/>) and drift
    /// with the wind. Chunks fly freely under gravity and carry their snow area in
    /// <see cref="Particle.Phase"/>.
    /// </para>
    /// </summary>
    public class Precipitation : ParticleSystem
    {
        float flakeDebt, dropDebt, hailDebt;
        readonly System.Collections.Generic.List<Body> nearBodies = new System.Collections.Generic.List<Body>();

        public Precipitation(RRect area, int capacity = 6000) : base(capacity, SnowInfo.Name + " / Precipitation")
        {
            Area = area;
            KillBounds = new RRect(area.Left - area.Width, area.Top - area.Height, area.Right + area.Width, area.Bottom + area.Height * 0.5f);
            OnLand = Land;
            OnUpdate = Move;
        }

        public override string Version { get { return SnowInfo.Version; } }

        /// <summary>The visible area. Particles spawn just above it.</summary>
        public RRect Area;
        /// <summary>Flakes per second for every 1000 units of width at intensity 1.</summary>
        public float FlakesPerSecond = 50f;
        /// <summary>Raindrops per second for every 1000 units of width at intensity 1.</summary>
        public float DropsPerSecond = 110f;
        /// <summary>Hailstones per second for every 1000 units of width at intensity 1.</summary>
        public float HailPerSecond = 25f;
        /// <summary>How many times a hailstone bounces before it stays.</summary>
        public int HailBounces = 2;
        /// <summary>Bounciness of hail (0..1).</summary>
        public float HailRestitution = 0.45f;
        /// <summary>Seconds a resting hailstone takes to melt (when it is above freezing it melts twice as fast).</summary>
        public float HailMeltSeconds = 5f;
        /// <summary>Mass of a hailstone for knocking bodies (impulse = mass * speed).</summary>
        public float HailMass = 0.002f;
        /// <summary>Snow area one flake adds when it lands.</summary>
        public float FlakeArea = 2.2f;
        /// <summary>Water area one raindrop adds when it lands.</summary>
        public float DropArea = 1.2f;
        /// <summary>Snow height a raindrop melts where it lands.</summary>
        public float RainMeltHeight = 0.25f;
        /// <summary>Size multiplier (use the screen scale, e.g. 1.5 at 144 dpi).</summary>
        public float Scale = 1f;
        /// <summary>When false, nothing spawns from the weather (manual Burst still works).</summary>
        public bool AutoSpawn = true;
        /// <summary>Extra multiplier on the weather intensity (e.g. a quality setting).</summary>
        public float IntensityScale = 1f;
        /// <summary>
        /// Flakes with a depth below this are far-away background flakes: they pass through
        /// everything and fade out when they reach the middle of the ground snow.
        /// </summary>
        public float BackgroundDepth = 0f;
        /// <summary>Flakes fall faster by this factor (for example during a storm).</summary>
        public float FallSpeedScale = 1f;
        /// <summary>Extra horizontal spawn margin on both sides.</summary>
        public float SpawnMargin = 0f;
        /// <summary>Called for every new flake, drop and chunk.</summary>
        public ParticleInit OnSpawn;

        /// <summary>Fires when a flake, drop or chunk lands: (particle, surface).</summary>
        public event Action<Particle, ISurface> Landed;
        /// <summary>Fires when a hailstone hits a body: (body, hailstone).</summary>
        public event Action<Body, Particle> HailHit;

        public int CountOf(int kind)
        {
            int n = 0;
            for (int i = 0; i < Count; i++) if (this[i].Kind == kind) n++;
            return n;
        }

        public override void PreStep(World world, float dt)
        {
            if (!AutoSpawn) return;
            var weather = world.GetModule<WeatherSystem>();
            if (weather == null) return;
            var w = weather.Current;
            float widthK = Area.Width / 1000f;
            flakeDebt += Math.Max(0, w.Snow) * IntensityScale * FlakesPerSecond * widthK * dt;
            dropDebt += Math.Max(0, w.Rain) * IntensityScale * DropsPerSecond * widthK * dt;
            hailDebt += Math.Max(0, w.Hail) * IntensityScale * HailPerSecond * widthK * dt;
            // Spawn upwind so slanted snow still covers the whole screen.
            float windX = weather.Wind.Velocity.X;
            while (flakeDebt >= 1f) { flakeDebt -= 1f; SpawnFlake(world.Random, windX); }
            while (dropDebt >= 1f) { dropDebt -= 1f; SpawnDrop(world.Random, windX); }
            while (hailDebt >= 1f) { hailDebt -= 1f; SpawnHail(world.Random, windX); }
        }

        float SpawnX(RandomX r, float windX, float fallSpeed)
        {
            float drift = fallSpeed > 0 ? windX * (Area.Height / fallSpeed) * 0.6f : 0f;
            float lo = Area.Left - SpawnMargin - Math.Max(0, drift), hi = Area.Right + SpawnMargin - Math.Min(0, drift);
            return r.Range(lo, hi);
        }

        bool Add(ref Particle p)
        {
            if (OnSpawn != null) OnSpawn(ref p);
            return Emit(p);
        }

        public void SpawnFlake(RandomX r, float windX = 0)
        {
            if (Count >= Capacity) return;
            float depth = r.NextFloat();
            var p = Particle.Create(Vec2.Zero, Vec2.Zero, (1.5f + depth * 3.5f) * Scale, PrecipitationKind.Flake);
            p.GravityScale = 0f;
            p.Drag = 0f;
            p.FieldScale = 0.5f + depth * 0.7f;    // near flakes feel the wind more
            p.Depth = depth;
            p.Phase = r.Range(0f, RMath.TwoPi);
            p.Spin = r.Range(-2f, 2f);
            p.C0 = (15f + depth * 60f) * Scale * FallSpeedScale;   // fall speed
            p.C1 = (8f + depth * 25f) * Scale;                      // sway amplitude (units/s)
            p.C2 = r.Range(0.6f, 1.6f);                             // sway frequency
            if (depth < BackgroundDepth) p.Flags |= ParticleFlags.NoCollide;
            p.Position = new Vec2(SpawnX(r, windX, p.C0), Area.Top - r.Range(2f, 30f) * Scale);
            p.Velocity = new Vec2(windX * p.FieldScale, p.C0);
            Add(ref p);
        }

        public void SpawnDrop(RandomX r, float windX = 0)
        {
            if (Count >= Capacity) return;
            float depth = r.NextFloat();
            var p = Particle.Create(Vec2.Zero, Vec2.Zero, (1f + depth) * Scale, PrecipitationKind.Drop);
            p.GravityScale = 0f;
            p.Drag = 0f;
            p.FieldScale = 1.4f;
            p.Depth = depth;
            p.C0 = (480f + depth * 180f) * Scale;
            p.C1 = (10f + depth * 8f) * Scale;     // streak length, for rendering
            p.Position = new Vec2(SpawnX(r, windX, p.C0), Area.Top - r.Range(2f, 60f) * Scale);
            p.Velocity = new Vec2(windX * p.FieldScale, p.C0);
            Add(ref p);
        }

        public void SpawnHail(RandomX r, float windX = 0)
        {
            if (Count >= Capacity) return;
            float depth = r.NextFloat();
            var p = Particle.Create(Vec2.Zero, Vec2.Zero, (2.5f + depth * 3f) * Scale, PrecipitationKind.Hail);
            p.GravityScale = 1f;
            p.Drag = 0.2f;
            p.FieldScale = 0.6f;
            p.Depth = depth;
            p.Spin = r.Range(-400f, 400f);
            p.C0 = (520f + depth * 220f) * Scale;   // most fall speed
            p.Position = new Vec2(SpawnX(r, windX, p.C0), Area.Top - r.Range(2f, 60f) * Scale);
            p.Velocity = new Vec2(windX * p.FieldScale, p.C0 * 0.8f);
            Add(ref p);
        }

        /// <summary>
        /// Adds a puff of blowing snow (visual only, it passes through everything and fades
        /// after <paramref name="life"/> seconds).
        /// </summary>
        public void SpawnDrift(Vec2 position, Vec2 velocity, float size, float life)
        {
            if (Count >= Capacity) return;
            var p = Particle.Create(position, velocity, size, PrecipitationKind.Drift);
            p.GravityScale = 0.12f;
            p.Drag = 0.5f;
            p.FieldScale = 1.5f;
            p.Depth = 1f;
            p.Life = life;
            p.Flags |= ParticleFlags.NoCollide;
            var w = World;
            p.Phase = w != null ? w.Random.Range(0f, RMath.TwoPi) : 0f;
            Add(ref p);
        }

        /// <summary>Throws out a clump of loose snow that lands back on the snowpack.</summary>
        public void SpawnChunk(Vec2 position, Vec2 velocity, float area, ISurface ignore = null)
        {
            if (Count >= Capacity || area <= 0) return;
            var p = Particle.Create(position, velocity, 2f * (float)Math.Sqrt(area / RMath.Pi), PrecipitationKind.Chunk);
            p.GravityScale = 0.95f;
            p.Drag = 0.3f;
            p.FieldScale = 0.2f;
            p.Depth = 1f;
            p.Phase = area; // the chunk remembers how much snow it carries
            p.IgnoreSurface = ignore;
            var w = World;
            p.UserInt = w != null ? w.Random.Range(0, 3) : 0;
            Add(ref p);
        }

        /// <summary>Spawns a burst of snowflakes at once (for a "snowstorm" button).</summary>
        public void Burst(RandomX r, int count, float windX = 0)
        {
            for (int i = 0; i < count; i++) SpawnFlake(r, windX);
        }

        void Move(ref Particle p, float dt)
        {
            if (p.Kind == PrecipitationKind.Hail)
            {
                if (p.Velocity.Y > p.C0) p.Velocity.Y = p.C0;   // terminal speed
                if (p.UserInt >= 100)
                {
                    // resting: slides to a stop and melts
                    p.Velocity.X *= 1f / (1f + 6f * dt);
                    p.Spin *= 1f / (1f + 6f * dt);
                }
                return;
            }
            if (p.Kind != PrecipitationKind.Flake && p.Kind != PrecipitationKind.Drop) return;
            // Fall at the particle's own speed with a slight flutter.
            float target = p.C0;
            if (p.Kind == PrecipitationKind.Flake) target *= 1f + 0.15f * (float)Math.Sin(p.Age * 2.3f + p.Phase);
            p.Velocity.Y += (target - p.Velocity.Y) * Math.Min(1f, dt * 6f);
            if (p.Kind == PrecipitationKind.Flake)
            {
                // Side-to-side sway (a displacement, it does not build up speed).
                p.Position.X += (float)Math.Sin(p.Age * p.C2 + p.Phase) * p.C1 * dt;
                if ((p.Flags & ParticleFlags.NoCollide) != 0)
                {
                    var pack = World != null ? World.GetModule<Snowpack>() : null;
                    var g = pack != null ? pack.Ground : null;
                    if (g != null && g.ContainsX(p.Position.X))
                    {
                        float mid = g.YDown ? g.BaseY - g.HeightAt(p.Position.X) * 0.5f : g.BaseY + g.HeightAt(p.Position.X) * 0.5f;
                        if (g.YDown ? p.Position.Y > mid : p.Position.Y < mid) p.Life = Math.Max(1e-4f, p.Age); // expires now
                    }
                }
            }
        }

        bool Land(ref Particle p, ISurface surface, SurfaceContact c)
        {
            var world = World;
            if (world == null) return true;
            var pack = world.GetModule<Snowpack>();
            var weather = world.GetModule<WeatherSystem>();
            var water = world.GetModule<WaterFlow>();
            bool freezing = weather == null || weather.Freezing;
            Vec2 at = new Vec2(p.Position.X, c.Point.Y);
            var field = surface as HeightField;
            bool snowField = pack != null && field != null && pack.Owns(field);

            if (p.Kind == PrecipitationKind.Hail) return !HailLand(ref p, c, weather);
            if (p.Kind == PrecipitationKind.Drift) return true;

            if (p.Kind == PrecipitationKind.Flake || p.Kind == PrecipitationKind.Chunk)
            {
                float area = p.Kind == PrecipitationKind.Flake ? FlakeArea * Scale * Scale : p.Phase;
                if (snowField)
                {
                    if (freezing || p.Kind == PrecipitationKind.Chunk) field.AddArea(at.X, area);
                    else if (water != null && field == water.Floor) water.AddWater(at.X, area * pack.WaterPerSnow);
                }
            }
            else if (p.Kind == PrecipitationKind.Drop)
            {
                if (snowField && RainMeltHeight > 0)
                {
                    int col = field.ColumnAt(at.X);
                    float melt = RainMeltHeight * Scale * (pack.IsLedge(field) ? 1.4f : 1f);
                    field.Columns[col] = Math.Max(0, field.Columns[col] - melt);
                }
                if (water != null && surface == water.Floor) water.AddWater(at.X, DropArea * Scale * Scale);
            }

            var h = Landed;
            if (h != null) h(p, surface);
            return true;
        }

        // Returns true while the hailstone stays (bounces or rests).
        bool HailLand(ref Particle p, SurfaceContact c, WeatherSystem weather)
        {
            Vec2 rv = p.Velocity - c.SurfaceVelocity;
            float vn = Vec2.Dot(rv, c.Normal);
            if (p.UserInt < 100)
            {
                if (vn < 0 && p.UserInt < HailBounces && -vn > 60f * Scale)
                {
                    // bounce
                    p.Velocity -= c.Normal * ((1f + HailRestitution) * vn);
                    var w = World;
                    if (w != null) p.Velocity.X += w.Random.Range(-40f, 40f) * Scale;
                    p.UserInt++;
                    return true;
                }
                // comes to rest and starts melting
                p.UserInt = 100;
                bool warm = weather != null && !weather.Freezing;
                p.Life = p.Age + HailMeltSeconds * (warm ? 0.5f : 1f) * (0.6f + 0.4f * p.Depth);
            }
            return true;
        }

        public override void PostStep(World world, float dt)
        {
            base.PostStep(world, dt);
            // hailstones knock bodies (snowballs, snowmen, sleds...)
            var items = Items;
            for (int i = 0; i < Count; i++)
            {
                if (items[i].Kind != PrecipitationKind.Hail || items[i].UserInt >= 100) continue;
                Particle p = items[i];
                float pr = p.Size * 0.5f;
                nearBodies.Clear();
                world.BodiesInCircle(p.Position, pr + 1f, nearBodies);
                for (int k = 0; k < nearBodies.Count; k++)
                {
                    var b = nearBodies[k];
                    if (b.InvMass <= 0 || b.Mask == 0) continue;
                    Vec2 d = p.Position - b.Position;
                    float dist = d.Length;
                    if (dist < 1e-4f || dist > b.Radius + pr) continue;
                    Vec2 n = d / dist;
                    float vn = Vec2.Dot(p.Velocity - b.Velocity, n);
                    if (vn >= 0) continue;
                    b.AddImpulse(n * (vn * HailMass));
                    p.Velocity -= n * ((1f + HailRestitution) * vn);
                    p.Position = b.Position + n * (b.Radius + pr + 0.5f);
                    p.UserInt++;
                    var h = HailHit;
                    if (h != null) h(b, p);
                    break;
                }
                items[i] = p;
            }
        }
    }
}
