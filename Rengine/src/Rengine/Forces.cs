// Rengine - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;

namespace Rengine
{
    /// <summary>
    /// Something that accelerates bodies and particles: wind, drag, attraction, zones.
    /// World gravity is not a field; it is <see cref="World.Gravity"/>.
    /// </summary>
    public interface IForceField
    {
        bool Enabled { get; }

        /// <summary>
        /// Acceleration at a point for an object with the given velocity, inverse mass and radius.
        /// Particles pass invMass = 0, meaning a massless tracer that follows the field.
        /// </summary>
        Vec2 Acceleration(Vec2 position, Vec2 velocity, float invMass, float radius, float time);
    }

    /// <summary>Constant acceleration, optionally only inside a region.</summary>
    public class DirectionalField : IForceField
    {
        public bool Enabled { get; set; }
        public Vec2 Value;
        public RRect? Region;

        public DirectionalField(Vec2 acceleration, RRect? region = null)
        {
            Enabled = true;
            Value = acceleration;
            Region = region;
        }

        public Vec2 Acceleration(Vec2 position, Vec2 velocity, float invMass, float radius, float time)
        {
            if (Region.HasValue && !Region.Value.Contains(position)) return Vec2.Zero;
            return Value;
        }
    }

    /// <summary>
    /// Wind: pulls objects toward the wind velocity. Light and large objects follow the wind
    /// faster. Gusts vary the strength smoothly over time and space.
    /// </summary>
    public class WindField : IForceField
    {
        public bool Enabled { get; set; }

        /// <summary>Base wind velocity in world units per second.</summary>
        public Vec2 Velocity;
        /// <summary>Gust strength, 0 = steady wind, 1 = wind varies between 0 and 2x.</summary>
        public float Gustiness = 0.3f;
        /// <summary>How often gusts change, in gusts per second.</summary>
        public float GustFrequency = 0.25f;
        /// <summary>
        /// How strongly bodies are coupled to the wind (air drag). Acceleration =
        /// Coupling * radius * invMass * (wind - velocity). Bigger and lighter bodies follow faster.
        /// </summary>
        public float Coupling = 0.004f;
        /// <summary>How fast particles (snowflakes, drops) take on the wind speed, per second.</summary>
        public float ParticleCoupling = 1.2f;
        public int Seed = 1337;

        public WindField() { Enabled = true; }

        public WindField(Vec2 velocity) : this() { Velocity = velocity; }

        /// <summary>Gust multiplier at a place and time (around 1).</summary>
        public float GustFactor(Vec2 position, float time)
        {
            if (Gustiness <= 0) return 1;
            float n = RMath.Noise1(time * GustFrequency + position.X * 0.002f, Seed);
            return Math.Max(0f, 1f + n * Gustiness);
        }

        /// <summary>Wind velocity at a place and time, gusts included.</summary>
        public Vec2 WindAt(Vec2 position, float time)
        {
            return Velocity * GustFactor(position, time);
        }

        public Vec2 Acceleration(Vec2 position, Vec2 velocity, float invMass, float radius, float time)
        {
            Vec2 rel = WindAt(position, time) - velocity;
            float k = invMass <= 0 ? ParticleCoupling : Coupling * radius * invMass;
            if (k > 30f) k = 30f; // never overshoot the wind in one step
            return rel * k;
        }
    }

    /// <summary>Linear drag: slows everything down, optionally only inside a region (water, mud).</summary>
    public class DragField : IForceField
    {
        public bool Enabled { get; set; }
        public float Strength;
        public RRect? Region;

        public DragField(float strength, RRect? region = null)
        {
            Enabled = true;
            Strength = strength;
            Region = region;
        }

        public Vec2 Acceleration(Vec2 position, Vec2 velocity, float invMass, float radius, float time)
        {
            if (Region.HasValue && !Region.Value.Contains(position)) return Vec2.Zero;
            return velocity * -Strength;
        }
    }

    /// <summary>Pulls toward (positive strength) or pushes away from (negative) a point.</summary>
    public class RadialField : IForceField
    {
        public bool Enabled { get; set; }
        public Vec2 Center;
        public float Strength;
        public float Radius;

        public RadialField(Vec2 center, float strength, float radius)
        {
            Enabled = true;
            Center = center;
            Strength = strength;
            Radius = radius;
        }

        public Vec2 Acceleration(Vec2 position, Vec2 velocity, float invMass, float radius, float time)
        {
            Vec2 d = Center - position;
            float dist = d.Length;
            if (dist > Radius || dist < 1e-4f) return Vec2.Zero;
            float falloff = 1f - dist / Radius;
            return d / dist * (Strength * falloff);
        }
    }
}
