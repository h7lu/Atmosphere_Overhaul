#if RW17_SCRIBE
using System;
using System.IO;
using System.Linq;
using Verse;

partial class Cases
{
    static (string, string, string) RoundTripPending(string interval, string delivery, string history)
    {
        Check(Scribe.mode == LoadSaveMode.Inactive);
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xml");
        var expected = (interval, delivery, history);
        void Fields()
        {
            Scribe_Values.Look(ref interval, "aoDuctInterval");
            Scribe_Values.Look(ref delivery, "aoDuctDelivery");
            Scribe_Values.Look(ref history, "aoDuctHistory");
        }
        try
        {
            SafeSaver.Save(path, "map", Fields);
            interval = delivery = history = null;
            Scribe.loader.InitLoading(path);
            Fields();
            Check(expected == (interval, delivery, history));
            Console.WriteLine($"PASS installed SafeSaver, interval ({interval.Length} characters), original graph and delivery");
            return (interval, delivery, history);
        }
        finally
        {
            Scribe.ForceStop();
            File.Delete(path);
        }
    }

    static void CheckPendingScribe(Cases receiver, byte[] offers, byte[] openTail)
    {
        if (Scribe.mode != LoadSaveMode.Inactive)
            throw new InvalidOperationException("Scribe already active");

        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xml");
        string offerText = Convert.ToBase64String(offers);
        string tailText = Convert.ToBase64String(openTail);
        string control = "unrelated <&> value";
        try
        {
            Scribe.saver.InitSaving(path, "map");
            Scribe_Values.Look(ref offerText, "aoDuctPendingOffers");
            Scribe_Values.Look(ref tailText, "aoDuctInterval");
            Scribe_Values.Look(ref control, "control");
            Scribe.saver.FinalizeSaving();

            Scribe.loader.InitLoading(path);
            string loadedOffers = null, loadedTail = null, loadedControl = null;
            Scribe_Values.Look(ref loadedOffers, "aoDuctPendingOffers");
            Scribe_Values.Look(ref loadedTail, "aoDuctInterval");
            Scribe_Values.Look(ref loadedControl, "control");
            if (loadedControl != control || loadedOffers != offerText || loadedTail != tailText)
                throw new InvalidDataException("Scribe pending sections or unrelated field mismatch");

            byte[] decodedOffers = Convert.FromBase64String(loadedOffers);
            byte[] decodedTail = Convert.FromBase64String(loadedTail);
            if (!decodedOffers.SequenceEqual(offers) || !decodedTail.SequenceEqual(openTail) ||
                receiver.ReadPendingOffers(decodedOffers, Capacity, 900, 912, 0) == null)
                throw new InvalidDataException("Scribe payload did not validate after round-trip");

            byte[] tailBefore = receiver.CapturePartialWindow(913, true, true);
            var pointsBefore = receiver.pendingPointVolumes.ToArray();
            int committedBefore = receiver.committedTick;
            int reservedBefore = receiver.reserved.Count;
            byte[] alteredOffers = (byte[])decodedOffers.Clone();
            alteredOffers[0] ^= 1;
            byte[] truncatedTail = decodedTail.Take(decodedTail.Length - 1).ToArray();
            byte[] alteredTail = (byte[])decodedTail.Clone();
            alteredTail[0] ^= 1;
            if (receiver.ReadPendingOffers(alteredOffers, Capacity, 900, 912, 0) != null ||
                receiver.RestorePartialWindow(truncatedTail, 913, true) ||
                receiver.RestorePartialWindow(alteredTail, 913, true) ||
                receiver.committedTick != committedBefore || receiver.reserved.Count != reservedBefore ||
                !receiver.pendingPointVolumes.SequenceEqual(pointsBefore) ||
                !tailBefore.SequenceEqual(receiver.CapturePartialWindow(913, true, true)))
                throw new InvalidDataException("Malformed Scribe payload mutated pending state");

            // A pre-feature save has neither section. Loading both absent tags must
            // produce no values, preserving the old-save path.
            Scribe.ForceStop();
            Scribe.saver.InitSaving(path, "map");
            string legacyControl = "legacy";
            Scribe_Values.Look(ref legacyControl, "control");
            Scribe.saver.FinalizeSaving();
            Scribe.loader.InitLoading(path);
            string missingOffers = null, missingTail = null, readLegacy = null;
            Scribe_Values.Look(ref missingOffers, "aoDuctPendingOffers");
            Scribe_Values.Look(ref missingTail, "aoDuctInterval");
            Scribe_Values.Look(ref readLegacy, "control");
            if (missingOffers != null || missingTail != null || readLegacy != legacyControl)
                throw new InvalidDataException("Missing legacy pending tags did not remain absent");

            Console.WriteLine("PASS installed Scribe pending offers + open tail round-trip, legacy missing tags, malformed no-mutation");
        }
        finally
        {
            Scribe.ForceStop();
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
#endif
