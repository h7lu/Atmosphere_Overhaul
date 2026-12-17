using System;
using AtmosphereOverhaul.Simulation;

partial class Mask
{
    internal void CheckVentHistory()
    {
        const string original = "R2|AQ==|AQ==|AQ==";
        var history = new RecoveryVentHistory();
        history.Open.Add((12, 7, true, 2.5f, .5f, 1f));
        history.Record(15, 12, 12, 7, true, 0f);
        history.Record(16, 12, 12, 7, true, 2.5f); // Same unsealed boundary: only latest value remains.
        history.Record(17, 15, 12, 7, true, .75f);
        history.Record(17, 16, 12, 7, true, 1.25f); // Same command tick, later observed boundary.
        if (history.Changes.Count != 3 || history.Changes[0].Tick != 16 ||
            history.Changes[0].Limit != 2.5f || history.Changes[1].After != 15 ||
            history.Changes[2].Tick != 17 || history.Changes[2].After != 16)
            throw new Exception("vent edit coalescing and boundary ordering");

        string wrapped = history.Wrap(original, 20, 20, 10, 17);
        string restoredInterval = wrapped;
        var restored = RecoveryVentHistory.Unwrap(ref restoredInterval, 20, 20);
        if (restoredInterval != original || restored.Open.Count != 1 || restored.Changes.Count != 3 ||
            restored.Open[0].Left != .5f || restored.Open[0].Right != 1f ||
            restored.Changes[0].Limit != 2.5f || restored.Changes[1].After != 15 ||
            restored.Changes[2].After != 16)
            throw new Exception("vent history roundtrip");

        void Refuse(int start, int end, params int[] ends)
        {
            try { restored.CheckTimeline(start, end, ends); }
            catch (System.IO.InvalidDataException) { return; }
            throw new Exception("unmatched vent timeline accepted");
        }
        Refuse(9, 17, 12, 15, 16, 17);
        Refuse(10, 18, 12, 15, 16, 17, 18);
        Refuse(10, 17, 11, 15, 16, 17);
        Refuse(10, 17, 12, 15, 16, 17); // issued too late for the recorded cut
        var empty = new RecoveryVentHistory();
        if (empty.Wrap(original, 20, 20, 10, 17) != original)
            throw new Exception("empty history must preserve R2 exactly");
        string passThrough = original;
        var noHistory = RecoveryVentHistory.Unwrap(ref passThrough, 20, 20);
        if (passThrough != original || noHistory.Open.Count != 0 || noHistory.Changes.Count != 0)
            throw new Exception("valid R2 pass-through");

        string bindingFailure = wrapped.Substring(0, wrapped.Length - 1) +
            (wrapped[wrapped.Length - 1] == '0' ? "1" : "0");
        string beforeFailure = bindingFailure;
        bool bindingRejected = false;
        try { RecoveryVentHistory.Unwrap(ref bindingFailure, 20, 20); }
        catch (System.IO.InvalidDataException) { bindingRejected = true; }
        if (!bindingRejected || bindingFailure != beforeFailure)
            throw new Exception("bad R2 binding must fail closed without stripping wrapper");

        string payloadFailure = wrapped.Substring(0, 5) +
            (wrapped[5] == 'A' ? "B" : "A") + wrapped.Substring(6);
        string beforePayloadFailure = payloadFailure;
        bool payloadRejected = false;
        try { RecoveryVentHistory.Unwrap(ref payloadFailure, 20, 20); }
        catch (System.IO.InvalidDataException) { payloadRejected = true; }
        if (!payloadRejected || payloadFailure != beforePayloadFailure)
            throw new Exception("bad payload digest must fail closed");

        var invalid = new RecoveryVentHistory();
        invalid.Open.Add((12, 20, true, 2.5f, .5f, 1f));
        bool rejected = false;
        try { invalid.Wrap(original, 20, 20, 10, 17); }
        catch (System.IO.InvalidDataException) { rejected = true; }
        if (!rejected) throw new Exception("out-of-range saved vent cell accepted");

        bool duplicateCellRejected = false;
        try { history.Record(18, 17, 13, 7, true, 1f); }
        catch (System.IO.InvalidDataException) { duplicateCellRejected = true; }
        if (!duplicateCellRejected) throw new Exception("multiple vent IDs claimed one cell");

        var mixed = new RecoveryVentHistory();
        mixed.Open.Add((20, 8, true, 1.5f, .5f, .75f));
        mixed.Record(12, 10, 20, 8, true, .5f);
        mixed.Record(13, 10, 30, 9, false, 0f, true);
        mixed.Record(14, 10, 30, 9, false, 1f, false);
        mixed.Record(15, 14, 30, 9, false, 0f, true);
        if (mixed.Changes.Count != 3 || mixed.Changes[1].DoorBefore != true ||
            mixed.Changes[1].Limit != 1f || mixed.Changes[2].DoorBefore != true)
            throw new Exception("door history coalescing and original served value");
        string r4 = mixed.Wrap(original, 20, 20, 10, 16);
        if (!r4.StartsWith("R4|", StringComparison.Ordinal)) throw new Exception("pending door must use R4");
        string r4Inner = r4;
        var mixedRestored = RecoveryVentHistory.Unwrap(ref r4Inner, 20, 20);
        if (r4Inner != original || mixedRestored.Changes.Count != 3 ||
            mixedRestored.Changes[1].DoorBefore != true || mixedRestored.Changes[1].X ||
            mixedRestored.Changes[1].Limit != 1f || mixedRestored.Open.Count != 1)
            throw new Exception("mixed vent and door R4 roundtrip");
        mixedRestored.CheckTimeline(10, 16, new[] { 14, 16 });

        void RefuseDoor(float limit, bool before, bool x = false)
        {
            var bad = new RecoveryVentHistory();
            try { bad.Record(12, 10, 30, 9, x, limit, before); }
            catch (System.IO.InvalidDataException) { return; }
            throw new Exception("invalid door event accepted");
        }
        RefuseDoor(.5f, true);
        RefuseDoor(1f, true, true);
        var badContinuity = new RecoveryVentHistory();
        badContinuity.Record(12, 10, 30, 9, false, 0f, true);
        bool continuityRejected = false;
        try { badContinuity.Record(15, 13, 30, 9, false, 1f, true); }
        catch (System.IO.InvalidDataException) { continuityRejected = true; }
        if (!continuityRejected) throw new Exception("discontinuous door timeline accepted");
        var badCoalesce = new RecoveryVentHistory();
        badCoalesce.Record(12, 10, 30, 9, false, 0f, true);
        bool coalesceRejected = false;
        try { badCoalesce.Record(13, 10, 30, 9, false, 1f, true); }
        catch (System.IO.InvalidDataException) { coalesceRejected = true; }
        if (!coalesceRejected) throw new Exception("door coalescing ignored served continuity");
        string wrongLayer = r4.Replace("R4|", "R3|");
        bool layerRejected = false;
        try { RecoveryVentHistory.Unwrap(ref wrongLayer, 20, 20); }
        catch (System.IO.InvalidDataException) { layerRejected = true; }
        if (!layerRejected || wrongLayer != r4.Replace("R4|", "R3|"))
            throw new Exception("R3 must reject pending door flags without stripping wrapper");
        int r4Split = r4.IndexOf('|', 3);
        byte[] badDoorValue = Convert.FromBase64String(r4.Substring(3, r4Split - 3));
        int doorFlag = 32 + 20 + 21 + 4 + 16;
        badDoorValue[doorFlag] = 4;
        byte[] checksum = System.Security.Cryptography.SHA256.HashData(badDoorValue.AsSpan(0, badDoorValue.Length - 32));
        Buffer.BlockCopy(checksum, 0, badDoorValue, badDoorValue.Length - 32, 32);
        string malformed = "R4|" + Convert.ToBase64String(badDoorValue) + r4.Substring(r4Split);
        string malformedBefore = malformed;
        bool malformedRejected = false;
        try { RecoveryVentHistory.Unwrap(ref malformed, 20, 20); }
        catch (System.IO.InvalidDataException) { malformedRejected = true; }
        if (!malformedRejected || malformed != malformedBefore)
            throw new Exception("invalid R4 door state code must fail closed");
        string ventOnly = history.Wrap(original, 20, 20, 10, 17);
        if (!ventOnly.StartsWith("R3|", StringComparison.Ordinal)) throw new Exception("vent-only wrapper must remain R3");

        var mixedType = new RecoveryVentHistory();
        mixedType.Record(12, 10, 30, 9, false, 0f, true);
        bool mixedTypeRejected = false;
        try { mixedType.Record(13, 12, 30, 9, false, 1f); }
        catch (System.IO.InvalidDataException) { mixedTypeRejected = true; }
        if (!mixedTypeRejected) throw new Exception("device changed history type");
    }
}
