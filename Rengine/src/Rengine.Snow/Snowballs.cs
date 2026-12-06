// Rengine : Snow - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;
using System.Collections.Generic;

namespace Rengine.Snow
{
    /// <summary>A snowball: a body that grows when rolled through snow and shatters on hard hits.</summary>
    public class Snowball
    {
        internal Snowball(Body body) { Body = body; }

        public Body Body { get; private set; }
        /// <summary>The snowman this ball belongs to, or null.</summary>
        public Snowman Snowman { get; internal set; }
        /// <summary>Joint to the ball this one sits on (in a stack), or null.</summary>
        public OffsetJoint Below { get; internal set; }
        /// <summary>Joint to the ball sitting on this one, or null.</summary>
        public OffsetJoint Above { get; internal set; }
        public Snowball BallBelow { get { return Below == null ? null : SnowballSystem.Of(Below.A); } }
        public Snowball BallAbove { get { return Above == null ? null : SnowballSystem.Of(Above.B); } }
        /// <summary>True while the player holds the ball (see <see cref="SnowballSystem.Grab"/>).</summary>
        public bool Held { get; internal set; }
        public float Radius { get { return Body.Radius; } }
        public Vec2 Position { get { return Body.Position; } }
        public bool Alive { get { return Body.World != null; } }
        /// <summary>The lowest ball of the stack this ball is in (itself when not stacked).</summary>
        public Snowball StackBase
        {
            get
            {
                var b = this;
                int guard = 0;
                while (b.BallBelow != null && guard++ < 16) b = b.BallBelow;
                return b;
            }
        }
        /// <summary>Free slot for game code.</summary>
        public object UserData;
    }

    /// <summary>
    /// Creates and runs snowballs: the player can grab, drag (the ball grows while it rolls
    /// over snow) and throw them; hitting something hard makes them burst into chunks of snow.
    /// </summary>
    public class SnowballSystem : RengineModule
    {
        readonly List<Snowball> balls = new List<Snowball>();
        readonly List<Snowball> toShatter = new List<Snowball>();
        readonly List<ImpactInfo> pendingImpacts = new List<ImpactInfo>();
        Vec2 throwVel;

        public override string Name { get { return SnowInfo.Name + " / Snowballs"; } }
        public override string Version { get { return SnowInfo.Version; } }

        /// <summary>Mass per area of packed snow.</summary>
        public float Density = 0.001f;
        /// <summary>Impact speed (world units/s) above which a snowball bursts on the ground.</summary>
        public float ShatterSpeed = 780f;
        /// <summary>Ball-against-ball impacts must be this much faster than ShatterSpeed.</summary>
        public float BallShatterFactor = 1.15f;
        /// <summary>Balls smaller than this never burst.</summary>
        public float MinShatterRadius = 6f;
        /// <summary>Part of a burst ball that sticks where it landed (the rest flies as chunks).</summary>
        public float DepositFraction = 0.3f;
        /// <summary>Typical chunk speed when a ball bursts.</summary>
        public float ChunkSpeed = 120f;
        public float MinChunkRadius = 1.5f, MaxChunkRadius = 9f;
        /// <summary>Rolling resistance of new balls on snow (snow is sticky).</summary>
        public float RollingResistance = 0.4f;
        /// <summary>Free (not held) balls pick up snow while rolling.</summary>
        public bool GrowWhenRolling = true;
        /// <summary>How much snow a rolling ball picks up per unit rolled, relative to its radius.</summary>
        public float GrowthRate = 0.12f;
        public float MaxRadius = 90f;

        /// <summary>A held ball sinks this far into the snow (at most 12% of its radius).</summary>
        public float HoldSink = 4f;
        /// <summary>Snow height a dragged ball picks up per unit dragged (capped by MaxTakePerStep).</summary>
        public float DragPickup = 0.18f;
        public float MaxTakePerStep = 8f;
        /// <summary>Throws are limited to this speed.</summary>
        public float MaxThrowSpeed = 1350f;

        public IList<Snowball> Balls { get { return balls.AsReadOnly(); } }
        /// <summary>The ball the player holds, or null.</summary>
        public Snowball Held { get; private set; }

        public event Action<Snowball> Created;
        /// <summary>Fires when a ball bursts: (ball, impact). The impact is empty for manual bursts.</summary>
        public event Action<Snowball, ImpactInfo> Shattered;

        public Snowball Create(Vec2 position, float radius)
        {
            if (World == null) throw new InvalidOperationException("Add the SnowballSystem to a world first.");
            var b = new Body(position, radius);
            b.SetMassFromDensity(Density);
            b.Restitution = 0.08f;
            b.Friction = 0.9f;
            b.RollingResistance = RollingResistance;
            b.LinearDamping = 0.1f;
            b.Name = "Snowball";
            var sb = new Snowball(b);
            b.Tag = sb;
            World.AddBody(b);
            balls.Add(sb);
            var h = Created;
            if (h != null) h(sb);
            return sb;
        }

        /// <summary>The snowball of a body, or null.</summary>
        public static Snowball Of(Body body) { return body == null ? null : body.Tag as Snowball; }

        /// <summary>The ball under a point, or null (top-most first).</summary>
        public Snowball BallAt(Vec2 point)
        {
            for (int i = balls.Count - 1; i >= 0; i--)
            {
                var b = balls[i];
                if (b.Alive && Vec2.DistanceSquared(b.Position, point) <= b.Radius * b.Radius) return b;
            }
            return null;
        }

        /// <summary>Removes every snowball (and snowman).</summary>
        public void Clear()
        {
            Held = null;
            for (int i = balls.Count - 1; i >= 0; i--)
            {
                var sb = balls[i];
                BreakStack(sb);
                if (World != null) World.RemoveBody(sb.Body);
            }
            balls.Clear();
        }

        // ------------------------------------------------------------------ holding

        /// <summary>The player picks up a ball. It follows <see cref="DragTo"/> until <see cref="Release"/>.</summary>
        public void Grab(Snowball sb)
        {
            if (sb == null || !sb.Alive) return;
            if (Held != null) Release();
            Held = sb;
            sb.Held = true;
            sb.Body.Type = BodyType.Kinematic;
            sb.Body.Velocity = Vec2.Zero;
            throwVel = Vec2.Zero;
        }

        /// <summary>
        /// Moves the held ball toward a point (call once per step, before the world steps).
        /// The ball cannot go into the snow; dragging it along snow rolls it and makes it bigger.
        /// </summary>
        public void DragTo(Vec2 target, float dt)
        {
            var sb = Held;
            if (sb == null || dt <= 0) return;
            if (!sb.Alive) { Held = null; return; }
            var b = sb.Body;
            float r = b.Radius;
            float nx = target.X, ny = target.Y;
            if (World.Bounds.HasValue)
            {
                var bd = World.Bounds.Value;
                nx = RMath.Clamp(nx, bd.Left + r, bd.Right - r);
            }
            var pack = World.GetModule<Snowpack>();
            if (pack != null)
            {
                float sink = Math.Min(r * 0.12f, HoldSink);
                // the surface just under the ball's current bottom (with some tolerance)
                var f = pack.FieldUnder(new Vec2(nx, Bottom(b.Position.Y, r - sink, pack) - Dn(pack) * 2f * HoldSink), 0f);
                if (f != null)
                {
                    float dn = f.YDown ? 1f : -1f;
                    float sy = f.SurfaceY(nx);
                    float rest = sy - dn * (r - sink);
                    if ((ny - rest) * dn > 0)
                    {
                        ny = rest;
                        float dx = nx - b.Position.X;
                        if (Math.Abs(dx) > 0.5f)
                        {
                            b.Rotation += dx / r;
                            float take = Math.Min(Math.Abs(dx) * DragPickup, MaxTakePerStep);
                            float got = f.TakeArea(nx, r * 0.6f, take * r * 1.2f);
                            if (got > 0 && r < MaxRadius)
                            {
                                float nr = Math.Min(MaxRadius, (float)Math.Sqrt(r * r + got * 1.1f / RMath.Pi));
                                b.Radius = nr;
                                b.SetMassFromDensity(Density);
                                sink = Math.Min(nr * 0.12f, HoldSink);
                                ny = f.SurfaceY(nx) - dn * (nr - sink);
                            }
                        }
                    }
                }
            }
            Vec2 v = (new Vec2(nx, ny) - b.Position) / dt;
            b.Velocity = v; // a kinematic body moves exactly by its velocity, and pushes others
            throwVel = throwVel * 0.5f + v * 0.5f;
        }

        static float Dn(Snowpack pack) { return pack.Ground == null || pack.Ground.YDown ? 1f : -1f; }
        static float Bottom(float y, float r, Snowpack pack) { return y + Dn(pack) * r; }

        /// <summary>Lets go of the held ball. With throw = true it keeps the drag speed.</summary>
        public void Release(bool throwIt = true)
        {
            var sb = Held;
            Held = null;
            if (sb == null) return;
            sb.Held = false;
            sb.Body.Type = BodyType.Dynamic;
            sb.Body.Velocity = throwIt ? throwVel.ClampLength(MaxThrowSpeed) : Vec2.Zero;
        }

        // ------------------------------------------------------------------ bursting

        /// <summary>Bursts a snowball now.</summary>
        public void Shatter(Snowball ball) { Shatter(ball, default(ImpactInfo)); }

        protected override void Attached(World world) { world.Impact += OnImpact; }
        protected override void Detached(World world) { world.Impact -= OnImpact; }

        void OnImpact(ImpactInfo info)
        {
            var sb = Of(info.Body);
            if (sb == null || !sb.Alive || sb.Held) return;
            if (sb.Snowman != null && sb.Snowman.Intact) return; // a snowman falls apart first
            if (sb.Radius < MinShatterRadius || toShatter.Contains(sb)) return;
            if (info.Other == null)
            {
                if (sb.Below != null) return;   // resting on another ball, not on the ground
                if (info.Speed < ShatterSpeed) return;
            }
            else
            {
                if (info.Speed < ShatterSpeed * BallShatterFactor) return;
                var other = Of(info.Other);
                bool otherHeld = other != null && other.Held;
                // only the faster of the two bursts
                if (!otherHeld && info.Other.Velocity.LengthSquared > info.Body.Velocity.LengthSquared) return;
            }
            toShatter.Add(sb);
            pendingImpacts.Add(info);
        }

        public override void PostStep(World world, float dt)
        {
            for (int i = 0; i < toShatter.Count; i++) Shatter(toShatter[i], pendingImpacts[i]);
            toShatter.Clear();
            pendingImpacts.Clear();

            for (int i = balls.Count - 1; i >= 0; i--)
                if (!balls[i].Alive) balls.RemoveAt(i);
            if (Held != null && !Held.Alive) Held = null;

            if (GrowWhenRolling) Grow(world, dt);
        }

        void Grow(World world, float dt)
        {
            var pack = world.GetModule<Snowpack>();
            if (pack == null) return;
            for (int i = 0; i < balls.Count; i++)
            {
                var sb = balls[i];
                var b = sb.Body;
                if (sb.Held || !b.Grounded || b.Type != BodyType.Dynamic || sb.Below != null || sb.Above != null) continue;
                var field = b.GroundSurface as HeightField;
                if (field == null || !pack.Owns(field)) continue;
                float rolled = Math.Abs(b.Velocity.X) * dt;
                if (rolled < 0.05f || b.Radius >= MaxRadius) continue;
                float want = rolled * b.Radius * GrowthRate;
                float got = field.TakeArea(b.Position.X, b.Radius * 0.6f, want);
                if (got <= 0) continue;
                float oldR = b.Radius;
                float newR = Math.Min(MaxRadius, (float)Math.Sqrt(oldR * oldR + got / RMath.Pi));
                b.Radius = newR;
                b.SetMassFromDensity(Density);
                // Keep the bottom where it was so the ball does not sink into the snow.
                Vec2 up = world.Gravity.LengthSquared > 0 ? -world.Gravity.Normalized : new Vec2(0, -1);
                b.Teleport(b.Position + up * (newR - oldR));
            }
        }

        internal static void BreakStack(Snowball sb)
        {
            if (sb.Below != null && !sb.Below.Broken) sb.Below.Break();
            if (sb.Above != null && !sb.Above.Broken) sb.Above.Break();
        }

        void Shatter(Snowball sb, ImpactInfo info)
        {
            var world = World;
            if (world == null || !sb.Alive) return;
            if (Held == sb) Held = null;
            BreakStack(sb);
            var b = sb.Body;
            float r = b.Radius;
            float area = RMath.Pi * r * r;
            var precip = world.GetModule<Precipitation>();
            var pack = world.GetModule<Snowpack>();
            Vec2 up = world.Gravity.LengthSquared > 0 ? -world.Gravity.Normalized : new Vec2(0, -1);
            Vec2 right = new Vec2(-up.Y, up.X);
            if (right.X < 0) right = -right;

            float rest = area;
            if (pack != null && DepositFraction > 0)
            {
                float stuck = pack.Deposit(b.Position - up * r, area * DepositFraction, r + 20f, r * 1.6f);
                rest -= stuck;
            }
            if (precip != null)
            {
                float cr = RMath.Clamp(r / 3.2f, MinChunkRadius, MaxChunkRadius);
                int count = RMath.Clamp((int)Math.Ceiling(rest / (RMath.Pi * cr * cr)), 1, 60);
                float each = rest / count;
                float vSide = Vec2.Dot(b.Velocity, right) * 0.4f;
                for (int i = 0; i < count; i++)
                {
                    float a = world.Random.Range(0f, RMath.TwoPi);
                    float dist = world.Random.NextFloat() * r * 0.85f;
                    float ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
                    float sp = world.Random.Range(0.35f, 1.5f) * ChunkSpeed * (1f + r / 60f);
                    Vec2 pos = b.Position + right * (ca * dist) + up * (Math.Max(-sa * dist, -r * 0.3f));
                    Vec2 v = right * (ca * sp + vSide) + up * (Math.Abs(sa) * sp * 1.1f + ChunkSpeed * 0.35f);
                    precip.SpawnChunk(pos, v, each);
                }
            }
            else if (pack != null)
            {
                pack.Deposit(b.Position, rest, r * 2f, r * 1.6f);
            }
            world.RemoveBody(b);
            balls.Remove(sb);
            var h = Shattered;
            if (h != null) h(sb, info);
        }
    }
}
