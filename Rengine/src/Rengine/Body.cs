// Rengine - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;

namespace Rengine
{
    public enum BodyType
    {
        /// <summary>Moved by forces, gravity and collisions.</summary>
        Dynamic,
        /// <summary>Moved only by its Velocity. Pushes dynamic bodies, is never pushed.</summary>
        Kinematic,
        /// <summary>Never moves.</summary>
        Static
    }

    /// <summary>
    /// A circular rigid body. Rengine simulates bodies with position-based dynamics:
    /// positions are predicted, constraints and contacts correct them, and velocities are
    /// derived from the corrected positions. This keeps stacks and joints stable.
    /// </summary>
    public class Body
    {
        float radius = 10;
        float mass = 1, invMass = 1;

        internal Vec2 prevPosition;
        internal Vec2 force;
        internal Vec2 hashPos;
        internal int index = -1;
        internal bool pendingRemove;

        public Body() { }

        public Body(Vec2 position, float radius, float mass = 1, BodyType type = BodyType.Dynamic)
        {
            Position = position;
            prevPosition = position;
            Radius = radius;
            Mass = mass;
            Type = type;
        }

        /// <summary>Unique id inside its world (0 before the body is added).</summary>
        public int Id { get; internal set; }
        public World World { get; internal set; }
        public string Name;
        public BodyType Type;

        public Vec2 Position;
        public Vec2 Velocity;

        /// <summary>Position at the start of the current step. Useful for render interpolation.</summary>
        public Vec2 PreviousPosition { get { return prevPosition; } }

        public float Radius
        {
            get { return radius; }
            set { radius = Math.Max(1e-4f, value); }
        }

        /// <summary>Mass. Zero or less means infinite mass (the body is never pushed).</summary>
        public float Mass
        {
            get { return mass; }
            set
            {
                mass = value;
                invMass = (value > 0 && !float.IsInfinity(value)) ? 1f / value : 0f;
            }
        }

        /// <summary>Inverse mass used by the solver. Zero for static, kinematic and infinite-mass bodies.</summary>
        public float InvMass { get { return Type == BodyType.Dynamic ? invMass : 0f; } }

        /// <summary>Bounciness, 0 = no bounce, 1 = perfect bounce.</summary>
        public float Restitution = 0.2f;
        /// <summary>Coulomb friction coefficient.</summary>
        public float Friction = 0.5f;
        /// <summary>
        /// Friction used instead of <see cref="Friction"/> when the body rolls on a surface
        /// (<see cref="RollWhenGrounded"/>). Circles roll, so they barely slow down.
        /// </summary>
        public float RollingResistance = 0.03f;
        /// <summary>Velocity damping per second (air resistance).</summary>
        public float LinearDamping = 0.05f;
        public float GravityScale = 1;
        /// <summary>How much force fields (wind and so on) affect this body.</summary>
        public float FieldScale = 1;

        /// <summary>Visual rotation in radians. Rolls with the ground when <see cref="RollWhenGrounded"/> is on.</summary>
        public float Rotation;
        public float AngularVelocity;
        public bool RollWhenGrounded = true;

        /// <summary>True when the body rested on something that holds it up during the last step.</summary>
        public bool Grounded { get; internal set; }
        /// <summary>The surface below the body, if it stands on a surface.</summary>
        public ISurface GroundSurface { get; internal set; }
        /// <summary>The body below this body, if it stands on another body.</summary>
        public Body GroundBody { get; internal set; }

        /// <summary>Bodies that share a non-zero group never collide with each other.</summary>
        public int Group;
        /// <summary>Collision layer bits of this body.</summary>
        public int Layer = 1;
        /// <summary>Layers this body collides with.</summary>
        public int Mask = ~0;
        public bool CollideWithSurfaces = true;

        /// <summary>Free slot for game code (e.g. a component or a type marker).</summary>
        public object Tag;
        public object UserData;

        /// <summary>True after the body was removed from its world.</summary>
        public bool Removed { get { return World == null && Id != 0; } }

        public float Speed { get { return Velocity.Length; } }

        public void AddForce(Vec2 f) { force += f; }

        /// <summary>Changes the velocity instantly by impulse / mass.</summary>
        public void AddImpulse(Vec2 impulse) { Velocity += impulse * InvMass; }

        /// <summary>Moves the body without giving it velocity.</summary>
        public void Teleport(Vec2 position)
        {
            Position = position;
            prevPosition = position;
        }

        /// <summary>Sets the mass from area (pi r^2) times density.</summary>
        public void SetMassFromDensity(float density) { Mass = RMath.Pi * radius * radius * density; }

        public bool CanCollideWith(Body other)
        {
            if (Group != 0 && Group == other.Group) return false;
            return (Layer & other.Mask) != 0 && (other.Layer & Mask) != 0;
        }

        public override string ToString()
        {
            return (Name ?? "Body") + "#" + Id + " " + Position + " r=" + radius;
        }
    }
}
