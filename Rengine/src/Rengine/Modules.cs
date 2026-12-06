// Rengine - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

namespace Rengine
{
    /// <summary>
    /// A piece of the Rengine series that plugs into a <see cref="World"/>: weather, snow,
    /// water, particles, game rules. The world calls PreStep before physics and PostStep
    /// after physics on every fixed step, in the order modules were added.
    /// </summary>
    public interface IRengineModule
    {
        /// <summary>Module name, for example "Rengine : Snow".</summary>
        string Name { get; }
        string Version { get; }
        bool Enabled { get; }

        void OnAttach(World world);
        void OnDetach(World world);
        void PreStep(World world, float dt);
        void PostStep(World world, float dt);
    }

    /// <summary>Convenient base class for modules: override only what you need.</summary>
    public abstract class RengineModule : IRengineModule
    {
        protected RengineModule() { Enabled = true; }

        public abstract string Name { get; }
        public virtual string Version { get { return RengineInfo.Version; } }
        public bool Enabled { get; set; }

        /// <summary>The world this module is attached to, or null.</summary>
        public World World { get; private set; }

        public void OnAttach(World world)
        {
            World = world;
            Attached(world);
        }

        public void OnDetach(World world)
        {
            Detached(world);
            World = null;
        }

        protected virtual void Attached(World world) { }
        protected virtual void Detached(World world) { }
        public virtual void PreStep(World world, float dt) { }
        public virtual void PostStep(World world, float dt) { }

        public override string ToString() { return Name + " " + Version; }
    }
}
