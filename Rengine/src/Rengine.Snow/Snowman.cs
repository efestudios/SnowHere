// Rengine : Snow - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;
using System.Collections.Generic;

namespace Rengine.Snow
{
    /// <summary>
    /// Three stacked snowballs held together by soft joints. It wobbles, and a hard enough hit
    /// breaks a joint and the snowman falls apart (ragdoll). Accessories such as a hat or a
    /// nose can be small bodies on joints that fly off when the snowman collapses.
    /// </summary>
    public class Snowman
    {
        readonly List<OffsetJoint> accessoryJoints = new List<OffsetJoint>();
        readonly List<Body> accessories = new List<Body>();
        readonly World world;

        internal Snowman(World world, Snowball bottom, Snowball middle, Snowball head)
        {
            this.world = world;
            Bottom = bottom; Middle = middle; Head = head;
            Intact = true;
            foreach (var sb in Balls) sb.Snowman = this;
        }

        public Snowball Bottom { get; private set; }
        public Snowball Middle { get; private set; }
        public Snowball Head { get; private set; }
        public bool Intact { get; private set; }
        public IList<Body> Accessories { get { return accessories.AsReadOnly(); } }
        /// <summary>Free slot for game code (for example hat wobble state).</summary>
        public object UserData;

        public IEnumerable<Snowball> Balls
        {
            get { yield return Bottom; yield return Middle; yield return Head; }
        }

        /// <summary>Fires once when the snowman falls apart.</summary>
        public event Action<Snowman> Collapsed;

        /// <summary>
        /// Attaches a small decoration body (hat, nose, arm) to a ball at an offset.
        /// It flies off when the snowman collapses.
        /// </summary>
        public Body AddAccessory(Snowball to, Vec2 offset, float radius, float mass = 0.05f)
        {
            var b = new Body(to.Position + offset, radius, mass);
            b.Group = to.Body.Group;
            b.Name = "Accessory";
            b.Restitution = 0.3f;
            world.AddBody(b);
            var j = new OffsetJoint(to.Body, b, offset);
            j.Stiffness = 0.9f;
            world.AddConstraint(j);
            accessoryJoints.Add(j);
            accessories.Add(b);
            return b;
        }

        /// <summary>Knocks the snowman over now (breaks its joints).</summary>
        public void Collapse()
        {
            if (!Intact) return;
            SnowballSystem.BreakStack(Middle);
            MarkCollapsed();
        }

        internal void MarkCollapsed()
        {
            if (!Intact) return;
            Intact = false;
            foreach (var sb in Balls) if (sb.Snowman == this) sb.Snowman = null;
            for (int i = 0; i < accessoryJoints.Count; i++)
            {
                world.RemoveConstraint(accessoryJoints[i]);
                var a = accessories[i];
                a.Group = 0;
                a.AddImpulse(new Vec2(world.Random.Range(-120f, 120f), world.Random.Range(-260f, -120f)) * a.Mass);
            }
            var h = Collapsed;
            if (h != null) h(this);
        }
    }

    /// <summary>
    /// Sticks balls that rest on top of each other into stacks (up to three), and turns a
    /// stack of three big balls into a <see cref="Snowman"/>.
    /// </summary>
    public class SnowmanBuilder : RengineModule
    {
        readonly List<Snowman> snowmen = new List<Snowman>();
        readonly HashSet<Snowball> hinted = new HashSet<Snowball>();
        int nextGroup = -1000;

        public override string Name { get { return SnowInfo.Name + " / Snowmen"; } }
        public override string Version { get { return SnowInfo.Version; } }

        /// <summary>Every ball of a snowman must be at least this big.</summary>
        public float MinRadius = 18f;
        /// <summary>Balls stick together only when they touch slower than this.</summary>
        public float StickSpeed = 180f;
        /// <summary>How far sideways (0..1 of the contact direction) the upper ball may sit.</summary>
        public float MaxOffCenter = 0.55f;
        /// <summary>Upper ball sits this far into the lower one: offset = factor * (r1 + r2).</summary>
        public float OffsetFactor = 0.78f;
        /// <summary>Joint stiffness per step (lower = more wobble).</summary>
        public float Stiffness = 0.7f;
        /// <summary>Joint breaks when the upper ball is BreakFactor * radius + BreakExtra out of place.</summary>
        public float BreakFactor = 0.7f;
        public float BreakExtra = 5f;
        /// <summary>When false, balls never stick on their own (only <see cref="Build"/> and <see cref="Stack"/>).</summary>
        public bool AutoStack = true;

        public IList<Snowman> Snowmen { get { return snowmen.AsReadOnly(); } }

        public event Action<Snowman> Built;
        /// <summary>Three balls are stacked but at least one is smaller than MinRadius: (bottom, middle, head).</summary>
        public event Action<Snowball, Snowball, Snowball> StackTooSmall;

        /// <summary>Sticks <paramref name="upper"/> on top of <paramref name="lower"/>.</summary>
        public OffsetJoint Stack(Snowball lower, Snowball upper)
        {
            if (World == null) throw new InvalidOperationException("Add the SnowmanBuilder to a world first.");
            Vec2 up = Up(World);
            var j = new OffsetJoint(lower.Body, upper.Body, up * (OffsetFactor * (lower.Radius + upper.Radius)));
            j.Stiffness = Stiffness;
            j.BreakThreshold = upper.Radius * BreakFactor + BreakExtra;
            j.Broke += OnBroke;
            World.AddConstraint(j);
            lower.Above = j;
            upper.Below = j;
            Regroup(lower.StackBase);
            CheckStack(lower.StackBase);
            return j;
        }

        /// <summary>Makes a snowman from three balls (bottom, middle, head) right away.</summary>
        public Snowman Build(Snowball bottom, Snowball middle, Snowball head)
        {
            if (bottom.Above == null) Stack(bottom, middle);
            if (middle.Above == null) Stack(middle, head);
            return middle.Snowman;
        }

        /// <summary>Creates three new balls stacked at a place and joins them into a snowman.</summary>
        public Snowman Spawn(SnowballSystem balls, Vec2 groundPoint, float bottomRadius = 34f)
        {
            Vec2 up = Up(World);
            float r0 = bottomRadius, r1 = bottomRadius * 0.75f, r2 = bottomRadius * 0.55f;
            var a = balls.Create(groundPoint + up * r0, r0);
            var b = balls.Create(a.Position + up * (OffsetFactor * (r0 + r1)), r1);
            var c = balls.Create(b.Position + up * (OffsetFactor * (r1 + r2)), r2);
            return Build(a, b, c);
        }

        static Vec2 Up(World w) { return w.Gravity.LengthSquared > 0 ? -w.Gravity.Normalized : new Vec2(0, -1); }

        static int CountDown(Snowball b) { int n = 1; while (b.BallBelow != null && n < 16) { b = b.BallBelow; n++; } return n; }
        static int CountUp(Snowball b) { int n = 1; while (b.BallAbove != null && n < 16) { b = b.BallAbove; n++; } return n; }

        void Regroup(Snowball baseBall)
        {
            bool stacked = baseBall.BallAbove != null;
            int g = stacked ? nextGroup-- : 0;
            var b = baseBall;
            int guard = 0;
            while (b != null && guard++ < 16) { b.Body.Group = g; b = b.BallAbove; }
        }

        void CheckStack(Snowball baseBall)
        {
            var mid = baseBall.BallAbove;
            var head = mid == null ? null : mid.BallAbove;
            if (head == null) { hinted.Remove(baseBall); return; }
            if (baseBall.Snowman != null) return;
            if (baseBall.Radius >= MinRadius && mid.Radius >= MinRadius && head.Radius >= MinRadius)
            {
                var sm = new Snowman(World, baseBall, mid, head);
                snowmen.Add(sm);
                hinted.Remove(baseBall);
                var h = Built;
                if (h != null) h(sm);
            }
            else if (hinted.Add(baseBall))
            {
                var h = StackTooSmall;
                if (h != null) h(baseBall, mid, head);
            }
        }

        void OnBroke(Constraint c)
        {
            var j = (OffsetJoint)c;
            var lower = SnowballSystem.Of(j.A);
            var upper = SnowballSystem.Of(j.B);
            if (lower == null || upper == null) return;
            var sm = lower.Snowman ?? upper.Snowman;
            if (lower.Above == j) lower.Above = null;
            if (upper.Below == j) upper.Below = null;
            if (World != null) World.RemoveConstraint(j);
            hinted.Remove(lower.StackBase);
            Regroup(lower.StackBase);
            Regroup(upper);
            if (sm != null)
            {
                snowmen.Remove(sm);
                sm.MarkCollapsed();
            }
        }

        public override void PostStep(World world, float dt)
        {
            for (int i = snowmen.Count - 1; i >= 0; i--)
            {
                var sm = snowmen[i];
                if (!sm.Bottom.Alive || !sm.Middle.Alive || !sm.Head.Alive) { snowmen.RemoveAt(i); sm.MarkCollapsed(); }
            }
            if (!AutoStack) return;
            var balls = world.GetModule<SnowballSystem>();
            if (balls == null) return;
            var all = balls.Balls;
            Vec2 up = Up(world);
            for (int i = 0; i < all.Count; i++)
            {
                var a = all[i];
                if (!a.Alive || a.Held) continue;
                for (int k = i + 1; k < all.Count; k++)
                {
                    var b = all[k];
                    if (!b.Alive || b.Held) continue;
                    Vec2 d = b.Position - a.Position;
                    float touch = (a.Radius + b.Radius) * 1.03f;
                    if (d.LengthSquared > touch * touch) continue;
                    bool bOnTop = Vec2.Dot(d, up) > 0;
                    var lower = bOnTop ? a : b;
                    var upper = bOnTop ? b : a;
                    if (lower.Above != null || upper.Below != null) continue;
                    if (CountDown(lower) + CountUp(upper) > 3) continue;
                    Vec2 n = (upper.Position - lower.Position).Normalized;
                    if (Math.Abs(Vec2.Cross(up, n)) > MaxOffCenter) continue;
                    if (Math.Abs(Vec2.Dot(upper.Body.Velocity - lower.Body.Velocity, n)) > StickSpeed) continue;
                    if (upper.Body.Velocity.Length > StickSpeed * 2f) continue;
                    Stack(lower, upper);
                }
            }
        }
    }
}
