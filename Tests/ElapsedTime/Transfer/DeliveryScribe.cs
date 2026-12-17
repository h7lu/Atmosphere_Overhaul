using System;
using System.IO;
using Verse;

partial class BoundaryTransfer
{
    // The runner gives this single-threaded probe its own temporary working directory.
    // Exercise installed Scribe through LoadingVars only. Full FinalizeLoading needs
    // bootstrapped game preferences and performs cross-reference and post-load work.
    static string RoundTrip(string payload,bool legacy=false)
    {
        if(Scribe.mode!=LoadSaveMode.Inactive) throw new InvalidOperationException("Scribe already active");
        string path=Path.GetFullPath(Guid.NewGuid().ToString("N")+".xml");
        string control="unrelated <&> value", readControl=null, loaded="missing tag sentinel";
        try
        {
            Scribe.saver.InitSaving(path,"map");
            if(!legacy) Scribe_Values.Look(ref payload,"aoDuctDelivery");
            Scribe_Values.Look(ref control,"control");
            Scribe.saver.FinalizeSaving();

            Scribe.loader.InitLoading(path);
            Scribe_Values.Look(ref loaded,"aoDuctDelivery");
            Scribe_Values.Look(ref readControl,"control");
            if(readControl!=control || loaded!=(legacy ? null : payload))
                throw new InvalidDataException("Scribe delivery or unrelated field mismatch");
            return loaded;
        }
        finally
        {
            Scribe.ForceStop();
            File.Delete(path);
        }
    }
}
