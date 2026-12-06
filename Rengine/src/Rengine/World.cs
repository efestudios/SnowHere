// Rengine - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;
using System.Collections.Generic;

namespace Rengine
{
    /// <summary>Data about a collision that happened faster than <see cref="World.ImpactThreshold"/>.</summary>
    public struct ImpactInfo
    {
        public Body Body;
        /// <summary>The other body, or null when the body hit a surface.</summary>
        public Body Other;
        /// <summary>The surface, or null when the body hit another body.</summary>
        public ISurface Surface;
        /// <summary>Approach speed along the normal, always positive.</summary>
        public float Speed;
        /// <summary>Normal pointing toward <see cref="Body"/>.</summary>
        public Vec2 Normal;
        public Vec2 Point;
    }

    /// <summary>
    /// The heart of Rengine. A world owns bodies, constraints, surfaces, force fields and
    /// modules, and advances them with a fixed time step. Everything else in the Rengine
    /// series (Rengine : Snow and later engines) plugs in as an <see cref="IRengineModule"/>.
    /// </summary>
    public class World
    {
        readonly List<Body> bodies = new List<Body>();
        readonly List<Constraint> constraints = new List<Constraint>();
        readonly List<ISurface> surfaces = new List<ISurface>();
        readonly List<IForceField> fields = new List<IForceField>();
        readonly List<IRengineModule> modules = new List<IRengineModule>();

        readonly List<Body> pendingAdd = new List<Body>();
        readonly List<Body> pendingRemove = new List<Body>();
        readonly List<Constraint> pendingConstraintRemove = new List<Constraint>();
        readonly List<Contact> contacts = new List<Contact>();
        readonly Dictionary<long, int> contactIndex = new Dictionary<long, int>();
        readonly SpatialHash hash = new SpatialHash();

        int nextBodyId = 1;
        bool stepping;
        float accumulator;

        public World() : this(new Vec2(0, 980)) { }

        /// <param name="gravity">Gravity in world units per second squared. Default is screen-style (Y down, 980 px/s^2).</param>
        public World(Vec2 gravity)
        {
            Gravity = gravity;
            Random = new RandomX(12345);
        }

        public Vec2 Gravity;
        /// <summary>Length of one simulation step in seconds.</summary>
        public float FixedDt = 1f / 60f;
        /// <summary>Solver iterations per step. More = stiffer stacks and joints, slower.</summary>
        public int Iterations = 6;
        /// <summary>Update() never runs more steps than this per call (prevents the spiral of death).</summary>
        public int MaxStepsPerUpdate = 5;
        /// <summary>Collisions faster than this fire <see cref="Impact"/>.</summary>
        public float ImpactThreshold = 120f;
        /// <summary>Bounces slower than this do not bounce (prevents jitter on the ground).</summary>
        public float RestitutionThreshold = 60f;
        /// <summary>Overlapping bodies are pushed apart at most this fast. Prevents explosions.</summary>
        public float MaxSeparationSpeed = 900f;
        /// <summary>Optional box that keeps bodies inside.</summary>
        public RRect? Bounds;
        public RandomX Random;

        /// <summary>Simulated time in seconds.</summary>
        public float Time { get; private set; }
        public long StepCount { get; private set; }
        /// <summary>0..1, how far real time is between the last step and the next. Use it to interpolate rendering.</summary>
        public float Alpha { get; private set; }

        public IList<Body> Bodies { get { return bodies.AsReadOnly(); } }
        public IList<Constraint> Constraints { get { return constraints.AsReadOnly(); } }
        public IList<ISurface> Surfaces { get { return surfaces.AsReadOnly(); } }
        public IList<IForceField> ForceFields { get { return fields.AsReadOnly(); } }
        public IList<IRengineModule> Modules { get { return modules.AsReadOnly(); } }
        public int BodyCount { get { return bodies.Count; } }
        internal List<ISurface> SurfaceList { get { return surfaces; } }
        internal int FieldCount { get { return fields.Count; } }

        /// <summary>Fires for collisions faster than <see cref="ImpactThreshold"/>.</summary>
        public event Action<ImpactInfo> Impact;
        public event Action<Constraint> ConstraintBroken;
        public event Action<Body> BodyAdded;
        public event Action<Body> BodyRemoved;
        /// <summary>Fires at the start of every step (after modules' PreStep).</summary>
        public event Action<World, float> PreStep;
        /// <summary>Fires at the end of every step (after modules' PostStep).</summary>
        public event Action<World, float> PostStep;

        // ------------------------------------------------------------------ content

        public Body AddBody(Body body)
        {
            if (body == null) throw new ArgumentNullException("body");
            if (body.World != null) throw new InvalidOperationException("Body is already in a world.");
            body.World = this;
            body.Id = nextBodyId++;
            body.prevPosition = body.Position;
            body.pendingRemove = false;
            if (stepping) pendingAdd.Add(body);
            else AddNow(body);
            return body;
        }

        /// <summary>Creates and adds a dynamic circle body.</summary>
        public Body CreateBody(Vec2 position, float radius, float mass = 1)
        {
            return AddBody(new Body(position, radius, mass));
        }

        void AddNow(Body b)
        {
            b.index = bodies.Count;
            bodies.Add(b);
            var h = BodyAdded;
            if (h != null) h(b);
        }

        /// <summary>Removes a body and every constraint that uses it. Safe to call during events.</summary>
        public void RemoveBody(Body body)
        {
            if (body == null || body.World != this || body.pendingRemove) return;
            body.pendingRemove = true;
            if (stepping) pendingRemove.Add(body);
            else RemoveNow(body);
        }

        void RemoveNow(Body b)
        {
            int pa = pendingAdd.IndexOf(b);
            if (pa >= 0) pendingAdd.RemoveAt(pa);
            else if (b.index >= 0 && b.index < bodies.Count && bodies[b.index] == b)
            {
                int last = bodies.Count - 1;
                bodies[b.index] = bodies[last];
                bodies[b.index].index = b.index;
                bodies.RemoveAt(last);
            }
            for (int i = constraints.Count - 1; i >= 0; i--)
                if (constraints[i].Involves(b)) { constraints[i].World = null; constraints.RemoveAt(i); }
            b.index = -1;
            b.World = null;
            var h = BodyRemoved;
            if (h != null) h(b);
        }

        public T AddConstraint<T>(T c) where T : Constraint
        {
            c.World = this;
            constraints.Add(c);
            return c;
        }

        /// <summary>Removes a constraint. Safe to call during events.</summary>
        public void RemoveConstraint(Constraint c)
        {
            if (c == null) return;
            if (stepping) { c.Enabled = false; pendingConstraintRemove.Add(c); return; }
            if (constraints.Remove(c)) c.World = null;
        }

        public T AddSurface<T>(T s) where T : ISurface { surfaces.Add(s); return s; }
        public bool RemoveSurface(ISurface s) { return surfaces.Remove(s); }

        public T AddForceField<T>(T f) where T : IForceField { fields.Add(f); return f; }
        public bool RemoveForceField(IForceField f) { return fields.Remove(f); }

        /// <summary>Plugs a module into the world. Modules run in the order they were added.</summary>
        public T AddModule<T>(T module) where T : IRengineModule
        {
            if (module == null) throw new ArgumentNullException("module");
            modules.Add(module);
            module.OnAttach(this);
            return module;
        }

        public bool RemoveModule(IRengineModule module)
        {
            if (!modules.Remove(module)) return false;
            module.OnDetach(this);
            return true;
        }

        /// <summary>The first module of the given type, or null.</summary>
        public T GetModule<T>() where T : class, IRengineModule
        {
            for (int i = 0; i < modules.Count; i++)
            {
                var m = modules[i] as T;
                if (m != null) return m;
            }
            return null;
        }

        /// <summary>Removes all bodies, constraints, surfaces and fields. Modules stay.</summary>
        public void Clear()
        {
            for (int i = bodies.Count - 1; i >= 0; i--) { bodies[i].World = null; bodies[i].index = -1; }
            bodies.Clear();
            pendingAdd.Clear();
            pendingRemove.Clear();
            for (int i = 0; i < constraints.Count; i++) constraints[i].World = null;
            constraints.Clear();
            surfaces.Clear();
            fields.Clear();
        }

        /// <summary>Text that lists the engine and its modules, for credits and about boxes.</summary>
        public string Describe()
        {
            var parts = new List<string>();
            parts.Add(RengineInfo.FullName);
            for (int i = 0; i < modules.Count; i++) parts.Add(modules[i].Name + " " + modules[i].Version);
            return string.Join(", ", parts.ToArray()) + " - " + RengineInfo.Credit;
        }

        internal void RaiseConstraintBroken(Constraint c)
        {
            var h = ConstraintBroken;
            if (h != null) h(c);
        }

        // ------------------------------------------------------------------ queries

        /// <summary>The body whose circle contains the point, or null. Bodies added last win.</summary>
        public Body BodyAt(Vec2 point)
        {
            for (int i = bodies.Count - 1; i >= 0; i--)
            {
                var b = bodies[i];
                if (Vec2.DistanceSquared(b.Position, point) <= b.Radius * b.Radius) return b;
            }
            return null;
        }

        /// <summary>Adds every body that overlaps the circle to <paramref name="results"/>.</summary>
        public void BodiesInCircle(Vec2 center, float radius, List<Body> results)
        {
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                float r = radius + b.Radius;
                if (Vec2.DistanceSquared(b.Position, center) <= r * r) results.Add(b);
            }
        }

        /// <summary>Total acceleration from all force fields at a point.</summary>
        public Vec2 FieldAcceleration(Vec2 position, Vec2 velocity, float invMass, float radius)
        {
            Vec2 a = Vec2.Zero;
            for (int i = 0; i < fields.Count; i++)
                if (fields[i].Enabled) a += fields[i].Acceleration(position, velocity, invMass, radius, Time);
            return a;
        }

        // ------------------------------------------------------------------ simulation

        /// <summary>
        /// Advances the world by real elapsed time using fixed steps. Call it once per frame.
        /// Returns the number of steps that ran.
        /// </summary>
        public int Update(float elapsedSeconds)
        {
            if (elapsedSeconds < 0) elapsedSeconds = 0;
            accumulator += Math.Min(elapsedSeconds, FixedDt * MaxStepsPerUpdate);
            int steps = 0;
            while (accumulator >= FixedDt && steps < MaxStepsPerUpdate)
            {
                Step(FixedDt);
                accumulator -= FixedDt;
                steps++;
            }
            if (steps == MaxStepsPerUpdate && accumulator > FixedDt) accumulator = 0;
            Alpha = accumulator / FixedDt;
            return steps;
        }

        /// <summary>Runs exactly one step of <paramref name="dt"/> seconds.</summary>
        public void Step(float dt)
        {
            if (dt <= 0) return;
            stepping = true;
            try
            {
                for (int i = 0; i < modules.Count; i++) if (modules[i].Enabled) modules[i].PreStep(this, dt);
                var pre = PreStep;
                if (pre != null) pre(this, dt);

                Integrate(dt);
                SolvePositions(dt);
                UpdateVelocities(dt);
                SolveVelocities(dt);
                FinishBodies(dt);

                for (int i = 0; i < constraints.Count; i++) constraints[i].CheckBreak();
                RaiseImpacts();

                Time += dt;
                StepCount++;

                for (int i = 0; i < modules.Count; i++) if (modules[i].Enabled) modules[i].PostStep(this, dt);
                var post = PostStep;
                if (post != null) post(this, dt);
            }
            finally
            {
                stepping = false;
                Flush();
            }
        }

        void Flush()
        {
            if (pendingConstraintRemove.Count > 0)
            {
                for (int i = 0; i < pendingConstraintRemove.Count; i++)
                    if (constraints.Remove(pendingConstraintRemove[i])) pendingConstraintRemove[i].World = null;
                pendingConstraintRemove.Clear();
            }
            if (pendingRemove.Count > 0)
            {
                var list = pendingRemove.ToArray();
                pendingRemove.Clear();
                for (int i = 0; i < list.Length; i++) RemoveNow(list[i]);
            }
            if (pendingAdd.Count > 0)
            {
                var list = pendingAdd.ToArray();
                pendingAdd.Clear();
                for (int i = 0; i < list.Length; i++) AddNow(list[i]);
            }
        }

        void Integrate(float dt)
        {
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                b.prevPosition = b.Position;
                b.Grounded = false;
                b.GroundSurface = null;
                b.GroundBody = null;
                if (b.Type == BodyType.Static) { b.Velocity = Vec2.Zero; b.force = Vec2.Zero; continue; }
                if (b.Type == BodyType.Kinematic) { b.Position += b.Velocity * dt; b.force = Vec2.Zero; continue; }

                Vec2 acc = Gravity * b.GravityScale + b.force * b.InvMass;
                if (b.FieldScale != 0 && fields.Count > 0)
                    acc += FieldAcceleration(b.Position, b.Velocity, b.InvMass, b.Radius) * b.FieldScale;
                b.Velocity += acc * dt;
                if (b.LinearDamping > 0) b.Velocity *= 1f / (1f + b.LinearDamping * dt);
                b.Position += b.Velocity * dt;
                b.force = Vec2.Zero;
            }
        }

        struct Contact
        {
            public Body A;          // the body pushed out along Normal
            public Body B;          // other body or null
            public ISurface S;      // surface or null
            public Vec2 Normal;     // from B (or surface) toward A
            public float PreVn;     // relative normal velocity before the position solve (negative = approaching)
            public float Depth;
            public Vec2 SurfaceVelocity;
            public Vec2 Point;
            public float Friction;
            public float Restitution;
        }

        void SolvePositions(float dt)
        {
            contacts.Clear();
            contactIndex.Clear();
            int n = Math.Max(1, Iterations);
            float maxPush = MaxSeparationSpeed * dt / n;
            hash.Build(bodies);

            // Convert per-step stiffness to per-iteration stiffness so results do not depend on n.
            for (int it = 0; it < n; it++)
            {
                for (int c = 0; c < constraints.Count; c++)
                {
                    var con = constraints[c];
                    float k = RMath.Clamp01(con.Stiffness);
                    float kIt = k >= 1f ? 1f : 1f - (float)Math.Pow(1f - k, 1.0 / n);
                    con.SolveInternal(kIt);
                }
                SolveBodyContacts(maxPush);
                SolveSurfaceContacts();
                SolveBounds();
            }
        }

        void SolveBodyContacts(float maxPush)
        {
            hash.ForEachPair(bodies, pairHandler ?? (pairHandler = HandlePair), maxPush);
        }

        Action<Body, Body, float> pairHandler;

        void HandlePair(Body a, Body b, float maxPush)
        {
            if (!a.CanCollideWith(b)) return;
            float wa = a.InvMass, wb = b.InvMass, w = wa + wb;
            if (w <= 0) return;
            Vec2 d = a.Position - b.Position;
            float r = a.Radius + b.Radius;
            float dist2 = d.LengthSquared;
            if (dist2 >= r * r) return;
            float dist = (float)Math.Sqrt(dist2);
            Vec2 nrm = dist > 1e-6f ? d / dist : new Vec2(0, -1);
            float depth = r - dist;
            float push = Math.Min(depth, maxPush);
            if (wa > 0) a.Position += nrm * (push * wa / w);
            if (wb > 0) b.Position -= nrm * (push * wb / w);

            long key = ((long)Math.Min(a.Id, b.Id) << 32) | (uint)Math.Max(a.Id, b.Id);
            int idx;
            if (contactIndex.TryGetValue(key, out idx))
            {
                var c = contacts[idx];
                if (c.A != a) { nrm = -nrm; }
                c.Normal = nrm;
                if (depth > c.Depth) c.Depth = depth;
                contacts[idx] = c;
            }
            else
            {
                var c = new Contact();
                c.A = a; c.B = b; c.Normal = nrm; c.Depth = depth;
                c.PreVn = Vec2.Dot(a.Velocity - b.Velocity, nrm);
                c.Point = b.Position + nrm * b.Radius;
                c.Friction = (float)Math.Sqrt(a.Friction * b.Friction);
                c.Restitution = Math.Max(a.Restitution, b.Restitution);
                contactIndex[key] = contacts.Count;
                contacts.Add(c);
            }
        }

        void SolveSurfaceContacts()
        {
            if (surfaces.Count == 0) return;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                if (b.InvMass <= 0 || !b.CollideWithSurfaces) continue;
                for (int s = 0; s < surfaces.Count; s++)
                {
                    var surf = surfaces[s];
                    if (!surf.Enabled) continue;
                    SurfaceContact sc;
                    if (!surf.Collide(b.Position, b.Radius, out sc)) continue;
                    var ow = surf as IOneWaySurface;
                    if (ow != null && ow.IsOneWay)
                    {
                        // already deep inside when the step began: it came from below, let it pass
                        SurfaceContact before;
                        if (surf.Collide(b.PreviousPosition, b.Radius, out before) && before.Depth > Math.Max(b.Radius * 0.5f, 2f)) continue;
                    }
                    b.Position += sc.Normal * sc.Depth;

                    long key = ((long)b.Id << 32) | (uint)(0x40000000 + s);
                    int idx;
                    if (contactIndex.TryGetValue(key, out idx))
                    {
                        var c = contacts[idx];
                        c.Normal = sc.Normal;
                        if (sc.Depth > c.Depth) c.Depth = sc.Depth;
                        contacts[idx] = c;
                    }
                    else
                    {
                        var c = new Contact();
                        c.A = b; c.S = surf; c.Normal = sc.Normal; c.Depth = sc.Depth;
                        c.SurfaceVelocity = sc.SurfaceVelocity;
                        c.PreVn = Vec2.Dot(b.Velocity - sc.SurfaceVelocity, sc.Normal);
                        c.Point = sc.Point;
                        c.Friction = b.RollWhenGrounded ? b.RollingResistance : (float)Math.Sqrt(b.Friction * surf.Friction);
                        c.Restitution = b.Restitution;
                        contactIndex[key] = contacts.Count;
                        contacts.Add(c);
                    }
                }
            }
        }

        void SolveBounds()
        {
            if (!Bounds.HasValue) return;
            var r = Bounds.Value;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                if (b.InvMass <= 0) continue;
                Vec2 p = b.Position;
                float rad = b.Radius;
                if (p.X < r.Left + rad) p.X = r.Left + rad;
                if (p.X > r.Right - rad) p.X = r.Right - rad;
                if (p.Y < r.Top + rad) p.Y = r.Top + rad;
                if (p.Y > r.Bottom - rad) p.Y = r.Bottom - rad;
                if (p != b.Position)
                {
                    // Walls: kill the velocity that goes into the wall.
                    if (p.X != b.Position.X) b.Velocity.X = 0;
                    if (p.Y != b.Position.Y) b.Velocity.Y = 0;
                    if (p.Y < b.Position.Y && Gravity.Y > 0 || p.Y > b.Position.Y && Gravity.Y < 0) b.Grounded = true;
                    b.Position = p;
                }
            }
        }

        void UpdateVelocities(float dt)
        {
            float inv = 1f / dt;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                if (b.Type != BodyType.Dynamic) continue;
                b.Velocity = (b.Position - b.prevPosition) * inv;
            }
        }

        void SolveVelocities(float dt)
        {
            Vec2 up = Gravity.LengthSquared > 0 ? -Gravity.Normalized : new Vec2(0, -1);
            for (int i = 0; i < contacts.Count; i++)
            {
                var c = contacts[i];
                Body a = c.A, b = c.B;
                Vec2 vOther = b != null ? b.Velocity : c.SurfaceVelocity;
                float wa = a.InvMass, wb = b != null ? b.InvMass : 0f, w = wa + wb;
                if (w <= 0) continue;
                Vec2 n = c.Normal;
                Vec2 rel = a.Velocity - vOther;
                float vn = Vec2.Dot(rel, n);
                Vec2 vt = rel - n * vn;

                // Friction (Coulomb, limited by the normal correction).
                float vtLen = vt.Length;
                if (vtLen > 1e-6f)
                {
                    float maxF = c.Friction * Math.Abs(c.Depth / dt + Math.Max(0, -c.PreVn) * 0.25f);
                    float dvt = Math.Min(vtLen, maxF);
                    Vec2 dv = vt / vtLen * -dvt;
                    a.Velocity += dv * (wa / w);
                    if (b != null) b.Velocity -= dv * (wb / w);
                }

                // Restitution.
                if (c.PreVn < -RestitutionThreshold && c.Restitution > 0)
                {
                    float target = -c.Restitution * c.PreVn;
                    float dvn = target - vn;
                    if (dvn > 0)
                    {
                        a.Velocity += n * (dvn * wa / w);
                        if (b != null) b.Velocity -= n * (dvn * wb / w);
                    }
                }

                // Ground detection: the contact normal points up against gravity.
                if (Vec2.Dot(n, up) > 0.5f)
                {
                    a.Grounded = true;
                    if (c.S != null) a.GroundSurface = c.S; else a.GroundBody = b;
                }
                else if (b != null && Vec2.Dot(-n, up) > 0.5f)
                {
                    b.Grounded = true;
                    b.GroundBody = a;
                }
            }
        }

        void FinishBodies(float dt)
        {
            Vec2 g = Gravity.LengthSquared > 0 ? Gravity.Normalized : new Vec2(0, 1);
            Vec2 along = new Vec2(-g.Y, g.X); // direction of travel that rolls clockwise on the ground
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                if (b.Type != BodyType.Dynamic) continue;
                if (b.Grounded && b.RollWhenGrounded)
                {
                    Vec2 rel = b.Velocity - (b.GroundSurface != null ? GroundVelocity(b) : (b.GroundBody != null ? b.GroundBody.Velocity : Vec2.Zero));
                    b.AngularVelocity = -Vec2.Dot(rel, along) / b.Radius;
                }
                else b.AngularVelocity *= 1f / (1f + 0.5f * dt);
                b.Rotation += b.AngularVelocity * dt;
                if (b.Rotation > RMath.TwoPi || b.Rotation < -RMath.TwoPi) b.Rotation %= RMath.TwoPi;
            }
        }

        Vec2 GroundVelocity(Body b)
        {
            for (int i = 0; i < contacts.Count; i++)
                if (contacts[i].A == b && contacts[i].S == b.GroundSurface) return contacts[i].SurfaceVelocity;
            return Vec2.Zero;
        }

        void RaiseImpacts()
        {
            var h = Impact;
            if (h == null) return;
            for (int i = 0; i < contacts.Count; i++)
            {
                var c = contacts[i];
                float speed = -c.PreVn;
                if (speed < ImpactThreshold) continue;
                var info = new ImpactInfo();
                info.Body = c.A; info.Other = c.B; info.Surface = c.S;
                info.Speed = speed; info.Normal = c.Normal; info.Point = c.Point;
                h(info);
                if (c.B != null)
                {
                    info.Body = c.B; info.Other = c.A; info.Normal = -c.Normal;
                    h(info);
                }
            }
        }
    }

    /// <summary>Uniform grid broadphase. Rebuilt every step; cheap for thousands of bodies.</summary>
    internal sealed class SpatialHash
    {
        readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();
        readonly Stack<List<int>> pool = new Stack<List<int>>();
        float cellSize = 64;
        float inv = 1f / 64;

        public void Build(List<Body> bodies)
        {
            foreach (var kv in cells) { kv.Value.Clear(); pool.Push(kv.Value); }
            cells.Clear();
            float maxR = 1;
            for (int i = 0; i < bodies.Count; i++) if (bodies[i].Radius > maxR) maxR = bodies[i].Radius;
            cellSize = Math.Max(8f, maxR * 2f);
            inv = 1f / cellSize;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                b.hashPos = b.Position;
                int x0 = Cell(b.Position.X - b.Radius), x1 = Cell(b.Position.X + b.Radius);
                int y0 = Cell(b.Position.Y - b.Radius), y1 = Cell(b.Position.Y + b.Radius);
                for (int x = x0; x <= x1; x++)
                    for (int y = y0; y <= y1; y++)
                    {
                        long key = ((long)x << 32) ^ (uint)y;
                        List<int> list;
                        if (!cells.TryGetValue(key, out list))
                        {
                            list = pool.Count > 0 ? pool.Pop() : new List<int>(4);
                            cells[key] = list;
                        }
                        list.Add(i);
                    }
            }
        }

        int Cell(float v) { return (int)Math.Floor(v * inv); }

        /// <summary>Calls the handler once for every pair of bodies that share a cell.</summary>
        public void ForEachPair(List<Body> bodies, Action<Body, Body, float> handler, float arg)
        {
            foreach (var kv in cells)
            {
                var list = kv.Value;
                if (list.Count < 2) continue;
                for (int p = 0; p < list.Count; p++)
                    for (int q = p + 1; q < list.Count; q++)
                    {
                        int a = list[p], b = list[q];
                        if (a >= bodies.Count || b >= bodies.Count) continue;
                        if (!FirstSharedCell(bodies[a], bodies[b], kv.Key)) continue;
                        handler(bodies[a], bodies[b], arg);
                    }
            }
        }

        // A pair that shares several cells is handled only in the lowest shared cell.
        bool FirstSharedCell(Body a, Body b, long key)
        {
            int ax0 = Cell(a.hashPos.X - a.Radius), ay0 = Cell(a.hashPos.Y - a.Radius);
            int bx0 = Cell(b.hashPos.X - b.Radius), by0 = Cell(b.hashPos.Y - b.Radius);
            int x = Math.Max(ax0, bx0), y = Math.Max(ay0, by0);
            long first = ((long)x << 32) ^ (uint)y;
            return first == key;
        }
    }
}
