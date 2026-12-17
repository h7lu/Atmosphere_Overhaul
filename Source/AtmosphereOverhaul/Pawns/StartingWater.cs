using System.Collections.Generic;
using AtmosphereOverhaul.Buildings;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Pawns
{
        public class ScenPart_StartingWater : ScenPart
    {
        public int unitsPerColonist = 60;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref unitsPerColonist, "unitsPerColonist", 60);
        }

        public override string Summary(Scenario scen)
        {
            return ScenSummaryList.SummaryWithList(scen, ScenPart_StartingThing_Defined.PlayerStartWithTag,
                ScenPart_StartingThing_Defined.PlayerStartWithIntro);
        }

        public override IEnumerable<string> GetSummaryListEntries(string tag)
        {
            if (tag == ScenPart_StartingThing_Defined.PlayerStartWithTag && HydrationUtility.Enabled)
                yield return "AO_StartingWaterSummary".Translate(unitsPerColonist).Resolve();
        }

        public override IEnumerable<Thing> PlayerStartingThings()
        {
            ThingDef water = AO_WaterDefOf.AO_Water;
            if (water == null || !HydrationUtility.Enabled) yield break;
            int colonists = Find.GameInitData != null ? Mathf.Max(1, Find.GameInitData.startingPawnCount) : 1;
            int left = unitsPerColonist * colonists;
            while (left > 0)
            {
                Thing stack = ThingMaker.MakeThing(water);
                stack.stackCount = Mathf.Min(left, water.stackLimit);
                left -= stack.stackCount;
                yield return stack;
            }
        }

        public override void DoEditInterface(Listing_ScenEdit listing)
        {
            Rect rect = listing.GetScenPartRect(this, ScenPart.RowHeight);
            string buffer = unitsPerColonist.ToString();
            Widgets.TextFieldNumeric(rect, ref unitsPerColonist, ref buffer, 0f, 1000f);
        }
    }
}
