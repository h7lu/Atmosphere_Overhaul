using DubsBadHygiene;
using Verse;

namespace AtmosphereOverhaul.DBH
{
        public sealed class CompWaterQuality : CompContamination
    {
        public override void Initialize(CompProperties props)
        {
            base.Initialize(props);
            level = ContaminationLevel.Untreated;
        }

        public override void PostExposeData()
        {
            Scribe_Values.Look(ref level, "aoWaterQuality", ContaminationLevel.Untreated);
        }

        public override void PreAbsorbStack(Thing otherStack, int count)
        {
            base.PreAbsorbStack(otherStack, count);
            CompContamination other = otherStack.TryGetComp<CompContamination>();
            level = DbhCompat.Worse(level, other != null ? other.level : ContaminationLevel.Untreated);
        }

        public override void PostSplitOff(Thing piece)
        {
            base.PostSplitOff(piece);
            CompContamination other = piece.TryGetComp<CompContamination>();
            if (other != null) other.level = level;
        }

        public override string CompInspectStringExtra()
        {
            return "AO_DBH_WaterQuality".Translate(DbhWaterQuality.Label(level));
        }
    }

    public static class DbhWaterQuality
    {

        internal static Thing lastDrawSource;
        internal static ContaminationLevel lastDrawQuality = ContaminationLevel.Untreated;

        public static ContaminationLevel Of(Thing water)
        {
            CompContamination c = water != null ? water.TryGetComp<CompContamination>() : null;
            return c != null ? c.level : ContaminationLevel.Untreated;
        }

        public static void Set(Thing water, ContaminationLevel level)
        {
            CompContamination c = water != null ? water.TryGetComp<CompContamination>() : null;
            if (c != null) c.level = level;
        }

        public static string Label(ContaminationLevel level)
        {
            switch (level)
            {
                case ContaminationLevel.Treated: return "AO_DBH_Treated".Translate();
                case ContaminationLevel.Contaminated: return "AO_DBH_Contaminated".Translate();
                default: return "AO_DBH_Untreated".Translate();
            }
        }

                public static void WaterMade(Thing water, Map map, IntVec3 cell, Thing source)
        {
            if (source != null)
            {
                if (source == lastDrawSource) Set(water, lastDrawQuality);
                lastDrawSource = null;
                return;
            }
            if (map != null && cell.InBounds(map)) Set(water, SanitationUtil.CheckContaminationCell(cell, map));
        }
    }
}
