using System.Collections.Generic;
using AtmosphereOverhaul.Buildings;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.Pawns
{
        public class AtmosphereApparelExtension : DefModExtension
    {
                public int breathingSupply = -1;
                public int pressureShell = -1;
                public float capacityAirTanks = -1f;
                public float suitPressureHpa = 570f;
                public float targetOxygenHpa = 212.8f;
                public float autoOnMargin = 0.1f;
        public float autoOffMargin = 0.2f;
                public float overpressureHpa = 40f;
                public float consumptionFactor = 2f;
    }

    public enum BreathingSupplyMode
    {
        Auto,
        AlwaysOn,
        Off
    }

    public class CompProperties_BreathingSupply : CompProperties
    {
        public CompProperties_BreathingSupply()
        {
            compClass = typeof(CompBreathingSupply);
        }
    }

        [StaticConstructorOnStartup]
    public class CompBreathingSupply : ThingComp
    {
        public float oxygenM3 = -1f;
        public BreathingSupplyMode mode = BreathingSupplyMode.Auto;
                public bool supplyingNow;

        private static readonly Texture2D IconAuto = ContentFinder<Texture2D>.Get("UI/Gizmos/AO_BreathingAuto", false) ?? BaseContent.BadTex;
        private static readonly Texture2D IconOn = ContentFinder<Texture2D>.Get("UI/Gizmos/AO_BreathingOn", false) ?? BaseContent.BadTex;
        private static readonly Texture2D IconOff = ContentFinder<Texture2D>.Get("UI/Gizmos/AO_BreathingOff", false) ?? BaseContent.BadTex;

        public float CapacityM3 => BreathingGear.CapacityM3(parent.def);
        public float Fraction => CapacityM3 > 0f ? Mathf.Clamp01(oxygenM3 / CapacityM3) : 0f;
        public bool Empty => oxygenM3 <= 0f;
        public bool Breached => PawnProtection.IsBreached(parent as Apparel);

                public bool NeedsRefill => CapacityM3 - oxygenM3 >= 0.5f * BreathingGear.AirTankOxygenM3;

        public Pawn Wearer => (parent as Apparel)?.Wearer;

                public override void PostPostMake()
        {
            base.PostPostMake();
            if (oxygenM3 < 0f) oxygenM3 = CapacityM3;
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref oxygenM3, "oxygenM3", -1f);
            Scribe_Values.Look(ref mode, "mode", BreathingSupplyMode.Auto);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && oxygenM3 < 0f) oxygenM3 = CapacityM3;
        }

                public float HoursLeft(Pawn pawn)
        {
            float rate = BreathingGear.OxygenUseM3PerHour(pawn, parent.def);
            return rate > 0f ? oxygenM3 / rate : float.PositiveInfinity;
        }

        public string LabelRemaining =>
            (oxygenM3 / BreathingGear.AirTankOxygenM3).ToString("0.0") + " / " + (CapacityM3 / BreathingGear.AirTankOxygenM3).ToString("0.#");

        public override IEnumerable<Gizmo> CompGetWornGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetWornGizmosExtra()) yield return g;
            Pawn wearer = Wearer;

            if (Prefs.DevMode && DebugSettings.godMode && wearer != null)
            {
                yield return new Command_Action
                {
                    defaultLabel = "DEV: Empty suit air",
                    defaultDesc = "Empties " + parent.LabelCap + " (" + LabelRemaining + ").",
                    action = () => { oxygenM3 = 0f; supplyingNow = false; }
                };
                yield return new Command_Action
                {
                    defaultLabel = "DEV: Fill suit air (21% O2)",
                    defaultDesc = "Fills " + parent.LabelCap + " with normal air (21% O2) to capacity.",
                    action = () => { oxygenM3 = CapacityM3; }
                };
            }
            if (wearer == null || !wearer.IsColonistPlayerControlled) yield break;
            string hours = HoursLeft(wearer).ToString("0.#");

            yield return new Command_Toggle
            {
                defaultLabel = "AO_BreathingGizmoAuto".Translate(),
                defaultDesc = "AO_BreathingGizmoAutoDesc".Translate(parent.LabelCap, LabelRemaining, hours),
                icon = IconAuto,
                isActive = () => mode == BreathingSupplyMode.Auto,
                toggleAction = () => mode = mode == BreathingSupplyMode.Auto
                    ? (supplyingNow ? BreathingSupplyMode.AlwaysOn : BreathingSupplyMode.Off)
                    : BreathingSupplyMode.Auto
            };

            bool on = mode == BreathingSupplyMode.Auto ? supplyingNow : mode == BreathingSupplyMode.AlwaysOn;
            yield return new Command_Toggle
            {
                defaultLabel = "AO_BreathingGizmoOn".Translate(Fraction.ToStringPercent("F0")),
                defaultDesc = "AO_BreathingGizmoOnDesc".Translate(parent.LabelCap, LabelRemaining, hours),
                icon = on ? IconOn : IconOff,
                isActive = () => mode == BreathingSupplyMode.Auto ? supplyingNow : mode == BreathingSupplyMode.AlwaysOn,
                toggleAction = () =>
                {
                    bool nowOn = mode == BreathingSupplyMode.Auto ? supplyingNow : mode == BreathingSupplyMode.AlwaysOn;
                    mode = nowOn ? BreathingSupplyMode.Off : BreathingSupplyMode.AlwaysOn;
                    supplyingNow = mode == BreathingSupplyMode.AlwaysOn && !Empty && !Breached;
                }
            };
        }

        public override string CompInspectStringExtra()
        {
            string text = "AO_BreathingInspect".Translate(LabelRemaining, ("AO_BreathingMode_" + mode).Translate());
            if (Breached) text += "\n" + "AO_BreathingBreached".Translate();
            return text;
        }
    }

        public static class BreathingGear
    {
        public const float AirTankOxygenM3 = GasTankMath.UnitCubicMetres * 0.21f;
        public const float HumanOxygenM3PerHour = 0.0245f;
        public const float MinRefillOxygenPercent = 15f;

        private static readonly AtmosphereApparelExtension Defaults = new AtmosphereApparelExtension();
        private static ThingDef airTank;
        private static bool airTankResolved;

        public static ThingDef AirTankDef
        {
            get
            {
                if (!airTankResolved)
                {
                    airTank = DefDatabase<ThingDef>.GetNamedSilentFail("AO_AirTank");
                    airTankResolved = true;
                }
                return airTank;
            }
        }

        public static AtmosphereApparelExtension Settings(ThingDef def)
        {
            return def?.GetModExtension<AtmosphereApparelExtension>() ?? Defaults;
        }

        private static bool Rated(ThingDef def)
        {
            return PawnProtection.ApparelAirTightness(def) >= VacuumUtility.ApparelMinResistAvoidDamage;
        }

        private static bool Covers(ThingDef def, BodyPartGroupDef group)
        {
            List<BodyPartGroupDef> groups = def?.apparel?.bodyPartGroups;
            return group != null && groups != null && groups.Contains(group);
        }

        public static bool CoversFullHead(ThingDef def) => Covers(def, BodyPartGroupDefOf.FullHead);

        public static bool IsSupplyDef(ThingDef def)
        {
            if (def?.apparel == null) return false;
            int flag = Settings(def).breathingSupply;
            return flag == 1 || (flag < 0 && Rated(def) && (CoversFullHead(def) || CoversMouth(def)));
        }

        private static BodyPartGroupDef mouthGroup;

        public static bool CoversMouth(ThingDef def)
        {
            if (mouthGroup == null) mouthGroup = DefDatabase<BodyPartGroupDef>.GetNamedSilentFail("Mouth");
            return Covers(def, mouthGroup);
        }

        public static bool IsShellDef(ThingDef def)
        {
            if (def?.apparel == null) return false;
            int flag = Settings(def).pressureShell;
            return flag == 1 || (flag < 0 && Rated(def) && Covers(def, BodyPartGroupDefOf.Torso));
        }

        public static float CapacityM3(ThingDef def)
        {
            float tanks = Settings(def).capacityAirTanks;
            if (tanks <= 0f) tanks = Mathf.Max(1f, Mathf.Round(3f * PawnProtection.ApparelAirTightness(def)));
            return tanks * AirTankOxygenM3;
        }

                public static float OxygenUseM3PerHour(Pawn pawn, ThingDef supplyDef)
        {
            float metabolism = 1f;
            if (pawn != null)
            {
                Need_Food food = pawn.needs?.food;
                metabolism = food != null
                    ? food.FoodFallPerTickAssumingCategory(HungerCategory.Fed, true) / Need_Food.BaseFoodFallPerTick
                    : Mathf.Pow(Mathf.Max(0.05f, pawn.BodySize), 0.75f);
            }
            return HumanOxygenM3PerHour * Mathf.Max(0f, metabolism) * Mathf.Max(0f, Settings(supplyDef).consumptionFactor);
        }

                public static bool SupplyingNow(Pawn pawn)
        {
            if (ignoreOwnFilter) return false;
            CompBreathingSupply supply = WornSupply(pawn);
            return supply != null && supply.supplyingNow && !supply.Empty && !supply.Breached;
        }

                public static CompBreathingSupply WornSupply(Pawn pawn)
        {
            List<Apparel> worn = pawn?.apparel?.WornApparel;
            if (worn == null) return null;
            CompBreathingSupply best = null;
            for (int i = 0; i < worn.Count; i++)
            {
                CompBreathingSupply comp = worn[i].TryGetComp<CompBreathingSupply>();
                if (comp == null) continue;
                if (best == null || (CoversFullHead(worn[i].def) && !CoversFullHead(best.parent.def))) best = comp;
            }
            return best;
        }

        public struct Gear
        {
            public CompBreathingSupply Supply;
            public bool Sealed;
            public float SuitPressureHpa;
        }

        public static Gear GearOf(Pawn pawn)
        {
            Gear gear = default(Gear);
            CompBreathingSupply supply = WornSupply(pawn);
            if (supply == null || supply.Breached) return gear;
            gear.Supply = supply;
            if (!CoversFullHead(supply.parent.def)) return gear;
            List<Apparel> worn = pawn.apparel.WornApparel;
            for (int i = 0; i < worn.Count; i++)
            {
                if (!IsShellDef(worn[i].def) || PawnProtection.IsBreached(worn[i])) continue;
                gear.Sealed = true;
                gear.SuitPressureHpa = Mathf.Max(gear.SuitPressureHpa, Settings(worn[i].def).suitPressureHpa);
            }
            return gear;
        }

                public static bool Decide(Pawn pawn, CompBreathingSupply supply, Gear gear, float airHpa, float airOxygenHpa)
        {
            if (supply == null || supply.Empty || supply.Breached) return false;
            switch (supply.mode)
            {
                case BreathingSupplyMode.Off: return false;
                case BreathingSupplyMode.AlwaysOn: return true;
            }
            AtmosphereApparelExtension s = Settings(supply.parent.def);
            float m = supply.supplyingNow ? s.autoOffMargin : s.autoOnMargin;

            float o2Min = pawn.GetStatValue(AtmospherePawnDefOf.AO_OxygenPressureMin, true, 60);
            float o2Max = pawn.GetStatValue(AtmospherePawnDefOf.AO_OxygenPressureMax, true, 60);
            if (airOxygenHpa < o2Min * (1f + m) || airOxygenHpa > o2Max * (1f - m)) return true;

            if (gear.Sealed && airHpa < gear.SuitPressureHpa)
            {
                float pMin = pawn.GetStatValue(AtmospherePawnDefOf.AO_AirPressureMin, true, 60);
                if (airHpa < pMin * (1f + m)) return true;
                float adapted = PawnAtmosphere.AdaptedPressureHpa(pawn);
                float tolerance = pawn.GetStatValue(AtmospherePawnDefOf.AO_PressureChangeTolerance, true, 60);
                if (adapted > 0f && adapted / Mathf.Max(HediffGiver_AtmosphereTolerance.RatioFloorHpa, airHpa) > tolerance * (1f - m))
                    return true;
            }

            return ToxinsHarmful(pawn);
        }

        [System.ThreadStatic] private static bool ignoreOwnFilter;

        private static bool ToxinsHarmful(Pawn pawn)
        {
            Map map = pawn.MapHeld;
            if (map == null) return false;
            IntVec3 cell = pawn.PositionHeld;
            if (!cell.InBounds(map)) return false;
            ignoreOwnFilter = true;
            try
            {
                if (cell.GasDensity(map, GasType.ToxGas) > 0 && GasUtility.IsAffectedByExposure(pawn)) return true;
                if (HarmfulGasAt(pawn, map, cell)) return true;
                bool toxins = ModsConfig.AnomalyActive && cell.GasDensity(map, GasType.RotStink) > 0
                    && !pawn.RaceProps.isImmuneToInfections && (!pawn.IsMutant || !pawn.mutant.Def.isImmuneToInfections);
                if (!toxins && ModsConfig.BiotechActive)
                {
                    toxins = cell.IsPolluted(map)
                        || (map.gameConditionManager.ConditionIsActive(GameConditionDefOf.ToxicFallout) && !cell.Roofed(map));
                }
                return toxins && pawn.GetStatValue(StatDefOf.ToxicEnvironmentResistance) < 1f;
            }
            finally
            {
                ignoreOwnFilter = false;
            }
        }

        private static List<Gases.AtmosphereGasDef> harmfulGases;

                private static bool HarmfulGasAt(Pawn pawn, Map map, IntVec3 cell)
        {
            if (harmfulGases == null)
                harmfulGases = DefDatabase<Gases.AtmosphereGasDef>.AllDefsListForReading.FindAll(d => d.harmfulDensity > 0f);
            for (int i = 0; i < harmfulGases.Count; i++)
            {
                Gases.AtmosphereGasDef def = harmfulGases[i];
                float density;
                if (!RimWorld.AtmosphereInterface.TryGetGas(map, def, cell, out density) || density < def.harmfulDensity) continue;
                if (def.exposureStat == null || pawn.GetStatValue(def.exposureStat) > 0f) return true;
            }
            return false;
        }

                public static void Effective(Pawn pawn, float airHpa, float airOxygenHpa, out float bodyHpa, out float breathOxygenHpa,
            out bool supplying)
        {
            bodyHpa = airHpa;
            breathOxygenHpa = airOxygenHpa;
            Gear gear = GearOf(pawn);
            supplying = gear.Supply != null && gear.Supply.supplyingNow && !gear.Supply.Empty;
            if (supplying)
            {
                AtmosphereApparelExtension s = Settings(gear.Supply.parent.def);
                if (gear.Sealed) bodyHpa = Mathf.Max(airHpa, gear.SuitPressureHpa);
                float cap = gear.Sealed ? bodyHpa : airHpa + s.overpressureHpa;
                breathOxygenHpa = Mathf.Min(cap, s.targetOxygenHpa);
            }
            if (SupplementalOxygen.Active(pawn)) breathOxygenHpa = Mathf.Max(breathOxygenHpa, SupplementalOxygen.BreathOxygenHpa);
        }

                public static float TankOxygenM3(Thing tank)
        {
            CompGasTank gas = tank?.TryGetComp<CompGasTank>();
            float percent = gas != null ? gas.oxygenPercent : 21f;
            return GasTankMath.UnitCubicMetres * Mathf.Clamp(percent, 0f, 100f) / 100f;
        }

                public static bool UsableTank(Thing tank)
        {
            CompGasTank gas = tank?.TryGetComp<CompGasTank>();
            return gas != null && gas.oxygenPercent >= MinRefillOxygenPercent;
        }

        private static ThingDef oxygenTank;
        private static bool oxygenTankResolved;

        public static ThingDef OxygenTankDef
        {
            get
            {
                if (!oxygenTankResolved)
                {
                    oxygenTank = DefDatabase<ThingDef>.GetNamedSilentFail("AO_OxygenTank");
                    oxygenTankResolved = true;
                }
                return oxygenTank;
            }
        }

                public static int UnitsThatFit(CompBreathingSupply supply, Thing tank, out float added)
        {
            added = 0f;
            if (supply == null || tank == null || !UsableTank(tank)) return 0;
            float perUnit = TankOxygenM3(tank);
            if (perUnit <= 0f) return 0;
            float free = supply.CapacityM3 - supply.oxygenM3;
            int units = 0;
            while (units < tank.stackCount
                   && free - added >= 0.5f * (units == 0 ? Mathf.Min(perUnit, supply.CapacityM3) : perUnit))
            {
                units++;
                added += perUnit;
            }
            return units;
        }

                public static bool CanRefillFrom(CompBreathingSupply supply, Thing tank) { return UnitsThatFit(supply, tank, out _) > 0; }

        public static int RefillFrom(CompBreathingSupply supply, Thing tank)
        {
            int units = UnitsThatFit(supply, tank, out float added);
            supply.oxygenM3 = Mathf.Min(supply.CapacityM3, supply.oxygenM3 + added);
            if (units >= tank.stackCount) tank.Destroy();
            else tank.SplitOff(units).Destroy();
            return units;
        }

                public static Thing FindTank(Pawn pawn, CompBreathingSupply supply)
        {
            if (pawn?.Map == null) return null;
            Thing tank = FindTankOf(pawn, supply, AirTankDef);
            return tank ?? FindTankOf(pawn, supply, OxygenTankDef);
        }

        private static Thing FindTankOf(Pawn pawn, CompBreathingSupply supply, ThingDef def)
        {
            if (def == null) return null;
            return GenClosest.ClosestThingReachable(pawn.Position, pawn.Map, ThingRequest.ForDef(def),
                PathEndMode.ClosestTouch, TraverseParms.For(pawn), 9999f,
                t => CanRefillFrom(supply, t) && !t.IsForbidden(pawn) && pawn.CanReserve(t, 1, 1));
        }
    }

        [StaticConstructorOnStartup]
    public static class BreathingGearDefInjector
    {
        static BreathingGearDefInjector()
        {
            List<ThingDef> defs = DefDatabase<ThingDef>.AllDefsListForReading;
            for (int i = 0; i < defs.Count; i++)
            {
                ThingDef def = defs[i];
                if (!def.IsApparel || !BreathingGear.IsSupplyDef(def) || def.HasComp(typeof(CompBreathingSupply))) continue;
                if (def.comps == null) def.comps = new List<CompProperties>();
                def.comps.Add(new CompProperties_BreathingSupply());
            }
            ThingDef mask = DefDatabase<ThingDef>.GetNamedSilentFail("AO_OxygenMask");
            if (mask != null)
                Log.Message("[AtmosphereOverhaul] Oxygen mask: extension " + (mask.GetModExtension<AtmosphereApparelExtension>() != null ? "found" : "MISSING")
                    + ", supply flag " + BreathingGear.Settings(mask).breathingSupply + ", supply " + BreathingGear.IsSupplyDef(mask)
                    + ", supply comp " + mask.HasComp(typeof(CompBreathingSupply)) + ", comps " + (mask.comps?.Count ?? 0));
        }
    }
}

namespace AtmosphereOverhaul.Patches
{
    using System.Collections.Generic;
    using AtmosphereOverhaul.Pawns;
    using HarmonyLib;
    using Verse;

        [HarmonyPatch(typeof(GenRecipe), nameof(GenRecipe.MakeRecipeProducts))]
    internal static class GenRecipe_MakeRecipeProducts_EmptyGasPatch
    {
        public static IEnumerable<Thing> Postfix(IEnumerable<Thing> __result)
        {
            foreach (Thing thing in __result)
            {
                Thing inner = thing is MinifiedThing minified ? minified.InnerThing : thing;
                CompBreathingSupply supply = inner != null ? inner.TryGetComp<CompBreathingSupply>() : null;
                if (supply != null) supply.oxygenM3 = 0f;
                yield return thing;
            }
        }
    }
}
