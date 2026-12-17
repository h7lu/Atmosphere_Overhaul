using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.RimWorld.Global;
using AtmosphereOverhaul.Simulation;
using LudeonTK;
using RimWorld;
using System.Collections.Generic;
using RimWorld.Planet;
using Verse;

namespace AtmosphereOverhaul.Debugging
{
    public static class AtmosphereDebugActions
    {
        private const string Category = "Atmosphere Overhaul";

        [DebugAction(Category, "Local: spawn natural tornado here", actionType = DebugActionType.ToolMap,
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void SpawnTornadoHere()
        {
            IntVec3 cell = UI.MouseCell();
            if (cell.InBounds(Find.CurrentMap)) TornadoGenesis.Spawn(Find.CurrentMap, cell, true);
        }

#if RW17
        // Disposable isolated maps only. No global solver or settings change.
        [DebugAction(Category, "Isolated recovery (disposable save) - general ducts", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void RequestGeneralRecovery() =>
            CurrentComponent()?.RequestMapRecovery(AffineCycleAdmission.MapKind.GeneralDuct);

        [DebugAction(Category, "Isolated recovery (disposable save) - stopped fan", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void RequestStoppedRecovery() =>
            CurrentComponent()?.RequestMapRecovery(AffineCycleAdmission.MapKind.StoppedFan);

        [DebugAction(Category, "Isolated recovery (disposable save) - staged fan", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void RequestStagedRecovery() =>
            CurrentComponent()?.RequestMapRecovery(AffineCycleAdmission.MapKind.StagedFan);

        [DebugAction(Category, "Isolated recovery - select closable floor grille", actionType = DebugActionType.ToolMap,
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void RequestEndpointRecovery()
        {
            var cell = UI.MouseCell();
            var map = Find.CurrentMap;
            if (!cell.InBounds(map)) return;
            int? id = null;
            foreach (var thing in cell.GetThingList(map))
            {
                if (!thing.Spawned || thing.TryGetComp<Buildings.CompVentGrille>()?.Props.floor != true) continue;
                if (id.HasValue) { Log.Warning("[AtmosphereOverhaul] Select a single floor grille."); return; }
                id = thing.thingIDNumber;
            }
            if (id.HasValue) CurrentComponent()?.RequestMapRecovery(AffineCycleAdmission.MapKind.EndpointFan, id);
            else Log.Warning("[AtmosphereOverhaul] No floor grille here.");
        }
#endif

        [DebugAction(Category, "Local: reset compressible stored pressure", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void ResetCompressiblePressure()
        {
            AtmosphereMapComponent component = CurrentComponent();
            if (component == null || component.Engine == null) return;
            component.Engine.ResetStoredPressure();
            Log.Message("[AtmosphereOverhaul] Compressible stored pressure cleared (all cells back to ambient).");
        }

        [DebugAction(Category, "Local: seed sealed rooms from vanilla vacuum", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void SeedSealedRoomsFromVanillaVacuum()
        {
            Map map = Find.CurrentMap;
            AtmosphereMapComponent c = map != null ? map.GetComponent<AtmosphereMapComponent>() : null;
            if (c == null) return;
            int n = c.SeedSealedRoomsFromVanilla();
            Log.Message("[AtmosphereOverhaul] Seeded " + n + " sealed-room cells from vanilla vacuum (vacuum maps only).");
        }

        [DebugAction(Category, "Global: collapse sea ice under player colony",
            actionType = DebugActionType.Action,
            allowedGameStates = AllowedGameStates.Playing)]
        private static void CollapseSeaIceUnderPlayerColony()
        {
            GlobalAtmosphereWorldComponent component = GlobalAtmosphereWorldComponent.Current;
            List<WorldObject> targets = GlobalAtmosphereWorldComponent.PlayerObjectsOnSeaIce();
            if (component == null || targets.Count == 0)
            {
                Messages.Message("No player colony, camp or caravan sits on a sea-ice tile.", MessageTypeDefOf.RejectInput, false);
                return;
            }
            List<FloatMenuOption> options = new List<FloatMenuOption>();
            foreach (WorldObject target in targets)
            {
                WorldObject chosen = target;
                options.Add(new FloatMenuOption(chosen.LabelCap + " (tile " + chosen.Tile.tileId + ")",
                    delegate { component.DebugCollapseSeaIce(chosen); }));
            }
            Find.WindowStack.Add(new FloatMenu(options));
        }

        [DebugAction(Category, "Global: seed tropical cyclone",
            actionType = DebugActionType.ToolWorld,
            allowedGameStates = AllowedGameStates.PlayingOnWorld)]
        private static void SeedTropicalCyclone()
        {
            GlobalAtmosphereWorldComponent component = GlobalAtmosphereWorldComponent.Current;
            PlanetTile tile = GenWorld.MouseTile();
            if (component == null || !tile.Valid)
            {
                Messages.Message("Click a world tile to seed a tropical cyclone.", MessageTypeDefOf.RejectInput, false);
                return;
            }
            int tileId = tile.tileId;
            var options = new List<FloatMenuOption>();
            foreach (var (label, wind) in new[] { ("Tropical storm (25 m/s)", 25f), ("Category 1 (35 m/s)", 35f), ("Category 3 (52 m/s)", 52f), ("Category 5 (72 m/s)", 72f) })
            {
                float chosen = wind;
                options.Add(new FloatMenuOption(label, delegate
                {
                    bool ok = component.DebugSeedTropicalCyclone(tileId, chosen, true, out string message);
                    Messages.Message(message, ok ? MessageTypeDefOf.NeutralEvent : MessageTypeDefOf.RejectInput, false);
                    Log.Message("[AtmosphereOverhaul] " + message);
                }));
            }
            Find.WindowStack.Add(new FloatMenu(options));
        }

        [DebugAction(Category, "Global: seed tropical cyclone (auto site)",
            actionType = DebugActionType.Action,
            allowedGameStates = AllowedGameStates.PlayingOnWorld)]
        private static void SeedTropicalCycloneAuto()
        {
            GlobalAtmosphereWorldComponent component = GlobalAtmosphereWorldComponent.Current;
            if (component == null) return;
            var options = new List<FloatMenuOption>();
            foreach (var (label, wind) in new[] { ("Tropical storm (25 m/s)", 25f), ("Category 1 (35 m/s)", 35f), ("Category 3 (52 m/s)", 52f), ("Category 5 (72 m/s)", 72f) })
            {
                float chosen = wind;
                options.Add(new FloatMenuOption(label, delegate
                {
                    if (!component.DebugChooseCycloneSite(out int tileId, out string report))
                    {
                        Messages.Message(report, MessageTypeDefOf.RejectInput, false);
                        return;
                    }
                    bool ok = component.DebugSeedTropicalCyclone(tileId, chosen, true, out string message);
                    Messages.Message(message + " (" + report + ")", ok ? MessageTypeDefOf.NeutralEvent : MessageTypeDefOf.RejectInput, false);
                    Log.Message("[AtmosphereOverhaul] " + message + " Auto " + report + ".");
                    if (ok && Find.WorldGrid?.Surface != null)
                        CameraJumper.TryJump(new GlobalTargetInfo(Find.WorldGrid.Surface.PlanetTileForID(tileId)));
                }));
            }
            Find.WindowStack.Add(new FloatMenu(options));
        }

        [DebugAction(Category, "Global: list climate devices",
            allowedGameStates = AllowedGameStates.Playing)]
        private static void ListClimateDevices()
        {
            GlobalAtmosphereWorldComponent component = GlobalAtmosphereWorldComponent.Current;
            if (component == null) return;
            string text = "Display frame tick " + AtmosphereOverhaul.Simulation.Global.GlobalClimateConstants.FrameStartTick(Find.TickManager.TicksGame) + "\n" + component.DescribeClimateDevices();
            Log.Message("[AtmosphereOverhaul] Climate devices:\n" + text);
            Find.WindowStack.Add(new Dialog_MessageBox(text));
        }

        [DebugAction(Category, "Rebuild local obstacle mask")]
        private static void RebuildObstacleMask()
        {
            AtmosphereMapComponent component = CurrentComponent();
            if (component == null)
            {
                return;
            }

            component.RebuildObstacleMask();
            Log.Message("[AtmosphereOverhaul] Rebuilt local atmosphere obstacle mask.");
        }

        [DebugAction(Category, "Clear local flow")]
        private static void ClearLocalFlow()
        {
            AtmosphereMapComponent component = CurrentComponent();
            if (component == null)
            {
                return;
            }

            component.ClearFlow();
            Log.Message("[AtmosphereOverhaul] Cleared local velocity and pressure fields.");
        }

        [DebugAction(Category, "Add water mist at mouse")]
        private static void AddWaterMistAtMouse()
        {
            Map map = Find.CurrentMap;
            AtmosphereMapComponent component = CurrentComponent();
            if (map == null || component == null)
            {
                return;
            }

            IntVec3 cell = UI.MouseCell();
            if (!cell.InBounds(map))
            {
                Log.Warning("[AtmosphereOverhaul] Mouse cell is outside the current map.");
                return;
            }

            List<FloatMenuOption> options = new List<FloatMenuOption>();
            float[] amounts = { 100f, 500f, 1000f, 25000f };
            for (int i = 0; i < amounts.Length; i++)
            {
                float amount = amounts[i];
                options.Add(new FloatMenuOption("Add " + amount.ToString("0.#") + " mist", delegate
                {
                    component.AddAtmosphereGas(cell, AtmosphereGasType.WaterMist, amount);
                    Log.Message("[AtmosphereOverhaul] Added " + amount.ToString("0.#") + " water mist at " + cell + ".");
                }));
            }

            Find.WindowStack.Add(new FloatMenu(options));
        }

        [DebugAction(Category, "Fill map with blind smoke %")]
        private static void FillMapWithBlindSmokePercentage()
        {
            AtmosphereMapComponent component = CurrentComponent();
            if (component == null)
            {
                return;
            }

            ShowFillMapAtmosphereGasPercentageMenu(component, AtmosphereGasType.BlindSmoke, "blind smoke");
        }

        [DebugAction(Category, "Fill map with water mist %")]
        private static void FillMapWithWaterMistPercentage()
        {
            AtmosphereMapComponent component = CurrentComponent();
            if (component == null)
            {
                return;
            }

            ShowFillMapAtmosphereGasPercentageMenu(component, AtmosphereGasType.WaterMist, "water mist");
        }

        [DebugAction(Category, "Add atmosphere gas at mouse")]
        private static void AddAtmosphereGasAtMouse()
        {
            Map map = Find.CurrentMap;
            AtmosphereMapComponent component = CurrentComponent();
            if (map == null || component == null)
            {
                return;
            }

            IntVec3 cell = UI.MouseCell();
            if (!cell.InBounds(map))
            {

                return;
            }

            List<FloatMenuOption> gasOptions = new List<FloatMenuOption>();
            AddGasOption(gasOptions, component, cell, AtmosphereGasType.BlindSmoke, "Blind smoke", 255f);
            AddGasOption(gasOptions, component, cell, AtmosphereGasType.ToxGas, "Tox gas", 255f);
            AddGasOption(gasOptions, component, cell, AtmosphereGasType.RotStink, "Rot stink", 255f);
            AddGasOption(gasOptions, component, cell, AtmosphereGasType.DeadlifeDust, "Deadlife dust", 255f);
            AddGasOption(gasOptions, component, cell, AtmosphereGasType.WaterMist, "Water mist", 100f);
            Find.WindowStack.Add(new FloatMenu(gasOptions));
        }

        private static AtmosphereMapComponent CurrentComponent()
        {
            Map map = Find.CurrentMap;
            if (map == null)
            {
                Log.Warning("[AtmosphereOverhaul] No current map is available.");
                return null;
            }

            AtmosphereMapComponent component = map.GetComponent<AtmosphereMapComponent>();
            if (component == null)
            {
                Log.Warning("[AtmosphereOverhaul] AtmosphereMapComponent is not attached to the current map.");
            }

            return component;
        }

        private static void AddGasOption(List<FloatMenuOption> options, AtmosphereMapComponent component, IntVec3 cell, AtmosphereGasType gasType, string label, float amount)
        {
            options.Add(new FloatMenuOption(label, delegate
            {
                component.AddAtmosphereGas(cell, gasType, amount);
                Log.Message("[AtmosphereOverhaul] Added " + label.ToLowerInvariant() + " at " + cell + ".");
            }));
        }

        private static void ShowFillMapAtmosphereGasPercentageMenu(AtmosphereMapComponent component, AtmosphereGasType gasType, string label)
        {
            List<FloatMenuOption> options = new List<FloatMenuOption>();
            float[] percentages = { 0f, 5f, 10f, 20f, 35f, 50f, 75f, 100f };
            for (int i = 0; i < percentages.Length; i++)
            {
                float percent = percentages[i];
                options.Add(new FloatMenuOption(percent.ToString("0.#") + "%", delegate
                {
                    component.FillMapAtmosphereGasPercentage(gasType, percent / 100f);
                    Log.Message("[AtmosphereOverhaul] Filled current map with " + percent.ToString("0.#") + "% " + label + " density.");
                }));
            }

            Find.WindowStack.Add(new FloatMenu(options));
        }
    }
}
