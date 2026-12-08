// Rengine - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

namespace Rengine
{
    /// <summary>
    /// Name, version and credit line of the Rengine core.
    /// Products built with Rengine must keep the NOTICE file (Apache-2.0, section 4d).
    /// <see cref="Credit"/> is a ready-made line for credits screens and about boxes.
    /// </summary>
    public static class RengineInfo
    {
        public const string Name = "Rengine";
        public const string Version = "0.2.0";
        public const string Author = "EFE STUDIOS";
        public const string License = "Apache-2.0";
        public const string Copyright = "Copyright 2026 EFE STUDIOS";

        /// <summary>Ready-made credit line, for example for a credits screen.</summary>
        public const string Credit = "Built with Rengine by EFE STUDIOS";

        /// <summary>"Rengine 0.1.0"</summary>
        public static string FullName { get { return Name + " " + Version; } }
    }
}
