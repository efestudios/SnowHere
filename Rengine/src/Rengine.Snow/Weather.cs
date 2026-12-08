// Rengine : Snow - Copyright 2026 EFE STUDIOS
// Licensed under the Apache License, Version 2.0. See LICENSE and NOTICE.

using System;

namespace Rengine.Snow
{
    /// <summary>Name and version of the Rengine : Snow engine.</summary>
    public static class SnowInfo
    {
        public const string Name = "Rengine : Snow";
        public const string Version = "0.2.0";
        public const string Credit = "Weather physics by Rengine : Snow (EFE STUDIOS)";
    }

    /// <summary>The weather at one moment: temperature, wind and precipitation.</summary>
    [Serializable]
    public struct WeatherState
    {
        public float TemperatureC;
        /// <summary>Wind speed in km/h.</summary>
        public float WindKmh;
        /// <summary>Direction the wind comes FROM, in degrees clockwise from north (meteorological).</summary>
        public float WindFromDeg;
        /// <summary>Snowfall intensity: 0 none, 0.5 light, 1.3 moderate, 2.5+ heavy.</summary>
        public float Snow;
        /// <summary>Rainfall intensity: 0 none, 0.6 light, 1.2 moderate, 2.2+ heavy.</summary>
        public float Rain;
        public bool Thunder;
        /// <summary>Hail intensity: 0 none, 0.8 some, 1.6+ heavy.</summary>
        public float Hail;
        /// <summary>WMO weather code this state came from, or -1.</summary>
        public int WmoCode;
        public string Description;

        /// <summary>True for snow driven by strong wind.</summary>
        public bool Blizzard { get { return Snow > 0 && WindKmh > 35; } }

        /// <summary>
        /// Horizontal wind for a side view: east is +X (right). Wind from the west pushes right.
        /// </summary>
        public float WindX(float unitsPerKmh)
        {
            float toward = (WindFromDeg + 180f) * RMath.Deg2Rad;
            return (float)Math.Sin(toward) * WindKmh * unitsPerKmh;
        }

        public static WeatherState Clear(float temperatureC)
        {
            var w = new WeatherState();
            w.TemperatureC = temperatureC;
            w.WmoCode = 0;
            w.Description = "clear";
            return w;
        }

        public static WeatherState Snowing(float intensity, float temperatureC = -3, float windKmh = 0, float windFromDeg = 270)
        {
            var w = new WeatherState();
            w.Snow = intensity; w.TemperatureC = temperatureC; w.WindKmh = windKmh; w.WindFromDeg = windFromDeg;
            w.WmoCode = -1;
            w.Description = "snow";
            return w;
        }

        public static WeatherState Raining(float intensity, float temperatureC = 8, float windKmh = 0, float windFromDeg = 270)
        {
            var w = new WeatherState();
            w.Rain = intensity; w.TemperatureC = temperatureC; w.WindKmh = windKmh; w.WindFromDeg = windFromDeg;
            w.WmoCode = -1;
            w.Description = "rain";
            return w;
        }

        public override string ToString()
        {
            return (Description ?? "weather") + ", " + TemperatureC.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " C, wind " +
                   WindKmh.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " km/h";
        }
    }

    /// <summary>
    /// Turns WMO weather codes (used by Open-Meteo and most weather APIs) into a
    /// <see cref="WeatherState"/>.
    /// </summary>
    public static class WmoWeather
    {
        public static WeatherState FromCode(int code, float temperatureC, float windKmh, float windFromDeg)
        {
            var w = new WeatherState();
            w.WmoCode = code;
            w.TemperatureC = temperatureC;
            w.WindKmh = Math.Max(0, windKmh);
            w.WindFromDeg = windFromDeg;
            float snow = 0, rain = 0;
            bool thunder = false;
            float hail = 0;
            string d;
            switch (code)
            {
                case 0: d = "clear"; break;
                case 1: d = "mainly clear"; break;
                case 2: d = "partly cloudy"; break;
                case 3: d = "overcast"; break;
                case 45: case 48: d = "fog"; break;
                case 51: rain = 0.3f; d = "light drizzle"; break;
                case 53: rain = 0.5f; d = "drizzle"; break;
                case 55: rain = 0.8f; d = "dense drizzle"; break;
                case 56: case 57: rain = 0.5f; snow = 0.3f; d = "freezing drizzle"; break;
                case 61: rain = 0.6f; d = "light rain"; break;
                case 63: rain = 1.2f; d = "rain"; break;
                case 65: rain = 2.2f; d = "heavy rain"; break;
                case 66: case 67: rain = 1.2f; snow = 0.4f; d = "freezing rain"; break;
                case 71: snow = 0.6f; d = "light snow"; break;
                case 73: snow = 1.3f; d = "snow"; break;
                case 75: snow = 2.6f; d = "heavy snow"; break;
                case 77: snow = 0.4f; d = "snow grains"; break;
                case 80: rain = 0.8f; d = "light showers"; break;
                case 81: rain = 1.5f; d = "showers"; break;
                case 82: rain = 2.5f; d = "violent showers"; break;
                case 85: snow = 1.2f; d = "snow showers"; break;
                case 86: snow = 2.4f; d = "heavy snow showers"; break;
                case 95: rain = 1.6f; thunder = true; d = "thunderstorm"; break;
                case 96: rain = 1.8f; thunder = true; hail = 0.8f; d = "thunderstorm with hail"; break;
                case 99: rain = 1.8f; thunder = true; hail = 1.6f; d = "thunderstorm with heavy hail"; break;
                default: d = "code " + code; break;
            }
            if (snow > 0 && w.WindKmh > 35) { snow *= 1.5f; d += " (blizzard)"; }
            w.Snow = snow; w.Rain = rain; w.Thunder = thunder; w.Hail = hail; w.Description = d;
            return w;
        }
    }

    /// <summary>
    /// Holds the current weather, blends smoothly toward a new target, drives a
    /// <see cref="WindField"/> in the world and fires lightning during thunderstorms.
    /// </summary>
    public class WeatherSystem : RengineModule
    {
        WeatherState target, current;
        float lightningTimer = 3f;

        public WeatherSystem() : this(WeatherState.Clear(-2)) { }

        public WeatherSystem(WeatherState initial)
        {
            target = current = initial;
            Wind = new WindField();
            WindUnitsPerKmh = 4.8f;
            BlendSeconds = 6f;
        }

        public override string Name { get { return SnowInfo.Name + " / Weather"; } }
        public override string Version { get { return SnowInfo.Version; } }

        /// <summary>Wind field this module adds to the world and keeps updated.</summary>
        public WindField Wind { get; private set; }
        /// <summary>World units per second of wind for each km/h (default 4.8, fits a 96 dpi screen).</summary>
        public float WindUnitsPerKmh;
        /// <summary>Time constant of the smooth blend to a new weather, in seconds.</summary>
        public float BlendSeconds;
        /// <summary>Snow melts above this temperature.</summary>
        public float MeltPointC = 0.5f;

        public WeatherState Current { get { return current; } }
        public WeatherState Target { get { return target; } }

        /// <summary>True while it is cold enough for snow to stay.</summary>
        public bool Freezing { get { return current.TemperatureC <= MeltPointC; } }

        /// <summary>Fires during thunderstorms with a strength 0.5..1.</summary>
        public event Action<float> Lightning;
        /// <summary>Fires whenever a new target weather is set.</summary>
        public event Action<WeatherState> Changed;

        public void Set(WeatherState weather, bool instant = false)
        {
            target = weather;
            if (instant) current = weather;
            var h = Changed;
            if (h != null) h(weather);
        }

        protected override void Attached(World world) { world.AddForceField(Wind); }
        protected override void Detached(World world) { world.RemoveForceField(Wind); }

        public override void PreStep(World world, float dt)
        {
            float k = RMath.SmoothFactor(dt, BlendSeconds);
            current.TemperatureC = RMath.Lerp(current.TemperatureC, target.TemperatureC, k);
            current.WindKmh = RMath.Lerp(current.WindKmh, target.WindKmh, k);
            current.Snow = RMath.Lerp(current.Snow, target.Snow, k);
            current.Rain = RMath.Lerp(current.Rain, target.Rain, k);
            current.Hail = RMath.Lerp(current.Hail, target.Hail, k);
            current.WindFromDeg = LerpAngle(current.WindFromDeg, target.WindFromDeg, k);
            current.Thunder = target.Thunder;
            current.WmoCode = target.WmoCode;
            current.Description = target.Description;
            if (Math.Abs(current.Snow - target.Snow) < 1e-3f) current.Snow = target.Snow;
            if (Math.Abs(current.Rain - target.Rain) < 1e-3f) current.Rain = target.Rain;
            if (Math.Abs(current.Hail - target.Hail) < 1e-3f) current.Hail = target.Hail;

            Wind.Velocity = new Vec2(current.WindX(WindUnitsPerKmh), 0);
            Wind.Gustiness = 0.15f + Math.Min(0.5f, current.WindKmh / 100f);

            if (current.Thunder)
            {
                lightningTimer -= dt;
                if (lightningTimer <= 0)
                {
                    lightningTimer = world.Random.Range(4f, 14f);
                    var h = Lightning;
                    if (h != null) h(world.Random.Range(0.5f, 1f));
                }
            }
        }

        static float LerpAngle(float a, float b, float t)
        {
            float d = ((b - a) % 360f + 540f) % 360f - 180f;
            return (a + d * t + 360f) % 360f;
        }
    }
}
