// Rengine - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;

namespace Rengine
{
    /// <summary>Bit flags for <see cref="Particle.Flags"/>.</summary>
    public static class ParticleFlags
    {
        /// <summary>The particle passes through all surfaces.</summary>
        public const int NoCollide = 1;
    }

    /// <summary>
    /// A lightweight point that flies, feels gravity and force fields, and lands on surfaces.
    /// Particles do not collide with each other or push bodies, so tens of thousands are cheap.
    /// </summary>
    public struct Particle
    {
        public Vec2 Position;
        public Vec2 Velocity;
        /// <summary>Seconds since the particle was emitted.</summary>
        public float Age;
        /// <summary>Lifetime in seconds. Zero or less = lives until it lands or leaves the bounds.</summary>
        public float Life;
        /// <summary>Diameter, also used for collisions and force fields.</summary>
        public float Size;
        public float Rotation;
        public float Spin;
        /// <summary>Free value for wobble/sway phase.</summary>
        public float Phase;
        /// <summary>Depth layer 0..1 (0 = far, 1 = near). Free for rendering and gameplay.</summary>
        public float Depth;
        public float GravityScale;
        /// <summary>Velocity damping per second.</summary>
        public float Drag;
        /// <summary>How much force fields move the particle.</summary>
        public float FieldScale;
        /// <summary>Free value telling what kind of particle this is (snowflake, raindrop...).</summary>
        public int Kind;
        public int UserInt;
        /// <summary>A surface this particle passes through (e.g. the ledge it fell from).</summary>
        public ISurface IgnoreSurface;
        /// <summary>See <see cref="ParticleFlags"/>.</summary>
        public int Flags;
        /// <summary>Free values for modules and game code.</summary>
        public float C0, C1, C2;

        public static Particle Create(Vec2 position, Vec2 velocity, float size, int kind = 0)
        {
            var p = new Particle();
            p.Position = position;
            p.Velocity = velocity;
            p.Size = size;
            p.Kind = kind;
            p.GravityScale = 1;
            p.FieldScale = 1;
            return p;
        }
    }

    /// <summary>Called when a particle touches a surface. Return true to remove the particle.</summary>
    public delegate bool ParticleLandHandler(ref Particle particle, ISurface surface, SurfaceContact contact);

    /// <summary>Called for every particle every step, before it moves. Change it freely.</summary>
    public delegate void ParticleUpdater(ref Particle particle, float dt);

    /// <summary>A pool of particles that the world moves every step.</summary>
    public class ParticleSystem : RengineModule
    {
        Particle[] items;
        int count;
        readonly string name;

        public ParticleSystem(int capacity = 4096, string name = "Rengine Particles")
        {
            items = new Particle[Math.Max(1, capacity)];
            this.name = name;
            CollideWithSurfaces = true;
        }

        public override string Name { get { return name; } }

        public int Count { get { return count; } }
        public int Capacity { get { return items.Length; } }

        public bool CollideWithSurfaces;
        /// <summary>Particles leaving this box are removed.</summary>
        public RRect? KillBounds;
        /// <summary>Called when a particle lands. Without a handler landed particles are removed.</summary>
        public ParticleLandHandler OnLand;
        public ParticleUpdater OnUpdate;

        /// <summary>A live particle by index (0..Count-1). Setting it replaces the particle.</summary>
        public Particle this[int index]
        {
            get { return items[index]; }
            set { items[index] = value; }
        }

        /// <summary>The raw particle array for fast loops; only the first <see cref="Count"/> are alive.</summary>
        public Particle[] Items { get { return items; } }

        /// <summary>Adds a particle. Returns false when the pool is full.</summary>
        public bool Emit(Particle p)
        {
            if (count >= items.Length) return false;
            items[count++] = p;
            return true;
        }

        public void Grow(int newCapacity)
        {
            if (newCapacity <= items.Length) return;
            Array.Resize(ref items, newCapacity);
        }

        public void RemoveAt(int index)
        {
            if (index < 0 || index >= count) return;
            items[index] = items[--count];
        }

        public void Clear() { count = 0; }

        public override void PostStep(World world, float dt)
        {
            Vec2 g = world.Gravity;
            var surfaces = world.SurfaceList;
            bool fields = world.FieldCount > 0;
            int i = 0;
            while (i < count)
            {
                bool kill = false;
                Particle p = items[i];
                {
                    p.Age += dt;
                    if (p.Life > 0 && p.Age >= p.Life) kill = true;
                    else
                    {
                        Vec2 acc = g * p.GravityScale;
                        if (fields && p.FieldScale != 0)
                            acc += world.FieldAcceleration(p.Position, p.Velocity, 0f, p.Size * 0.5f) * p.FieldScale;
                        p.Velocity += acc * dt;
                        if (p.Drag > 0) p.Velocity *= 1f / (1f + p.Drag * dt);
                        if (OnUpdate != null) OnUpdate(ref p, dt);
                        p.Position += p.Velocity * dt;
                        p.Rotation += p.Spin * dt;

                        if (KillBounds.HasValue && !KillBounds.Value.Contains(p.Position)) kill = true;
                        else if (CollideWithSurfaces && (p.Flags & ParticleFlags.NoCollide) == 0)
                        {
                            float r = Math.Max(0.01f, p.Size * 0.5f);
                            for (int s = 0; s < surfaces.Count; s++)
                            {
                                var surf = surfaces[s];
                                if (!surf.Enabled || surf == p.IgnoreSurface) continue;
                                SurfaceContact c;
                                if (!surf.Collide(p.Position, r, out c)) continue;
                                if (OnLand == null || OnLand(ref p, surf, c)) { kill = true; break; }
                                // Particle stays: rest on the surface.
                                p.Position += c.Normal * c.Depth;
                                float vn = Vec2.Dot(p.Velocity - c.SurfaceVelocity, c.Normal);
                                if (vn < 0) p.Velocity -= c.Normal * vn;
                            }
                        }
                    }
                }
                if (kill) items[i] = items[--count];
                else { items[i] = p; i++; }
            }
        }
    }
}
