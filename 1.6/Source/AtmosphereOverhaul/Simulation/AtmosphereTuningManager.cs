using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Xml.Linq;
using AtmosphereOverhaul.Simulation.Global;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Simulation
{
	public static class AtmosphereTuningManager
	{
#if RW17
		private const string TuningRelativePath = "1.7/Defs/AtmosphereTuning.xml";
#else
		private const string TuningRelativePath = "1.6/Defs/AtmosphereTuning.xml";
#endif
		private const int HotReloadCheckIntervalTicks = 60;

		private static readonly object SyncRoot = new object();
		private static ModContentPack contentPack;
		private static string tuningPath;
		private static bool defLoaded;
		private static DateTime lastWriteTimeUtc = DateTime.MinValue;
		private static int baseIntervalTicks = LocalAtmosphereSettings.DefaultSimulationIntervalTicks;
		private static LocalAtmosphereSettings baseSettings = LocalAtmosphereSettings.Default.Clone();
		private static LocalAtmosphereSettings scaledSettings = LocalAtmosphereSettings.Default.Clone();
		private static int scaledInterval = LocalAtmosphereSettings.DefaultSimulationIntervalTicks;
		private static readonly Dictionary<int, LocalAtmosphereSettings> scaledSettingsByInterval =
			new Dictionary<int, LocalAtmosphereSettings>();

		public static void Initialize(ModContentPack content)
		{
			lock (SyncRoot)
			{
				contentPack = content;
				tuningPath = contentPack != null ? Path.Combine(contentPack.RootDir, TuningRelativePath.Replace('/', Path.DirectorySeparatorChar)) : null;
				defLoaded = false;
				LoadIfChanged(force: true);
			}
		}

		public static void LoadFromDefDatabase()
		{
			lock (SyncRoot)
			{
				TryLoadFromDefDatabaseUnsafe();
			}
		}

		private static bool TryLoadFromDefDatabaseUnsafe()
		{
			AtmosphereTuningDef def = DefDatabase<AtmosphereTuningDef>.GetNamedSilentFail("AtmosphereTuning");
			if (def == null)
			{
				return false;
			}

			LocalAtmosphereSettings loaded = LocalAtmosphereSettings.Default.Clone();
			int loadedBaseIntervalTicks = Mathf.Max(1, def.baseIntervalTicks);
			Type settingsType = typeof(LocalAtmosphereSettings);
			FieldInfo[] fields = typeof(AtmosphereTuningDef).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
			for (int i = 0; i < fields.Length; i++)
			{
				FieldInfo field = fields[i];
				if (field.Name == "baseIntervalTicks")
				{
					continue;
				}

				PropertyInfo property = settingsType.GetProperty(field.Name, BindingFlags.Instance | BindingFlags.Public);
				if (property == null || !property.CanWrite || !property.PropertyType.IsAssignableFrom(field.FieldType))
				{
					continue;
				}

				property.SetValue(loaded, field.GetValue(def), null);
			}

			ValidatePatchSettings(loaded);
			baseIntervalTicks = loadedBaseIntervalTicks;
			baseSettings = loaded;
			lastWriteTimeUtc = !string.IsNullOrEmpty(tuningPath) && File.Exists(tuningPath)
				? File.GetLastWriteTimeUtc(tuningPath)
				: DateTime.MinValue;
			scaledSettings = null;
			scaledSettingsByInterval.Clear();
			defLoaded = true;
			return true;
		}

		public static void ApplyScaledSettings(LocalAtmosphereSettings target, int intervalTicks)
		{
			ApplyScaledSettings(target, intervalTicks, checkXml: true);
		}

		public static void ApplyScaledSettings(LocalAtmosphereSettings target, int intervalTicks, int currentTick)
		{
			ApplyScaledSettings(target, intervalTicks, currentTick <= 0 || currentTick % HotReloadCheckIntervalTicks == 0);
		}

				public static LocalAtmosphereSettings GetSettingsForInterval(int intervalTicks, int currentTick)
		{
			lock (SyncRoot)
			{
				if (currentTick <= 0 || currentTick % HotReloadCheckIntervalTicks == 0)
				{
					LoadIfChanged(force: false);
				}

				int interval = AtmosphereOverhaulSettings.ClampToAllowed(intervalTicks);
				return GetOrCreateScaledSettingsUnsafe(interval).Clone();
			}
		}

				public static LocalAtmosphereSettings GetSettingsForExactTail(int intervalTicks, int currentTick)
		{
			lock (SyncRoot)
			{
				if (currentTick <= 0 || currentTick % HotReloadCheckIntervalTicks == 0)
				{
					LoadIfChanged(force: false);
				}

				int interval = Mathf.Max(1, intervalTicks);
				return GetOrCreateScaledSettingsUnsafe(interval, exactTail: true).Clone();
			}
		}

		private static LocalAtmosphereSettings GetOrCreateScaledSettingsUnsafe(int intervalTicks, bool exactTail = false)
		{

			int key = exactTail ? -intervalTicks : intervalTicks;
			LocalAtmosphereSettings cached;
			if (!scaledSettingsByInterval.TryGetValue(key, out cached))
			{
				cached = ScaleForInterval(baseSettings, baseIntervalTicks, intervalTicks, exactTail);
				scaledSettingsByInterval[key] = cached;
			}
			return cached;
		}

		private static void ApplyScaledSettings(LocalAtmosphereSettings target, int intervalTicks, bool checkXml)
		{
			if (target == null)
			{
				return;
			}

			lock (SyncRoot)
			{
				if (checkXml)
				{
					LoadIfChanged(force: false);
				}

				int clampedInterval = AtmosphereOverhaulSettings.ClampToAllowed(intervalTicks);
				if (scaledSettings == null || scaledInterval != clampedInterval)
				{
					scaledSettings = GetOrCreateScaledSettingsUnsafe(clampedInterval);
					scaledInterval = clampedInterval;
				}

				target.CopyFrom(scaledSettings);
			}
		}

		private static void LoadIfChanged(bool force)
		{
			if (!force && !defLoaded && TryLoadFromDefDatabaseUnsafe())
			{
				return;
			}

			if (string.IsNullOrEmpty(tuningPath))
			{
				return;
			}

			DateTime writeTime = File.Exists(tuningPath) ? File.GetLastWriteTimeUtc(tuningPath) : DateTime.MinValue;
			if (!force && writeTime == lastWriteTimeUtc)
			{
				return;
			}

			LocalAtmosphereSettings loaded = LocalAtmosphereSettings.Default.Clone();
			int loadedBaseIntervalTicks = LocalAtmosphereSettings.DefaultSimulationIntervalTicks;
			if (File.Exists(tuningPath))
			{
				try
				{
					XDocument document = XDocument.Load(tuningPath);
					XElement tuningElement = FindTuningElement(document.Root);
					if (tuningElement != null)
					{
						loadedBaseIntervalTicks = ReadBaseIntervalTicks(tuningElement, loadedBaseIntervalTicks);
						ReadSettingsElement(tuningElement, loaded);
					}
				}
				catch (Exception ex)
				{
					Log.Warning("[AtmosphereOverhaul] Failed to load atmosphere tuning XML. Using built-in defaults. " + ex.Message);
					loaded = LocalAtmosphereSettings.Default.Clone();
					loadedBaseIntervalTicks = LocalAtmosphereSettings.DefaultSimulationIntervalTicks;
				}
			}
			else if (force)
			{
				Log.Warning("[AtmosphereOverhaul] Atmosphere tuning XML not found at " + tuningPath + ". Using built-in defaults.");
			}

			ValidatePatchSettings(loaded);
			baseIntervalTicks = Mathf.Max(1, loadedBaseIntervalTicks);
			baseSettings = loaded;
			lastWriteTimeUtc = writeTime;
			scaledSettings = null;
			scaledSettingsByInterval.Clear();
		}

		private static void ValidatePatchSettings(LocalAtmosphereSettings loaded)
		{
			loaded.AmbientWindNudgeFraction = Mathf.Clamp01(loaded.AmbientWindNudgeFraction);
			if (loaded.PatchSubstepTicks != 3 && loaded.PatchSubstepTicks != 6 && loaded.PatchSubstepTicks != 12)
			{
				Log.Warning("[AtmosphereOverhaul] PatchSubstepTicks must be 3, 6, or 12; using 6 instead of " + loaded.PatchSubstepTicks + ".");
				loaded.PatchSubstepTicks = LocalAtmosphereSettings.DefaultPatchSubstepTicks;
			}
			loaded.PatchActivationIntervalTicks = Mathf.Max(1, loaded.PatchActivationIntervalTicks);
			loaded.PatchSeedFootprintSize = Mathf.Max(1, loaded.PatchSeedFootprintSize);
			loaded.PatchCouplingWidth = Mathf.Max(1, loaded.PatchCouplingWidth);
			loaded.PatchStencilHaloWidth = Mathf.Max(1, loaded.PatchStencilHaloWidth);
			loaded.PatchRetirementCoarseCycles = Mathf.Max(1, loaded.PatchRetirementCoarseCycles);
			loaded.PatchGlobalFallbackFraction = Mathf.Clamp(loaded.PatchGlobalFallbackFraction, 0.05f, 1f);
			loaded.PatchCflLimitCells = Mathf.Max(0.1f, loaded.PatchCflLimitCells);
			loaded.PatchSafeDivergence = Mathf.Max(0.001f, loaded.PatchSafeDivergence);
			loaded.PatchSafeTemperatureStep = Mathf.Max(0.001f, loaded.PatchSafeTemperatureStep);
			loaded.PatchSafeVelocityImpulse = Mathf.Max(0.001f, loaded.PatchSafeVelocityImpulse);
			loaded.PatchScalarBoundaryRelaxation = Mathf.Clamp01(loaded.PatchScalarBoundaryRelaxation);
		}

		private static XElement FindTuningElement(XElement root)
		{
			if (root == null)
			{
				return null;
			}

			if (IsTuningElement(root))
			{
				return root;
			}

			if (root.Name.LocalName == "Defs")
			{
				foreach (XElement child in root.Elements())
				{
					if (IsTuningElement(child))
					{
						return child;
					}
				}
			}

			return null;
		}

		private static bool IsTuningElement(XElement element)
		{
			if (element == null)
			{
				return false;
			}

			if (element.Name.LocalName == "AtmosphereTuningDef")
			{
				return true;
			}

			XAttribute classAttribute = element.Attribute("Class");
			if (classAttribute == null)
			{
				return false;
			}

			string className = classAttribute.Value;
			return className == "AtmosphereOverhaul.Simulation.AtmosphereTuningDef" || className.EndsWith(".AtmosphereTuningDef", StringComparison.Ordinal);
		}

		private static int ReadBaseIntervalTicks(XElement tuningElement, int defaultValue)
		{
			XElement intervalElement = tuningElement.Element("baseIntervalTicks");
			if (intervalElement == null)
			{
				return defaultValue;
			}

			int parsedValue;
			if (!int.TryParse(intervalElement.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedValue))
			{
				return defaultValue;
			}

			return Mathf.Max(1, parsedValue);
		}

		private static void ReadSettingsElement(XElement settingsElement, LocalAtmosphereSettings target)
		{
			ReadSettingsElement(settingsElement, target, typeof(LocalAtmosphereSettings));
		}

		private static void ReadSettingsElement(XElement settingsElement, object target, Type settingsType)
		{
			PropertyInfo[] properties = settingsType.GetProperties(BindingFlags.Instance | BindingFlags.Public);
			for (int i = 0; i < properties.Length; i++)
			{
				PropertyInfo property = properties[i];
				if (!property.CanWrite)
				{
					continue;
				}

				XElement element = settingsElement.Element(property.Name);
				if (element == null)
				{
					continue;
				}

				string value = element.Value;
				try
				{
					if (property.PropertyType == typeof(float))
					{
						property.SetValue(target, float.Parse(value, CultureInfo.InvariantCulture), null);
					}
					else if (property.PropertyType == typeof(int))
					{
						property.SetValue(target, int.Parse(value, CultureInfo.InvariantCulture), null);
					}
					else if (property.PropertyType.IsEnum)
					{
						property.SetValue(target, Enum.Parse(property.PropertyType, value, true), null);
					}
					else if (property.PropertyType == typeof(string))
					{
						property.SetValue(target, value, null);
					}
				}
				catch (Exception ex)
				{
					Log.Warning("[AtmosphereOverhaul] Invalid tuning value for " + property.Name + ": " + value + ". " + ex.Message);
				}
			}
		}

		private static LocalAtmosphereSettings ScaleForInterval(LocalAtmosphereSettings source, int sourceIntervalTicks, int intervalTicks, bool exactTail = false)
		{
			LocalAtmosphereSettings result = source.Clone();
			float minimumRatio = exactTail ? (1f / Mathf.Max(1, sourceIntervalTicks)) : 0.1f;
			float ratio = Mathf.Max(minimumRatio, intervalTicks / (float)Mathf.Max(1, sourceIntervalTicks));

			result.TimeStep = source.TimeStep * ratio;

			if (result.CompressiblePressure > 0f) result.EnableTemporalPatches = 0f;

			result.PressureIterations = Mathf.Max(4, Mathf.RoundToInt(source.PressureIterations * ratio));

			if (result.CompressibleSolver >= 0.5f)
				result.PressureIterations = Mathf.Max(4, Mathf.RoundToInt(source.PressureIterations * (ratio <= 0.45f ? 1.5f : 1f)));

			result.VelocityDiffusion = ScaleProbability(source.VelocityDiffusion, ratio);
			result.VelocityDamping = ScaleProbability(source.VelocityDamping, ratio);
			result.AmbientWindNudgeFraction = ScaleProbability(source.AmbientWindNudgeFraction, ratio);
			result.TemperatureDiffusion = ScaleProbability(source.TemperatureDiffusion, ratio);
			result.MoistureDiffusion = ScaleProbability(source.MoistureDiffusion, ratio);
			result.GasDiffusion = ScaleProbability(source.GasDiffusion, ratio);
			result.OutdoorOxygenRelaxation = ScaleProbability(source.OutdoorOxygenRelaxation, ratio);
			result.OutdoorHumidityRelaxation = ScaleProbability(source.OutdoorHumidityRelaxation, ratio);
			result.EvaporationRate = ScaleEulerRate(source.EvaporationRate, ratio);
			result.MistEvaporationRate = ScaleEulerRate(source.MistEvaporationRate, ratio);
			result.CondensationRate = ScaleEulerRate(source.CondensationRate, ratio);
			result.OutdoorMistDissipation = ScaleEulerRate(source.OutdoorMistDissipation, ratio);
			result.BoundaryPressureRelaxation = ScaleProbability(source.BoundaryPressureRelaxation, ratio);
			result.BoundaryVelocityRelaxation = ScaleProbability(source.BoundaryVelocityRelaxation, ratio);
			result.OutdoorTemperatureRelaxation = ScaleProbability(source.OutdoorTemperatureRelaxation, ratio);
			result.ExplosionPressureResidueDiffusion = ScaleProbability(source.ExplosionPressureResidueDiffusion, ratio);
			result.ExplosionPressureResidueDamping = ScaleProbability(source.ExplosionPressureResidueDamping, ratio);
			result.ExplosionUnroofedResidueDecay = ScaleProbability(source.ExplosionUnroofedResidueDecay, ratio);
			result.PatchScalarBoundaryRelaxation = ScaleProbability(source.PatchScalarBoundaryRelaxation, ratio);

			float sourceScale = SinkProportionalSourceScale(source.BoundaryPressureRelaxation, ratio);
			result.ConfinedThermalPressureGain = source.ConfinedThermalPressureGain * sourceScale;
			result.UnroofedThermalPressureLoss = source.UnroofedThermalPressureLoss * sourceScale;
			result.MaxLatentHeatTemperatureDeltaCelsius = source.MaxLatentHeatTemperatureDeltaCelsius * ratio;

			return result;
		}

		private static float SinkProportionalSourceScale(float baseBoundarySinkRate, float ratio)
		{
			if (baseBoundarySinkRate <= 0f || baseBoundarySinkRate >= 1f)
			{
				return ratio;
			}

			if (ratio <= 0f)
			{
				return 0f;
			}

			float scaledSink = 1f - Mathf.Pow(1f - baseBoundarySinkRate, ratio);
			return scaledSink / baseBoundarySinkRate;
		}

		private static float ScaleProbability(float baseRate, float ratio)
		{
			if (baseRate <= 0f)
			{
				return 0f;
			}

			if (baseRate >= 1f)
			{
				return 1f;
			}

			return 1f - Mathf.Pow(1f - baseRate, ratio);
		}

		private static float ScaleEulerRate(float baseRate, float ratio)
		{
			if (ratio <= 0f)
			{
				return baseRate;
			}

			return ScaleProbability(baseRate, ratio) / ratio;
		}
	}

	[StaticConstructorOnStartup]
	internal static class AtmosphereTuningStartup
	{
		static AtmosphereTuningStartup()
		{
			AtmosphereTuningManager.LoadFromDefDatabase();
		}
	}
}
