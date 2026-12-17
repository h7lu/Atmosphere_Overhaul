using System;
using System.Collections.Generic;
using AtmosphereOverhaul.Simulation;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed partial class AtmosphereMapComponent
    {

        private List<RegisteredAirMover> airMovers = new List<RegisteredAirMover>();
        private List<AirMoverStep> pendingAirMovers = new List<AirMoverStep>();
        private AirMoverStep[] preparedAirMovers = new AirMoverStep[0];
        private readonly List<AirMoverGasTransfer> completedAirMoverTransfers = new List<AirMoverGasTransfer>();
        private Dictionary<int, float> airMoverOxygenRemainder = new Dictionary<int, float>();
        private int nextAirMoverId = 1;

        internal AtmosphereAirMoverHandle RegisterAirMover(Thing owner, string key, IntVec3 inlet,
            IntVec3 outlet, AtmosphereAirMoverSettings config, float activeTicks = -1f)
        {
            for (int n = 0; n < airMovers.Count; n++)
                if (airMovers[n].Owner == owner && airMovers[n].Key == key)
                {
                    var existing = airMovers[n];

                    if (existing.ValidUntilTick < CurrentGameTick
                        || existing.InletOffset != inlet - owner.Position
                        || existing.OutletOffset != outlet - owner.Position
                        || !existing.Settings.Equals(config))
                        UpdateAirMover(owner, existing.Id, inlet, outlet, config);
                    airMovers[n].ValidUntilTick = activeTicks < 0f ? double.MaxValue : CurrentGameTick + (double)activeTicks;
                    return new AtmosphereAirMoverHandle(map.uniqueID, airMovers[n].Id);
                }
            RegisteredAirMover mover = new RegisteredAirMover { Id = nextAirMoverId++, Owner = owner,
                Key = key, InletOffset = inlet - owner.Position, OutletOffset = outlet - owner.Position,
                Settings = config, LastTick = CurrentGameTick,
                ValidUntilTick = activeTicks < 0f ? double.MaxValue : CurrentGameTick + (double)activeTicks };
            airMovers.Add(mover);
            return new AtmosphereAirMoverHandle(map.uniqueID, mover.Id);
        }

        internal bool UpdateAirMover(Thing owner, int id, IntVec3 inlet, IntVec3 outlet,
            AtmosphereAirMoverSettings config)
        {
            for (int n = 0; n < airMovers.Count; n++)
            {
                RegisteredAirMover mover = airMovers[n];
                if (mover.Id != id || mover.Owner != owner) continue;
                CaptureAirMover(mover, CurrentGameTick);
                mover.InletOffset = inlet - owner.Position;
                mover.OutletOffset = outlet - owner.Position;
                mover.Settings = config;
                return true;
            }
            return false;
        }

        internal bool UnregisterAirMover(Thing owner, int id)
        {
            for (int n = 0; n < airMovers.Count; n++)
                if (airMovers[n].Id == id && airMovers[n].Owner == owner)
                {
                    CaptureAirMover(airMovers[n], CurrentGameTick);
                    airMovers.RemoveAt(n);
                    return true;
                }
            return false;
        }

        internal int UnregisterAirMovers(Thing owner)
        {
            int removed = 0;
            for (int n = airMovers.Count - 1; n >= 0; n--)
                if (airMovers[n].Owner == owner)
                { UnregisterAirMover(owner, airMovers[n].Id); removed++; }
            return removed;
        }

        private void CaptureAirMover(RegisteredAirMover mover, int tick)
        {
            float elapsed = AirMoverTransport.ActiveTicks(mover.LastTick, tick, mover.ValidUntilTick);
            mover.LastTick = tick;
            if (elapsed == 0 || mover.Settings.CubicMetresPerTick <= 0f || mover.Owner == null
                || mover.Owner.Destroyed || !mover.Owner.Spawned || mover.Owner.Map != map) return;
            IntVec3 inlet = mover.Owner.Position + mover.InletOffset;
            IntVec3 outlet = mover.Owner.Position + mover.OutletOffset;
            if (!inlet.InBounds(map) || !outlet.InBounds(map) || inlet == outlet) return;
            pendingAirMovers.Add(new AirMoverStep { Inlet = inlet.z * map.Size.x + inlet.x,
                Outlet = outlet.z * map.Size.x + outlet.x, ElapsedTicks = elapsed, Settings = mover.Settings });
        }

        private readonly Dictionary<int, float> pendingPointVolumes = new Dictionary<int, float>();
        private int[] preparedPointCells = new int[0];
        private float[] preparedPointVolumes = new float[0];

        private int[] mixQueue, mixStamp;
        private int mixStampValue;

        internal void SubmitVolumeAtTemperature(int index, float cellVolumes, float oxygenPercent, float gasCelsius)
        {
#if RW17
            if (recovery != null && simulationTask != null && cellVolumes > 1f)
            {
                if (recovery.MainThread != Environment.CurrentManagedThreadId)
                    throw new InvalidOperationException("Unowned volume release in isolated recovery.");
                // A large release reads connectivity beyond its origin. Buffer
                // the whole release together after the worker yields the engine.
                lock (engineLock) Submit();
                return;
            }
#endif
            Submit();

            void Submit()
            {
                SubmitPointVolume(index, cellVolumes);
                if (cellVolumes > 0f) MixReleasedGasCore(index, cellVolumes, oxygenPercent, gasCelsius);
            }
        }

                internal void MixReleasedGas(int index, float cellVolumes, float oxygenPercent, float temperatureOffset)
        {
            float t = engine != null && (uint)index < (uint)engine.Size ? engine.GetTemperature(index) : 20f;
            MixReleasedGasCore(index, cellVolumes, oxygenPercent, t + temperatureOffset);
        }

        private float[] incomingMixWeight, incomingMixHeat;

        private void MixReleasedGasCore(int index, float cellVolumes, float oxygenPercent, float gasCelsius)
        {
#if RW17
            if (recovery != null && recovery.MainThread != System.Threading.Thread.CurrentThread.ManagedThreadId)
                throw new InvalidOperationException("Concurrent release in isolated recovery.");
#endif
            if (engine == null || cellVolumes <= 0f || (uint)index >= (uint)engine.Size) return;
            int size = engine.Size, width = engine.Width;
            int comp = engine.AirMoverComponentOf(index);
            float budget = cellVolumes;
            if (engine.IsSealedComponent(comp))
            {
                int n = Math.Max(1, engine.ComponentCellCount(comp));
                budget = cellVolumes * n / (n + cellVolumes);
            }
            if (budget <= 0f) return;
            if (mixQueue == null || mixQueue.Length != size) { mixQueue = new int[size]; mixStamp = new int[size]; mixStampValue = 0; }
            if (++mixStampValue == int.MaxValue) { Array.Clear(mixStamp, 0, size); mixStampValue = 1; }
            byte[] oxygen = engine.Oxygen.Snapshot;
            float o2 = Mathf.Clamp(oxygenPercent, 0f, 100f);
            int head = 0, tail = 0;
            mixQueue[tail++] = index; mixStamp[index] = mixStampValue;
            while (head < tail && budget > 1e-5f)
            {
                int i = mixQueue[head++];
                float fraction = Mathf.Min(1f, budget);
                budget -= fraction;
#if RW17
                float delta = 0f;
#else
                float delta = (o2 - oxygen[i]) * fraction;
                if (delta != 0f) EnqueueOxygenExternalDelta(i, delta);
#endif
                lock (incomingDeltasLock)
                {
#if RW17
                    QueueOxygenOperationLocked(i, o2, fraction);
                    if (recovery == null)
                    {
                        delta = (o2 - oxygen[i]) * fraction;
                        if (delta != 0f)
                        {
                            EnsureBufferLocked(ref incomingOxygenDeltas, size);
                            incomingOxygenDeltas[i] += delta;
                        }
                    }
#endif
                    if (incomingMixWeight == null || incomingMixWeight.Length != size) { incomingMixWeight = new float[size]; incomingMixHeat = new float[size]; }
                    incomingMixWeight[i] += fraction;
                    incomingMixHeat[i] += fraction * gasCelsius;
                }
#if RW17
                if (delta != 0f) temporalPatchManager.RecordImpulse(CurrentGameTick, i, oxygen: delta);
                if (recovery != null && budget <= 1e-5f) break;
#endif
                int x = i % width, z = i / width;
                if (x > 0) MixVisit(i - 1, engine.FaceOpenX[i - 1], ref tail);
                if (x < width - 1) MixVisit(i + 1, engine.FaceOpenX[i], ref tail);
                if (z > 0) MixVisit(i - width, engine.FaceOpenZ[i - width], ref tail);
                if (z < engine.Height - 1) MixVisit(i + width, engine.FaceOpenZ[i], ref tail);
            }
        }

        private void MixVisit(int j, float face, ref int tail)
        {
            if (face <= 0f || engine.ObstacleMask[j] <= 0f || mixStamp[j] == mixStampValue) return;
            mixStamp[j] = mixStampValue;
            mixQueue[tail++] = j;
        }

        internal void SubmitPointVolume(int index, float cellVolumes)
        {
#if RW17
            if (recovery != null && recovery.MainThread != Environment.CurrentManagedThreadId)
                throw new InvalidOperationException("Unowned volume release in isolated recovery.");
#endif
            if ((uint)index >= (uint)(map.Size.x * map.Size.z) || float.IsNaN(cellVolumes) || cellVolumes == 0f) return;
            float old;
            pendingPointVolumes.TryGetValue(index, out old);
            pendingPointVolumes[index] = old + Mathf.Clamp(cellVolumes, -1e6f, 1e6f);
        }

        private void PreparePointVolumes()
        {

            if (pendingPointVolumes.Count == 0) { preparedPointCells = new int[0]; preparedPointVolumes = new float[0]; return; }
            var cells = new int[pendingPointVolumes.Count];
            var volumes = new float[pendingPointVolumes.Count];
            int count = 0;
            foreach (KeyValuePair<int, float> pair in pendingPointVolumes)
            { cells[count] = pair.Key; volumes[count] = pair.Value; count++; }
            preparedPointVolumes = volumes; preparedPointCells = cells;
            pendingPointVolumes.Clear();
        }

        private void ApplyPointVolumesUnsafe(LocalAtmosphereSettings stepSettings, float stepFraction)
        {
            float denominator = stepSettings.TimeStep * stepSettings.PressureAccelerationScale;
            int[] cells = preparedPointCells;
            float[] volumes = preparedPointVolumes;
            if (cells.Length == 0 || volumes.Length != cells.Length || denominator <= 0f) return;
            for (int n = 0; n < cells.Length; n++)
                engine.AddPointVolume(cells[n], volumes[n] * stepFraction, denominator);
        }

        private void PrepareAirMovers(int tick)
        {
            PreparePointVolumes();
#if RW17
            // A Recovery cut never runs air movers; Legacy captures
            // their elapsed span after the handoff.
            if (recovery != null) { preparedAirMovers = new AirMoverStep[0]; return; }
#endif
            for (int n = airMovers.Count - 1; n >= 0; n--)
            {
                RegisteredAirMover mover = airMovers[n];
                if (mover.Owner == null || mover.Owner.Destroyed || !mover.Owner.Spawned || mover.Owner.Map != map)
                { airMovers.RemoveAt(n); continue; }
                CaptureAirMover(mover, tick);
            }
            preparedAirMovers = pendingAirMovers.ToArray();
            pendingAirMovers.Clear();
            completedAirMoverTransfers.Clear();
        }

        private void ExposeAirMovers()
        {
            Scribe_Collections.Look(ref airMovers, "atmosphereAirMovers", LookMode.Deep);
            Scribe_Collections.Look(ref pendingAirMovers, "pendingAirMoverIntervals", LookMode.Deep);
            Scribe_Collections.Look(ref airMoverOxygenRemainder, "airMoverOxygenRemainder", LookMode.Value, LookMode.Value);
            Scribe_Values.Look(ref nextAirMoverId, "nextAtmosphereAirMoverId", 1);
            if (Scribe.mode != LoadSaveMode.PostLoadInit) return;
            if (airMovers == null) airMovers = new List<RegisteredAirMover>();
            if (pendingAirMovers == null) pendingAirMovers = new List<AirMoverStep>();
            pendingAirMovers.RemoveAll(s => s == null || !s.Settings.Valid || s.ElapsedTicks <= 0f
                || float.IsNaN(s.ElapsedTicks) || float.IsInfinity(s.ElapsedTicks)
                || s.Inlet == s.Outlet || (uint)s.Inlet >= (uint)(map.Size.x * map.Size.z)
                || (uint)s.Outlet >= (uint)(map.Size.x * map.Size.z));
            if (airMoverOxygenRemainder == null) airMoverOxygenRemainder = new Dictionary<int, float>();
            HashSet<int> ids = new HashSet<int>();
            for (int n = airMovers.Count - 1; n >= 0; n--)
            {
                RegisteredAirMover mover = airMovers[n];
                if (mover == null || mover.Owner == null || mover.Owner.Destroyed || mover.Id <= 0
                    || string.IsNullOrEmpty(mover.Key) || !mover.Settings.Valid || !ids.Add(mover.Id))
                { airMovers.RemoveAt(n); continue; }
                nextAirMoverId = Math.Max(nextAirMoverId, mover.Id + 1);
            }
        }

        private sealed class OutletMixture
        {
            public float Volumes, Temperature, Moisture, Mist, Oxygen;
        }

        private void ApplyAirMoversUnsafe(LocalAtmosphereSettings stepSettings, float stepFraction)
        {
            if (preparedAirMovers.Length == 0 || stepSettings.TimeStep <= 0f
                || stepSettings.PressureAccelerationScale <= 0f) return;
            Dictionary<int, float> demand = new Dictionary<int, float>();
            float[] volumes = new float[preparedAirMovers.Length];
            for (int n = 0; n < preparedAirMovers.Length; n++)
            {
                AirMoverStep command = preparedAirMovers[n];
                if (command.Settings.ConditionExhaust) continue;
                int a = command.Inlet, b = command.Outlet;
                if (!engine.IsAirMoverPortOpen(a) || !engine.IsAirMoverPortOpen(b)
                    || !engine.AirMoverHasReturnPath(a, b)) continue;

                float flow = AirMoverTransport.Flow(command.Settings.CubicMetresPerTick,
                    (engine.Pressure.Snapshot[b] - engine.Pressure.Snapshot[a]) * 1000f, command.Settings.MaxPressureRisePascals);
                float v = flow * (command.ElapsedTicks * stepFraction / command.Settings.AirColumnHeightMetres);

                v = Mathf.Min(1000f, v);
                volumes[n] = v;
                AddDemand(demand, a, v); AddDemand(demand, b, v);
            }
            Dictionary<int, OutletMixture> outlets = new Dictionary<int, OutletMixture>();
            Dictionary<int, Vector2> impulses = new Dictionary<int, Vector2>();
            for (int n = 0; n < preparedAirMovers.Length; n++)
            {
                if (volumes[n] <= 0f) continue;
                AirMoverStep command = preparedAirMovers[n];
                int a = command.Inlet, b = command.Outlet;

                float v = AirMoverTransport.LimitedVolumes(volumes[n], demand[a], demand[b]);
                float rate = v / stepSettings.TimeStep;
                engine.AddAirMoverVolumeRate(a, b, rate / stepSettings.PressureAccelerationScale);
                float speed = Mathf.Min(Mathf.Max(0f, stepSettings.MaxWindSpeed), rate);
                float blend = AirMoverTransport.MixingFraction(v);
                AddAirMoverImpulse(impulses, a, engine.AirMoverPortImpulse(a, command.Settings.InletDirection, speed, blend));
                AddAirMoverImpulse(impulses, b, engine.AirMoverPortImpulse(b, command.Settings.OutletDirection, speed, blend));
                OutletMixture mix;
                if (!outlets.TryGetValue(b, out mix)) { mix = new OutletMixture(); outlets.Add(b, mix); }
                mix.Volumes += v;
                mix.Temperature += v * engine.Temperature.Read[a];
                mix.Moisture += v * engine.Moisture.Read[a];
                mix.Mist += v * engine.Mist.Read[a];
                mix.Oxygen += v * engine.Oxygen.Read[a];
                completedAirMoverTransfers.Add(new AirMoverGasTransfer { Inlet = a, Outlet = b, CellVolumes = v,
                    PurgeOutlet = command.Settings.ConditionExhaust });
            }
            foreach (KeyValuePair<int, Vector2> pair in impulses)
            { engine.VelocityX.Read[pair.Key] += pair.Value.x; engine.VelocityZ.Read[pair.Key] += pair.Value.y; }
            foreach (KeyValuePair<int, OutletMixture> pair in outlets)
            {
                int b = pair.Key; OutletMixture mix = pair.Value;
                float f = AirMoverTransport.MixingFraction(mix.Volumes);
                engine.Temperature.Read[b] = AirMoverTransport.Mix(engine.Temperature.Read[b], mix.Temperature / mix.Volumes, f);
                engine.Moisture.Read[b] = AirMoverTransport.Mix(engine.Moisture.Read[b], mix.Moisture / mix.Volumes, f);
                engine.Mist.Read[b] = AirMoverTransport.Mix(engine.Mist.Read[b], mix.Mist / mix.Volumes, f);
                float carry; airMoverOxygenRemainder.TryGetValue(b, out carry);
                float oxygen = Mathf.Clamp(AirMoverTransport.Mix(engine.Oxygen.Read[b] + carry, mix.Oxygen / mix.Volumes, f), 0f, 100f);
                byte quantized = (byte)Mathf.Clamp(Mathf.RoundToInt(oxygen), 0, 100);
                engine.Oxygen.Read[b] = quantized;
                airMoverOxygenRemainder[b] = oxygen - quantized;
                engine.RelativeHumidity.Read[b] = Mathf.Clamp01(engine.Moisture.Read[b]
                    / AtmosphereThermodynamicKernel.VaporCapacity(engine.Temperature.Read[b], stepSettings));

                temporalPatchManager.AcceptAirMoverOutlet(engine, b);
            }
        }

        private readonly JetTransport jetTransport = new JetTransport();

        private readonly Dictionary<int, AtmosphereOverhaul.Buildings.CompPairedJet> jetInlets =
            new Dictionary<int, AtmosphereOverhaul.Buildings.CompPairedJet>();
        private readonly Dictionary<int, int> jetInletTicks = new Dictionary<int, int>();
        private const int JetInletGraceTicks = 150;

        internal void NoteJetInlet(int index, AtmosphereOverhaul.Buildings.CompPairedJet jet)
        {
            jetInlets[index] = jet;
            jetInletTicks[index] = CurrentGameTick;
        }

                internal AtmosphereOverhaul.Buildings.CompPairedJet RunningJetAtInlet(int index)
        {
            if (jetInlets.Count == 0) return null;
            if (!jetInlets.TryGetValue(index, out AtmosphereOverhaul.Buildings.CompPairedJet jet)) return null;
            int tick;
            jetInletTicks.TryGetValue(index, out tick);
            if (jet == null || jet.parent == null || !jet.parent.Spawned || jet.parent.Map != map
                || CurrentGameTick - tick > JetInletGraceTicks || !jet.IsRunning)
            {
                jetInlets.Remove(index);
                jetInletTicks.Remove(index);
                return null;
            }
            return jet;
        }

                internal struct JetFlowDiagnosis
        {
            public int Pairs, PortClosed, NoReturnPath, AxialBlocked, SkyEnds, SealedEnds;
            public float InletRoomPa, OutletRoomPa;
            public float Requested, Accepted;
            public int Tick;
        }

        private readonly Dictionary<int, JetFlowDiagnosis> jetDiagnosisWork = new Dictionary<int, JetFlowDiagnosis>();
        private readonly Dictionary<int, JetFlowDiagnosis> jetDiagnosisPublished = new Dictionary<int, JetFlowDiagnosis>();
        private readonly object jetDiagnosisLock = new object();

        private void NoteJet(int inlet, int pairs, int closed, int noReturn, int blocked, float requested, float accepted)
        {
            JetFlowDiagnosis d;
            jetDiagnosisWork.TryGetValue(inlet, out d);
            d.Pairs += pairs; d.PortClosed += closed; d.NoReturnPath += noReturn; d.AxialBlocked += blocked;
            d.Requested += requested; d.Accepted += accepted;
            d.Tick = CurrentGameTick;
            jetDiagnosisWork[inlet] = d;
        }

        private void ApplyJetTransportUnsafe(LocalAtmosphereSettings stepSettings, float stepFraction)
        {
            ApplyPointVolumesUnsafe(stepSettings, stepFraction);
            engine.ClearNozzlePumps();
            nozzleSources.Clear(); nozzlePumpStates.Clear();
            jetDiagnosisWork.Clear();
            var sources = nozzleSources;
            var grouped = new Dictionary<(int, int, float, float), JetTransport.Source>();
            float pressureScale = AtmosphereColorUtility.CurrentSolverPressureToPascals();
            float standardPa = AtmosphereColorUtility.StandardPressurePascals;
            float ambientSurfacePa = engine.AmbientSurfacePressurePa;
            foreach (AirMoverStep command in preparedAirMovers)
            {
                var s = command.Settings;
                int a = command.Inlet, b = command.Outlet;
                if (!s.ConditionExhaust) continue;
                if (!engine.IsAirMoverPortOpen(a) || !engine.IsAirMoverPortOpen(b)) { NoteJet(a, 1, 1, 0, 0, 0f, 0f); continue; }
                if (!engine.TryGetNozzleReturnPath(a, b, out LocalAtmosphereEngine.NozzleEnd inletEnd, out LocalAtmosphereEngine.NozzleEnd outletEnd))
                { NoteJet(a, 1, 0, 1, 0, 0f, 0f); continue; }
                NoteJet(a, 1, 0, 0, 0, 0f, 0f);
                NoteEnds(a, inletEnd, outletEnd, engine.AirMoverComponentOf(a), engine.AirMoverComponentOf(b));
                float ambientPa = ambientSurfacePa, ambientTemperature = stepSettings.AmbientTemperatureCelsius;
                int lateral = Mathf.Abs(s.OutletDirection.x) > 0.5f ? engine.Width : 1;
                float temperatureSum = 0f; int samples = 0;
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    int i = a + lateral * sign;
                    if (!engine.IsAirMoverPortOpen(i) || (lateral == 1 && i / engine.Width != a / engine.Width)) continue;
                    temperatureSum += engine.Temperature.Read[i]; samples++;
                }
                if (samples > 0)
                { ambientTemperature = Mathf.Max(ambientTemperature, temperatureSum / samples); }

                float head = Mathf.Max(0f, ambientPa * (s.ExhaustPressureRatio - s.InletPressureRatio));
                float requested = s.CubicMetresPerTick;
                float ticks = command.ElapsedTicks * stepFraction;
                float temperature = Mathf.Max(ambientTemperature, s.ExhaustTemperatureFloor);
                if (requested <= 0f || ticks <= 0f) continue;
                var source = new JetTransport.Source {
                    Inlet = a, Outlet = b, Direction = s.OutletDirection.normalized,
                    InletEnd = inletEnd, OutletEnd = outletEnd,
                    InletComponent = engine.AirMoverComponentOf(a), OutletComponent = engine.AirMoverComponentOf(b),
                    Volumes = Mathf.Min(1000f, requested * ticks / s.AirColumnHeightMetres),
                    Speed = Mathf.Min(stepSettings.MaxWindSpeed, s.ExhaustSpeed),
                    Temperature = temperature, Oxygen = s.ExhaustOxygenPercent,
                    PressureHead = head / Mathf.Max(0.001f, engine.SolverPascalsPerUnit(stepSettings)),
                    Water = s.WaterKgPerTick * ticks * 461.5f
                        * Mathf.Max(1f, temperature + 273.15f) / (100f * s.AirColumnHeightMetres)
                };

                if (engine.CompressibleActive)
                    source.Volumes *= Mathf.Max(0f, (ambientSurfacePa + engine.StoredPressureAt(a)) / standardPa);
                var key = (a, b, source.Direction.x, source.Direction.y);
                JetTransport.Source existing;
                if (grouped.TryGetValue(key, out existing))
                {
                    float total = existing.Volumes + source.Volumes;
                    float weight = source.Volumes / total;
                    existing.Temperature = Mathf.Lerp(existing.Temperature, source.Temperature, weight);
                    existing.Oxygen = Mathf.Lerp(existing.Oxygen, source.Oxygen, weight);
                    existing.Speed = Mathf.Lerp(existing.Speed, source.Speed, weight);
                    existing.PressureHead = Mathf.Lerp(existing.PressureHead, source.PressureHead, weight);
                    existing.Volumes = total; existing.Water += source.Water;
                }
                else { grouped.Add(key, source); sources.Add(source); }
            }
            if (sources.Count == 0) { PublishJetDiagnosis(); return; }

            var demand = new Dictionary<int, float>();
            foreach (var source in sources)
            { AddDemand(demand, source.Inlet, source.Volumes); AddDemand(demand, source.Outlet, source.Volumes); }
            foreach (var source in sources)
            {
                float scale = Mathf.Min(1f, 256f / Mathf.Max(demand[source.Inlet], demand[source.Outlet]));
                source.Volumes *= scale; source.Water *= scale;

                if (!JetTransport.HasOpenPath(engine, source.Outlet, source.Direction))
                { source.Volumes = source.Water = 0f; NoteJet(source.Inlet, 0, 0, 0, 1, 0f, 0f); }
                NoteJet(source.Inlet, 0, 0, 0, 0, source.Volumes, 0f);
                float denominator = stepSettings.TimeStep * stepSettings.PressureAccelerationScale;

                if (source.InletEnd == LocalAtmosphereEngine.NozzleEnd.Sky) engine.RequestSkyPin(source.InletComponent);
                if (source.OutletEnd == LocalAtmosphereEngine.NozzleEnd.Sky) engine.RequestSkyPin(source.OutletComponent);
                var pump = engine.AddNozzlePump(source.Inlet, source.Outlet,
                    denominator > 0f ? source.Volumes / denominator : 0f, source.PressureHead,
                    source.InletEnd == LocalAtmosphereEngine.NozzleEnd.Sealed, PinPressure(source.InletEnd, source.InletComponent, pressureScale),
                    source.OutletEnd == LocalAtmosphereEngine.NozzleEnd.Sealed, PinPressure(source.OutletEnd, source.OutletComponent, pressureScale));
                engine.SetNozzleInletSpread(pump, stepSettings.JetInletSpreadCells);

                if (engine.CompressibleActive)
                    pump.SweptPerPa = pump.Requested / Mathf.Max(1f, ambientSurfacePa + engine.StoredPressureAt(source.Inlet));
                nozzlePumpStates.Add(pump);
                engine.AddAirMoverMomentum(source.Inlet, source.Outlet, Vector2.zero, source.Direction,
                    source.Speed, AirMoverTransport.MixingFraction(source.Volumes), stepSettings.MaxWindSpeed);

                if (source.InletEnd == LocalAtmosphereEngine.NozzleEnd.Sealed || source.OutletEnd == LocalAtmosphereEngine.NozzleEnd.Sealed)
                {
                    float lastFraction;
                    sealedEndAcceptedFraction.TryGetValue(SealedEndKey(source.Inlet, source.Outlet), out lastFraction);
                    float moved = source.Volumes * lastFraction;
                    if (source.InletEnd == LocalAtmosphereEngine.NozzleEnd.Sealed) engine.AddSealedEndFlowPattern(source.Inlet, -moved, denominator);
                    if (source.OutletEnd == LocalAtmosphereEngine.NozzleEnd.Sealed) engine.AddSealedEndFlowPattern(source.Outlet, moved, denominator);
                }
            }
        }

        private readonly Dictionary<long, float> sealedEndAcceptedFraction = new Dictionary<long, float>();
        private static long SealedEndKey(int inlet, int outlet) { return ((long)inlet << 32) | (uint)outlet; }
        private readonly List<float> requestedVolumesScratch = new List<float>();

        private readonly List<JetTransport.Source> nozzleSources = new List<JetTransport.Source>();
        private readonly List<LocalAtmosphereEngine.NozzlePump> nozzlePumpStates = new List<LocalAtmosphereEngine.NozzlePump>();

        private void CompleteJetTransportUnsafe(LocalAtmosphereSettings stepSettings)
        {
            var sources = nozzleSources;
            for (int n = 0; n < sources.Count; n++) requestedVolumesScratch.Add(sources[n].Volumes);
            for (int n = 0; n < sources.Count; n++)
            {
                var pump = nozzlePumpStates[n];
                float fraction = pump.Requested > 0f ? Mathf.Clamp01(pump.Rate / pump.Requested) : 0f;
                sources[n].Volumes *= fraction; sources[n].Water *= fraction;
                sources[n].Speed *= Mathf.Sqrt(fraction);
            }
            jetTransport.Advance(engine, stepSettings, sources, false);
            engine.ClearNozzlePumps();
            for (int n = 0; n < sources.Count; n++) NoteJet(sources[n].Inlet, 0, 0, 0, 0, 0f, sources[n].AcceptedVolumes);
            UpdateSealedRooms(sources);
            sealedEndAcceptedFraction.Clear();
            for (int n = 0; n < sources.Count; n++)
            {
                JetTransport.Source s = sources[n];
                if (s.InletEnd != LocalAtmosphereEngine.NozzleEnd.Sealed && s.OutletEnd != LocalAtmosphereEngine.NozzleEnd.Sealed) continue;
                float requested = requestedVolumesScratch[n];
                sealedEndAcceptedFraction[SealedEndKey(s.Inlet, s.Outlet)] = requested > 0f ? Mathf.Clamp01(s.AcceptedVolumes / requested) : 0f;
            }
            requestedVolumesScratch.Clear();
            PublishJetDiagnosis();
            for (int n = 0; n < sources.Count; n++)
            {
                JetTransport.Source s = sources[n];
                if (s.AcceptedVolumes <= 0f) continue;
                completedAirMoverTransfers.Add(new AirMoverGasTransfer {
                    Inlet = s.Inlet, Outlet = s.Outlet, CellVolumes = s.AcceptedVolumes, PurgeOutlet = true });
            }
            foreach (var face in jetTransport.GasExchanges)
                completedAirMoverTransfers.Add(new AirMoverGasTransfer {
                    Inlet = (int)(face.Key >> 32), Outlet = (int)face.Key, ExchangeFraction = face.Value });
            foreach (int i in jetTransport.Touched)
            {
                airMoverOxygenRemainder[i] = 0f;
                temporalPatchManager.AcceptAirMoverOutlet(engine, i);
            }
        }

        private void NoteEnds(int inlet, LocalAtmosphereEngine.NozzleEnd inletEnd, LocalAtmosphereEngine.NozzleEnd outletEnd,
            int inletComponent, int outletComponent)
        {
            JetFlowDiagnosis d;
            jetDiagnosisWork.TryGetValue(inlet, out d);
            if (inletEnd == LocalAtmosphereEngine.NozzleEnd.Sky || outletEnd == LocalAtmosphereEngine.NozzleEnd.Sky) d.SkyEnds++;
            if (inletEnd == LocalAtmosphereEngine.NozzleEnd.Sealed || outletEnd == LocalAtmosphereEngine.NozzleEnd.Sealed) d.SealedEnds++;
            if (inletEnd == LocalAtmosphereEngine.NozzleEnd.Sealed) d.InletRoomPa = engine.SealedComponentMean(inletComponent);
            if (outletEnd == LocalAtmosphereEngine.NozzleEnd.Sealed) d.OutletRoomPa = engine.SealedComponentMean(outletComponent);
            jetDiagnosisWork[inlet] = d;
        }

        private float PinPressure(LocalAtmosphereEngine.NozzleEnd end, int component, float pressureScale)
        {
            return end == LocalAtmosphereEngine.NozzleEnd.Sealed
                ? engine.SealedComponentMean(component) / Mathf.Max(0.001f, pressureScale) : 0f;
        }

                private void UpdateSealedRooms(List<JetTransport.Source> sources)
        {
            float standard = engine.AmbientSurfacePressurePa;
            for (int n = 0; n < sources.Count; n++)
            {
                JetTransport.Source s = sources[n];
                if (s.AcceptedVolumes <= 0f) continue;
                if (s.InletEnd == LocalAtmosphereEngine.NozzleEnd.Sealed)
                {
                    int cells = engine.ComponentCellCount(s.InletComponent);
                    if (cells > 0)
                    {
                        float absolute = standard + engine.SealedComponentMean(s.InletComponent);
                        engine.AddSealedComponentPressure(s.InletComponent, -absolute * s.AcceptedVolumes / cells);
                    }
                }
                if (s.OutletEnd == LocalAtmosphereEngine.NozzleEnd.Sealed)
                {
                    int cells = engine.ComponentCellCount(s.OutletComponent);
                    if (cells > 0)
                    {
                        float absolute = standard + engine.SealedComponentMean(s.OutletComponent);
                        engine.AddSealedComponentPressure(s.OutletComponent, absolute * s.AcceptedVolumes / cells);
                    }
                }
            }
        }

        private void PublishJetDiagnosis()
        {
            lock (jetDiagnosisLock)
            {
                jetDiagnosisPublished.Clear();
                foreach (KeyValuePair<int, JetFlowDiagnosis> pair in jetDiagnosisWork) jetDiagnosisPublished[pair.Key] = pair.Value;
            }
        }

        private static void AddDemand(Dictionary<int, float> demand, int index, float amount)
        { float old; demand.TryGetValue(index, out old); demand[index] = old + amount; }

        private static void AddAirMoverImpulse(Dictionary<int, Vector2> impulses, int index, Vector2 value)
        { Vector2 old; impulses.TryGetValue(index, out old); impulses[index] = old + value; }

        private void CompleteAirMoverGasTransfers()
        {
            if (simulationException == null)
                gasManager.QueueAirMoverTransfers(completedAirMoverTransfers);
            completedAirMoverTransfers.Clear();
        }
    }

    internal struct AirMoverGasTransfer
    {
        public int Inlet, Outlet;
        public float CellVolumes;
        public bool PurgeOutlet;
        public float ExchangeFraction;
    }
}
