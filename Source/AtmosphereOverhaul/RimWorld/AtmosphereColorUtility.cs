using UnityEngine;

namespace AtmosphereOverhaul.RimWorld
{
    public static class AtmosphereColorUtility
    {
        public const float StandardPressurePascals = 100000f;
        public const float SolverPressureToPascals = 1000f;
        public const float StandardUpperAirPressurePascals = 50000f;
        public const float UpperAirSolverPressureToPascals = 400f;

        private static readonly Color HumidityDry = new Color(160f / 255f, 80f / 255f, 0f);
        private static readonly Color HumidityWet = new Color(0f, 160f / 255f, 160f / 255f);
        private static readonly Color OxygenZero = new Color(0.35f, 0.015f, 0.015f);
        private static readonly Color OxygenNormal = Color.green;
        private static readonly Color OxygenHalf = Color.blue;
        private static readonly Color OxygenFull = new Color(1f, 0f, 0.75f);

        private static readonly float[] WindSpeedStops =
        {
            0f, 2f, 4f, 6f, 8f, 10f, 12f, 14f, 18f, 22f, 26f, 30f, 34f, 38f, 42f,
            70f, 120f
        };

        private static readonly Color[] WindColorStops =
        {
            new Color(0.35f, 0.31f, 0.59f),
            new Color(0.25f, 0.39f, 0.72f),
            new Color(0.16f, 0.48f, 0.82f),
            new Color(0.10f, 0.60f, 0.86f),
            new Color(0.08f, 0.72f, 0.78f),
            new Color(0.10f, 0.70f, 0.38f),
            new Color(0.25f, 0.76f, 0.25f),
            new Color(0.48f, 0.80f, 0.18f),
            new Color(0.91f, 0.86f, 0.10f),
            new Color(0.96f, 0.65f, 0.12f),
            new Color(0.94f, 0.39f, 0.16f),
            new Color(0.88f, 0.18f, 0.24f),
            new Color(0.78f, 0.12f, 0.38f),
            new Color(0.60f, 0.08f, 0.28f),
            new Color(0.38f, 0.06f, 0.17f),
            new Color(0.50f, 0.10f, 0.50f),
            new Color(0.60f, 0.25f, 0.95f)
        };

        public static Color HumidityColor(float humidity01)
        {
            return LerpHueSaturationValue(HumidityDry, HumidityWet, Mathf.Clamp01(humidity01));
        }

        public static Color OxygenColor(float percent)
        {
            float value = Mathf.Clamp(percent, 0f, 100f);
            if (value <= 21f)
                return LerpHueSaturationValue(OxygenZero, OxygenNormal, value / 21f);
            if (value <= 50f)
                return LerpHueSaturationValue(OxygenNormal, OxygenHalf, (value - 21f) / 29f);
            return LerpHueSaturationValue(OxygenHalf, OxygenFull, (value - 50f) / 50f);
        }

        public static Color PressureColor(float pressurePascals)
        {
            return PressureColor(pressurePascals, StandardPressurePascals, 80000f, 125000f);
        }

                public static Color PressureColor(float pressurePascals, Verse.Map map)
        {
            return VacuumEnvironment.IsVacuumMap(map) ? OrbitPressureColor(pressurePascals) : PressureColor(pressurePascals);
        }

        public static Color OrbitPressureColor(float pressurePascals)
        {
            if (pressurePascals <= 10000f) return Color.blue;
            if (pressurePascals >= 170000f) return Color.red;
            if (pressurePascals < 80000f)
                return Color.HSVToRGB(Mathf.Lerp(2f / 3f, 1f / 3f, Mathf.InverseLerp(10000f, 80000f, pressurePascals)), 1f, 1f);
            if (pressurePascals <= 100000f) return Color.HSVToRGB(1f / 3f, 1f, 1f);
            return Color.HSVToRGB(Mathf.Lerp(1f / 3f, 0f, Mathf.InverseLerp(100000f, 170000f, pressurePascals)), 1f, 1f);
        }

                private static readonly float[] OrbitTemperatureStops = { -100f, 0f, 15f, 25f, 60f, 120f };
        private static readonly Color[] OrbitTemperatureColors =
        {
            Verse.ColorLibrary.DarkBlue, Verse.ColorLibrary.Blue, Verse.ColorLibrary.Green, Verse.ColorLibrary.Green,
            Verse.ColorLibrary.Yellow, Verse.ColorLibrary.Red
        };

        private static readonly float[] VanillaTemperatureStops = { -25f, 0f, 25f, 50f, 100f };
        private static readonly Color[] VanillaTemperatureColors =
        {
            Verse.ColorLibrary.DarkBlue, Verse.ColorLibrary.Blue, Verse.ColorLibrary.Green, Verse.ColorLibrary.Yellow, Verse.ColorLibrary.Red
        };

        private static readonly float[] SmoothTemperatureStops = { -40f, -25f, -10f, 0f, 10f, 20f, 28f, 38f, 50f, 75f, 100f };
        private static readonly Color[] SmoothTemperatureColors =
        {
            new Color(0.13f, 0.07f, 0.45f), new Color(0.06f, 0.18f, 0.75f), new Color(0.10f, 0.42f, 0.95f),
            new Color(0.16f, 0.70f, 0.95f), new Color(0.20f, 0.84f, 0.68f), new Color(0.38f, 0.85f, 0.28f),
            new Color(0.68f, 0.90f, 0.18f), new Color(0.98f, 0.88f, 0.15f), new Color(1.00f, 0.58f, 0.10f),
            new Color(0.93f, 0.22f, 0.10f), new Color(0.65f, 0.04f, 0.12f)
        };

        public static Color SmoothTemperatureColor(float celsius)
        {
            float[] x = SmoothTemperatureStops; Color[] c = SmoothTemperatureColors;
            int n = x.Length;
            if (celsius <= x[0]) return c[0];
            if (celsius >= x[n - 1]) return c[n - 1];
            int i = 0;
            while (i < n - 2 && celsius >= x[i + 1]) i++;
            float t = Mathf.InverseLerp(x[i], x[i + 1], celsius);
            Color p0 = c[Mathf.Max(i - 1, 0)], p1 = c[i], p2 = c[i + 1], p3 = c[Mathf.Min(i + 2, n - 1)];
            float t2 = t * t, t3 = t2 * t;
            Color r = 0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (3f * p1 - p0 - 3f * p2 + p3) * t3);
            return new Color(Mathf.Clamp01(r.r), Mathf.Clamp01(r.g), Mathf.Clamp01(r.b), 1f);
        }

        private static readonly float[] OrbitAxis = { -100f, 0f, 15f, 25f, 60f, 120f };
        private static readonly float[] OrbitToScale = { -40f, 0f, 15f, 25f, 50f, 100f };

                public static Color TemperatureColor(float celsius, Verse.Map map)
        {
            if (VacuumEnvironment.IsVacuumMap(map)) return OrbitTemperatureColor(celsius);
            return SmoothTemperatureColor(celsius);
        }

        public static Color OrbitTemperatureColor(float celsius)
        {
            if (celsius <= OrbitAxis[0]) return SmoothTemperatureColor(OrbitToScale[0]);
            for (int i = 1; i < OrbitAxis.Length; i++)
                if (celsius < OrbitAxis[i])
                    return SmoothTemperatureColor(Mathf.Lerp(OrbitToScale[i - 1], OrbitToScale[i], Mathf.InverseLerp(OrbitAxis[i - 1], OrbitAxis[i], celsius)));
            return SmoothTemperatureColor(OrbitToScale[OrbitToScale.Length - 1]);
        }

        public static Color UpperAirPressureColor(float pressurePascals)
        {
            return PressureColor(pressurePascals, StandardUpperAirPressurePascals, 30000f, 70000f);
        }

        private static Color PressureColor(float pressurePascals, float standardPressurePascals, float lowPressurePascals, float highPressurePascals)
        {
            if (pressurePascals <= lowPressurePascals)
            {
                return Color.blue;
            }

            if (pressurePascals >= highPressurePascals)
            {
                return Color.red;
            }

            if (pressurePascals <= standardPressurePascals)
            {
                float t = Mathf.InverseLerp(lowPressurePascals, standardPressurePascals, pressurePascals);
                return Color.HSVToRGB(Mathf.Lerp(2f / 3f, 1f / 3f, t), 1f, 1f);
            }

            float highPressureT = Mathf.InverseLerp(standardPressurePascals, highPressurePascals, pressurePascals);
            return Color.HSVToRGB(Mathf.Lerp(1f / 3f, 0f, highPressureT), 1f, 1f);
        }

        public static Color WindSpeedColor(float metersPerSecond)
        {
            float speed = Mathf.Max(0f, metersPerSecond);
            if (speed >= WindSpeedStops[WindSpeedStops.Length - 1])
            {
                return WindColorStops[WindColorStops.Length - 1];
            }

            for (int i = 1; i < WindSpeedStops.Length; i++)
            {
                if (speed <= WindSpeedStops[i])
                {
                    float t = Mathf.InverseLerp(WindSpeedStops[i - 1], WindSpeedStops[i], speed);
                    return Color.Lerp(WindColorStops[i - 1], WindColorStops[i], t);
                }
            }

            return WindColorStops[WindColorStops.Length - 1];
        }

        public static float PressurePascalsFromSolver(float solverPressure)
        {
            float pressurePascals = StandardPressurePascals + solverPressure * CurrentSolverPressureToPascals();
            if (pressurePascals < 0f)
            {
                return 0f;
            }

            return pressurePascals;
        }

        public static float UpperAirPressurePascalsFromSolver(float solverPressure)
        {
            float pressurePascals = StandardUpperAirPressurePascals + solverPressure * UpperAirSolverPressureToPascals;
            if (pressurePascals < 0f)
            {
                return 0f;
            }

            return pressurePascals;
        }

        public static float CurrentSolverPressureToPascals()
        {
            return SolverPressureToPascals;
        }

        private static Color LerpHueSaturationValue(Color from, Color to, float t)
        {
            Color.RGBToHSV(from, out float fromHue, out float fromSaturation, out float fromValue);
            Color.RGBToHSV(to, out float toHue, out float toSaturation, out float toValue);

            if (fromSaturation < 0.001f)
            {
                fromHue = toHue;
            }
            else if (toSaturation < 0.001f)
            {
                toHue = fromHue;
            }

            float hueDelta = toHue - fromHue;
            if (hueDelta > 0.5f)
            {
                hueDelta -= 1f;
            }
            else if (hueDelta < -0.5f)
            {
                hueDelta += 1f;
            }

            float hue = Mathf.Repeat(fromHue + hueDelta * t, 1f);
            float saturation = Mathf.Lerp(fromSaturation, toSaturation, t);
            float value = Mathf.Lerp(fromValue, toValue, t);
            return Color.HSVToRGB(hue, saturation, value);
        }
    }
}
