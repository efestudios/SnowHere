// Rengine - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;
using System.Collections.Generic;

namespace Rengine
{
    /// <summary>
    /// A light, flat object the wind carries: a leaf, a plastic bag, a sheet of paper.
    /// It is a small body (so it lands on surfaces) with strong air drag, lift and flutter.
    /// </summary>
    public class WindBlownObject
    {
        public Body Body { get; internal set; }
        /// <summary>Free value telling what this is (leaf, bag, paper...).</summary>
        public int Kind;
        /// <summary>How fast it takes on the wind speed, per second (leaf ~2, bag ~4).</summary>
        public float Drag = 2.5f;
        /// <summary>Upward pull per unit of relative wind speed (bags fly up, stones would not).</summary>
        public float Lift = 0.5f;
        /// <summary>Strength of the side-to-side and up-down flutter (0..1).</summary>
        public float Flutter = 0.5f;
        /// <summary>Visual rotation in degrees and its speed.</summary>
        public float Angle, AngularVelocity;
        /// <summary>Flutter phase; also handy for animating (a bag billowing, paper flipping).</summary>
        public float Phase;
        public float Age;
        /// <summary>Lifetime in seconds; 0 = lives until it leaves <see cref="WindBlownSystem.KillBounds"/>.</summary>
        public float Life;
        /// <summary>True while it lies still on a surface.</summary>
        public bool Resting { get; internal set; }
        public object UserData;
        public bool Alive { get { return Body != null && Body.World != null; } }
        public Vec2 Position { get { return Body.Position; } }
    }

    /// <summary>
    /// Moves <see cref="WindBlownObject"/>s with the wind of a <see cref="WindField"/>:
    /// they tumble, flutter, rise in gusts, settle when the wind drops and take off again.
    /// </summary>
    public class WindBlownSystem : RengineModule
    {
        readonly List<WindBlownObject> items = new List<WindBlownObject>();

        public override string Name { get { return RengineInfo.Name + " / Wind-blown objects"; } }

        /// <summary>The wind to follow. When null, the first <see cref="WindField"/> of the world is used.</summary>
        public WindField Wind;
        /// <summary>Objects leaving this box are removed.</summary>
        public RRect? KillBounds;
        /// <summary>Below this relative wind speed a resting object stays on the ground.</summary>
        public float TakeOffSpeed = 60f;
        /// <summary>Gravity multiplier for the objects (they fall slowly, like paper).</summary>
        public float GravityScale = 0.35f;
        /// <summary>Most objects at once; the oldest goes when a new one comes.</summary>
        public int MaxObjects = 60;

        public IList<WindBlownObject> Objects { get { return items.AsReadOnly(); } }

        /// <summary>Adds an object. The body does not collide with other bodies, only surfaces.</summary>
        public WindBlownObject Spawn(Vec2 position, Vec2 velocity, float radius, int kind = 0)
        {
            if (World == null) throw new InvalidOperationException("Add the WindBlownSystem to a world first.");
            while (items.Count >= MaxObjects && items.Count > 0) Remove(items[0]);
            var b = new Body(position, radius, 0.02f);
            b.Velocity = velocity;
            b.GravityScale = GravityScale;
            b.FieldScale = 0;          // this module does the wind itself
            b.RollWhenGrounded = false;
            b.Friction = 0.9f;
            b.Restitution = 0.05f;
            b.LinearDamping = 0;
            b.Layer = 0; b.Mask = 0;   // touches surfaces only
            b.Name = "WindBlown";
            var o = new WindBlownObject();
            o.Body = b;
            o.Kind = kind;
            o.Phase = World.Random.Range(0f, RMath.TwoPi);
            o.Angle = World.Random.Range(0f, 360f);
            b.Tag = o;
            World.AddBody(b);
            items.Add(o);
            return o;
        }

        public void Remove(WindBlownObject o)
        {
            items.Remove(o);
            if (o.Body != null && o.Body.World != null) o.Body.World.RemoveBody(o.Body);
        }

        public void Clear()
        {
            for (int i = items.Count - 1; i >= 0; i--) Remove(items[i]);
        }

        WindField FindWind(World world)
        {
            if (Wind != null) return Wind;
            var f = world.ForceFields;
            for (int i = 0; i < f.Count; i++) { var w = f[i] as WindField; if (w != null) return w; }
            return null;
        }

        public override void PreStep(World world, float dt)
        {
            var wind = FindWind(world);
            Vec2 up = world.Gravity.LengthSquared > 0 ? -world.Gravity.Normalized : new Vec2(0, -1);
            float g = world.Gravity.Length;
            for (int i = items.Count - 1; i >= 0; i--)
            {
                var o = items[i];
                var b = o.Body;
                if (b == null || b.World == null) { items.RemoveAt(i); continue; }
                o.Age += dt;
                if ((o.Life > 0 && o.Age >= o.Life) || (KillBounds.HasValue && !KillBounds.Value.Contains(b.Position)))
                {
                    Remove(o);
                    continue;
                }
                Vec2 w = wind != null && wind.Enabled ? wind.WindAt(b.Position, world.Time) : Vec2.Zero;
                Vec2 rel = w - b.Velocity;
                float relSpeed = rel.Length;

                if (b.Grounded && relSpeed < TakeOffSpeed)
                {
                    // lies on the ground: friction holds it, it only shivers a little
                    o.Resting = true;
                    b.Velocity *= 1f / (1f + 8f * dt);
                    o.AngularVelocity *= 1f / (1f + 10f * dt);
                    o.Angle += o.AngularVelocity * dt;
                    continue;
                }
                o.Resting = false;
                o.Phase += dt * (2f + relSpeed * 0.02f);

                // drag toward the wind
                Vec2 acc = rel * o.Drag;
                // lift: strong relative wind lifts flat things (a bag balloons up)
                float lift = Math.Min(g * 1.3f, relSpeed * o.Lift);
                // flutter: side slips and bobbing that grow with the wind
                float fl = o.Flutter * (40f + relSpeed * 0.6f);
                acc += up * (lift + (float)Math.Sin(o.Phase * 1.7f) * fl);
                acc += new Vec2(up.Y, -up.X) * ((float)Math.Sin(o.Phase * 0.9f + 1.3f) * fl * 0.6f);
                b.AddForce(acc * b.Mass);

                // tumbling: spins with the wind, wobbles with the flutter
                float targetSpin = rel.X * 1.5f + (float)Math.Sin(o.Phase) * 120f * o.Flutter;
                o.AngularVelocity += (targetSpin - o.AngularVelocity) * Math.Min(1f, dt * 3f);
                o.Angle += o.AngularVelocity * dt;
            }
        }
    }
}
