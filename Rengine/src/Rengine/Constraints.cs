// Rengine - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;

namespace Rengine
{
    /// <summary>
    /// A rule between bodies that the solver keeps true (a joint). Constraints can break:
    /// when <see cref="Error"/> goes past <see cref="BreakThreshold"/> at the end of a step,
    /// the constraint is disabled and <see cref="Broke"/> fires.
    /// </summary>
    public abstract class Constraint
    {
        public World World { get; internal set; }
        public bool Enabled = true;
        public bool Broken { get; private set; }

        /// <summary>
        /// 0..1. How much of the error is fixed per step (1 = rigid, 0.2 = soft spring).
        /// The value is per step, so it does not depend on the iteration count.
        /// </summary>
        public float Stiffness = 1f;

        /// <summary>Error at which the constraint breaks. Infinity = unbreakable.</summary>
        public float BreakThreshold = float.PositiveInfinity;

        public object Tag;

        public event Action<Constraint> Broke;

        /// <summary>How far the constraint currently is from being satisfied, in world units.</summary>
        public abstract float Error { get; }

        /// <summary>True if the constraint uses this body.</summary>
        public abstract bool Involves(Body body);

        internal void SolveInternal(float iterationStiffness)
        {
            if (!Enabled || Broken) return;
            Solve(iterationStiffness);
        }

        /// <summary>Corrects positions. <paramref name="k"/> is the stiffness for this iteration.</summary>
        protected abstract void Solve(float k);

        internal bool CheckBreak()
        {
            if (!Enabled || Broken) return false;
            if (Error > BreakThreshold)
            {
                Break();
                return true;
            }
            return false;
        }

        /// <summary>Breaks the constraint now.</summary>
        public void Break()
        {
            if (Broken) return;
            Broken = true;
            Enabled = false;
            var h = Broke;
            if (h != null) h(this);
            if (World != null) World.RaiseConstraintBroken(this);
        }

        /// <summary>Moves A and B by a correction, shared by inverse mass. delta moves B; -delta moves A.</summary>
        protected static void Share(Body a, Body b, Vec2 delta)
        {
            float wa = a == null ? 0 : a.InvMass;
            float wb = b == null ? 0 : b.InvMass;
            float w = wa + wb;
            if (w <= 0) return;
            if (wa > 0) a.Position -= delta * (wa / w);
            if (wb > 0) b.Position += delta * (wb / w);
        }
    }

    /// <summary>Keeps two bodies at a distance. As a rope it only stops them going further apart.</summary>
    public class DistanceJoint : Constraint
    {
        public Body A, B;
        public float Length;
        /// <summary>Rope mode: only the maximum distance is enforced.</summary>
        public bool Rope;

        public DistanceJoint(Body a, Body b, float length = -1)
        {
            A = a; B = b;
            Length = length >= 0 ? length : Vec2.Distance(a.Position, b.Position);
        }

        public override float Error
        {
            get
            {
                float d = Vec2.Distance(A.Position, B.Position) - Length;
                if (Rope && d < 0) return 0;
                return Math.Abs(d);
            }
        }

        public override bool Involves(Body body) { return body == A || body == B; }

        protected override void Solve(float k)
        {
            Vec2 d = B.Position - A.Position;
            float dist = d.Length;
            if (dist < 1e-6f) return;
            float diff = dist - Length;
            if (Rope && diff <= 0) return;
            // Positive diff: too far apart, pull B toward A.
            Share(A, B, d / dist * (-diff * k));
        }
    }

    /// <summary>
    /// Holds B at a fixed offset from A, like a stack (a snowman, a tower, a head on a body).
    /// The offset does not rotate. A soft stiffness makes the stack wobble.
    /// </summary>
    public class OffsetJoint : Constraint
    {
        public Body A, B;
        public Vec2 Offset;

        public OffsetJoint(Body a, Body b, Vec2 offset)
        {
            A = a; B = b; Offset = offset;
        }

        /// <summary>Uses the current relative position as the offset.</summary>
        public OffsetJoint(Body a, Body b) : this(a, b, b.Position - a.Position) { }

        public Vec2 Target { get { return A.Position + Offset; } }

        public override float Error { get { return Vec2.Distance(B.Position, Target); } }

        public override bool Involves(Body body) { return body == A || body == B; }

        protected override void Solve(float k)
        {
            Vec2 err = Target - B.Position;
            Share(A, B, err * k);
        }
    }

    /// <summary>Pins a body to a fixed point in the world (optionally with slack).</summary>
    public class PinJoint : Constraint
    {
        public Body Body;
        public Vec2 Anchor;
        /// <summary>The body may move this far from the anchor freely.</summary>
        public float Slack;

        public PinJoint(Body body, Vec2 anchor, float slack = 0)
        {
            Body = body; Anchor = anchor; Slack = slack;
        }

        public override float Error { get { return Math.Max(0, Vec2.Distance(Body.Position, Anchor) - Slack); } }

        public override bool Involves(Body body) { return body == Body; }

        protected override void Solve(float k)
        {
            if (Body.InvMass <= 0) return;
            Vec2 d = Body.Position - Anchor;
            float dist = d.Length;
            if (dist <= Slack || dist < 1e-6f) return;
            Body.Position -= d / dist * ((dist - Slack) * k);
        }
    }
}
