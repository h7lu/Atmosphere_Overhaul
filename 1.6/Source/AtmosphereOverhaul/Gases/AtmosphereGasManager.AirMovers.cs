using System;
using System.Collections.Generic;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Gases
{
    public sealed partial class AtmosphereGasManager
    {
        private sealed class PendingAirMoverGasTransfer : IExposable
        {
            public PendingAirMoverGasTransfer() { }
            public AtmosphereGasDef Def;
            public int Inlet, Outlet;
            public float Amount;
            public bool PurgeOutlet;
            public float ExchangeFraction;
            public void ExposeData()
            {
                Scribe_Defs.Look(ref Def, "gas");
                Scribe_Values.Look(ref Inlet, "inlet");
                Scribe_Values.Look(ref Outlet, "outlet");
                Scribe_Values.Look(ref Amount, "amount");
                Scribe_Values.Look(ref PurgeOutlet, "purgeOutlet");
                Scribe_Values.Look(ref ExchangeFraction, "exchangeFraction");
            }
        }
        private List<PendingAirMoverGasTransfer> pendingAirMoverGas = new List<PendingAirMoverGasTransfer>();
        private readonly Dictionary<AtmosphereGasDef, Dictionary<long, float>> airMoverGasRemainders =
            new Dictionary<AtmosphereGasDef, Dictionary<long, float>>();

        internal void QueueAirMoverTransfers(List<AirMoverGasTransfer> transfers)
        {
            if (transfers.Count == 0) return;
            for (int g = 0; g < gases.Count; g++)
            {
                AtmosphereGasState state = gases[g];
                for (int n = 0; n < transfers.Count; n++)
                {
                    AirMoverGasTransfer transfer = transfers[n];
                    float amount = transfer.CellVolumes * ReadGasDensity(state, transfer.Inlet);
                    if (amount <= 0f && !transfer.PurgeOutlet && transfer.ExchangeFraction <= 0f) continue;
                    pendingAirMoverGas.Add(new PendingAirMoverGasTransfer { Def = state.Def,
                        Inlet = transfer.Inlet, Outlet = transfer.Outlet, Amount = amount, PurgeOutlet = transfer.PurgeOutlet,
                        ExchangeFraction = transfer.ExchangeFraction });
                }
            }
            if (scheduledGasTask == null) ApplyPendingAirMoverGasTransfers();
        }

        private void ApplyPendingAirMoverGasTransfers(bool allowDuctDrain = true)
        {
            foreach (PendingAirMoverGasTransfer transfer in pendingAirMoverGas)
            {
                AtmosphereGasState state;
                if (transfer == null || transfer.Def == null || (transfer.Amount <= 0f && !transfer.PurgeOutlet && transfer.ExchangeFraction <= 0f)
                    || float.IsNaN(transfer.Amount) || float.IsInfinity(transfer.Amount)
                    || !byDef.TryGetValue(transfer.Def, out state)
                    || (uint)transfer.Inlet >= (uint)state.Density.Length
                    || (uint)transfer.Outlet >= (uint)state.Density.Length || transfer.Inlet == transfer.Outlet) continue;
                float donor = ReadGasDensity(state, transfer.Inlet);
                if (transfer.ExchangeFraction > 0f && !float.IsNaN(transfer.ExchangeFraction))
                {
                    float other = ReadGasDensity(state, transfer.Outlet);
                    float delta = (donor - other) * Mathf.Clamp(transfer.ExchangeFraction, 0f, 0.5f);

                    if (transfer.Def.storageMode == AtmosphereGasStorageMode.VanillaGasGridBridge)
                        delta = Mathf.Sign(delta) * (float)Math.Floor(Math.Abs(delta));
                    WriteGasDensity(state, transfer.Inlet, donor - delta);
                    WriteGasDensity(state, transfer.Outlet, other + delta);
                    continue;
                }
                if (transfer.PurgeOutlet)
                {
                    WriteGasDensity(state, transfer.Inlet, Mathf.Max(0f, donor - transfer.Amount));
                    WriteGasDensity(state, transfer.Outlet, 0f);
                    continue;
                }
                float receiver = ReadGasDensity(state, transfer.Outlet);
                float amount = transfer.Amount;
                if (transfer.Def.storageMode == AtmosphereGasStorageMode.VanillaGasGridBridge)
                {
                    Dictionary<long, float> remainders;
                    if (!airMoverGasRemainders.TryGetValue(transfer.Def, out remainders))
                    { remainders = new Dictionary<long, float>(); airMoverGasRemainders.Add(transfer.Def, remainders); }
                    long key = ((long)transfer.Inlet << 32) | (uint)transfer.Outlet;
                    float carry; remainders.TryGetValue(key, out carry);
                    float limited = AirMoverTransport.LimitedGasAmount(amount + carry, donor, receiver,
                        Mathf.Min(255f, transfer.Def.maxDensity));
                    amount = (float)Math.Floor(limited);
                    remainders[key] = limited - amount;
                }
                else amount = AirMoverTransport.LimitedGasAmount(amount, donor, receiver, transfer.Def.maxDensity);
                if (amount <= 0f) continue;
                WriteGasDensity(state, transfer.Inlet, donor - amount);
                WriteGasDensity(state, transfer.Outlet, receiver + amount);
            }
            pendingAirMoverGas.Clear();
            if (allowDuctDrain) ApplyPendingDuctGas();
        }

        private void ExposeAirMoverGasTransfers()
        {
            Scribe_Collections.Look(ref pendingAirMoverGas, "pendingAirMoverGas", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && pendingAirMoverGas == null)
                pendingAirMoverGas = new List<PendingAirMoverGasTransfer>();
        }
    }
}
