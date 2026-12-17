namespace AtmosphereOverhaul.Simulation
{
    // Decides whether a map's duct topology and devices can run Recovery and
    // which route a cut takes. Assessment alone never starts a solve.
    internal static class AffineCycleAdmission
    {
        internal enum Eligibility { Unknown, Supported, UnsupportedTopology, ResourceLimit, InvalidOperator }
        internal enum Route { Reject, ExistingSelection, AffineCandidate }
        // Mark a mutation stage BEFORE its first write. Setup may already
        // have consumed sources, and even a successful local restore is partial.
        internal enum Stage { Unknown, BeforeMutation, CycleMutation, Solve, Record, Finish, Queue, GasDrain, Synchronization }
        internal enum Failure { ContainUnknown, DeferWhileUnsettled, RejectBeforeMutation, ContainSolveLocalRestore, ContainPartialCycle }

        internal static Route Select(bool optedIn, bool activeDuct, Eligibility eligibility)
        {
            // ExistingSelection preserves the pre-existing selector, not a
            // recommendation to fall back to Legacy after a failed affine solve.
            if (!optedIn || !activeDuct) return Route.ExistingSelection;
            return eligibility == Eligibility.Supported ? Route.AffineCandidate : Route.Reject;
        }

        internal enum TopologyReason { NoRequest, NoCoupling, UnknownTopology, GridLimit, GrilleLimit,
            NonFloorGrille, FanInstalled, SkyBranch, AirMoverPresent, TemporalActive, UnsupportedSchedule, PassiveCandidate, SkyCandidate, FanCandidate, JetCandidate, JetSourceUnavailable, UnsupportedPoweredLayout }

        // A settled map can opt in to a narrower domain than the detached
        // numerical probes. The kind is pinned across command changes.
        // Append only: these values are persisted in pending recovery records.
        // GeneralDuct has a separate active, graph-bound admission contract.
        internal enum MapKind { Off, PassivePair, FullFan, OpenFan, StagedFan, EndpointFan, StoppedFan, GeneralDuct }

        internal static MapKind MapDomain(int components,int grilles,int fans,int skies,bool settled)
        {
            if(!settled || components!=1 || skies!=0) return MapKind.Off;
            if(fans==0 && grilles==2) return MapKind.PassivePair;
            if(fans==1 && grilles==4) return MapKind.FullFan;
            return MapKind.Off;
        }

        internal static bool MapFanCommand(MapKind kind,PoweredCommand command) =>
            kind==MapKind.StoppedFan ? command.Matches(default) :
            command.BoundedEligible && (kind==MapKind.FullFan && command.Policy==PoweredPolicy.FixedFull ||
                kind==MapKind.StagedFan && command.Policy==PoweredPolicy.StagedFan ||
                command.Policy==PoweredPolicy.EndpointFan &&
                (kind==MapKind.EndpointFan || kind==MapKind.OpenFan && command.OpenCount==4));

        internal static bool MapSupportShape(MapKind kind,int grilles,int ductGroups)
        {
            if(kind==MapKind.PassivePair) return grilles==2 && ductGroups==1;
            if(kind==MapKind.Off || kind==MapKind.GeneralDuct || grilles!=4) return false;
            return ductGroups==3 || (ductGroups==2 && kind!=MapKind.StagedFan && kind!=MapKind.StoppedFan);
        }

        // General support is bounded by the same numerical ceilings, not by
        // the historical fixture's two/three-room shape. This count check is
        // necessary only: geometry, complete groups and the operator are
        // checked by the preflight and prepared solve respectively.
        internal static bool GeneralSupportShape(int grilles,int ductGroups) =>
            grilles >= 0 && grilles <= GuardedPortBlock.MaxPorts &&
            ductGroups >= 0 && ductGroups <= GuardedPortBlock.MaxCoarseGroups && (grilles!=0 || ductGroups==0);

        internal static bool MapSupports(MapKind kind,int components,int grilles,int ductGroups,
            bool hasJointSupport,PoweredCommand command,bool stoppedSplit=false)
        {
            if(components!=1 && !(components==2 && kind==MapKind.StoppedFan && stoppedSplit)) return false;
            if(!hasJointSupport || !MapSupportShape(kind,grilles,ductGroups)) return false;
            return kind==MapKind.PassivePair ? command.Policy==PoweredPolicy.None && !command.Active
                : MapFanCommand(kind,command);
        }

        internal enum PoweredPolicy { None, FixedFull, HistoricalRamp, EndpointFan, StagedFan }

        // Device command storage is independent of experiment profiles and graph order.
        // An immutable snapshot owns the values; binding never partially writes a graph.
        internal sealed class DeviceCommands
        {
            private readonly System.Collections.Generic.Dictionary<int,float> fans, grilles;
            private readonly int[] fanOrder, grilleOrder;

            internal DeviceCommands(int[] fanIds, float[] speeds, int[] grilleIds, float[] openings)
            {
                var ids = new System.Collections.Generic.HashSet<int>();
                fans = Capture(fanIds, speeds, ids);
                grilles = Capture(grilleIds, openings, ids);
                fanOrder = (int[])fanIds.Clone();
                grilleOrder = (int[])grilleIds.Clone();
            }

            internal float SpeedFor(int id) => fans.TryGetValue(id, out float value) ? value :
                throw new System.InvalidOperationException("Unknown sealed fan.");
            internal float OpeningFor(int id) => grilles.TryGetValue(id, out float value) ? value :
                throw new System.InvalidOperationException("Unknown sealed grille.");

            // Compatibility projection only; the snapshot remains the sole command owner.
            internal float SingleFanTarget => fanOrder.Length == 1 ? SpeedFor(fanOrder[0]) :
                throw new System.InvalidOperationException("Not a single-fan profile.");
            internal PoweredLayout ToPoweredLayout()
            {
                if (fanOrder.Length != 1 || grilleOrder.Length != 4)
                    throw new System.InvalidOperationException("Not a historical powered layout.");
                int mask = 0;
                for (int i = 0; i < grilleOrder.Length; i++)
                {
                    float value = OpeningFor(grilleOrder[i]);
                    if (value == 1f) mask |= 1 << i;
                    else if (value != 0f) throw new System.InvalidOperationException("Not a binary opening profile.");
                }
                if (mask == 0) throw new System.InvalidOperationException("Not an open powered profile.");
                return new PoweredLayout(fanOrder[0], grilleOrder, mask);
            }

            // Identity-only validation: values were checked at capture. This
            // never changes the graph and accepts independent registry order.
            internal bool MatchesDevices(int[] fanIds, int[] grilleIds)
            {
                bool Matches(System.Collections.Generic.Dictionary<int,float> commands, int[] ids)
                {
                    if (ids == null || ids.Length != commands.Count) return false;
                    var seen = new System.Collections.Generic.HashSet<int>();
                    foreach (int id in ids)
                        if (!seen.Add(id) || !commands.ContainsKey(id)) return false;
                    return true;
                }
                return Matches(fans, fanIds) && Matches(grilles, grilleIds);
            }

            // At a settled general device edit, old cuts retain commands for
            // surviving identities. New devices did not own those cuts, so
            // their target/opening is zero until a later observed cut.
            internal DeviceCommands RebindAfterEdit(int[] oldFans,int[] oldGrilles,int[] nextFans,int[] nextGrilles)
            {
                if (!MatchesDevices(oldFans,oldGrilles) || nextFans==null || nextGrilles==null)
                    throw new System.InvalidOperationException("Invalid old or next device identities.");
                var speeds=new float[nextFans.Length]; var openings=new float[nextGrilles.Length];
                for(int i=0;i<nextFans.Length;i++)
                {
                    if(grilles.ContainsKey(nextFans[i])) throw new System.InvalidOperationException("Changed device kind.");
                    fans.TryGetValue(nextFans[i],out speeds[i]);
                }
                for(int i=0;i<nextGrilles.Length;i++)
                {
                    if(fans.ContainsKey(nextGrilles[i])) throw new System.InvalidOperationException("Changed device kind.");
                    grilles.TryGetValue(nextGrilles[i],out openings[i]);
                }
                return new DeviceCommands(nextFans,speeds,nextGrilles,openings);
            }

            // Match the exact command values, not the array order or counts.
            internal bool SameValues(DeviceCommands other)
            {
                if (other == null || fans.Count != other.fans.Count || grilles.Count != other.grilles.Count) return false;
                foreach (var pair in fans)
                    if (!other.fans.TryGetValue(pair.Key, out float value) || value != pair.Value) return false;
                foreach (var pair in grilles)
                    if (!other.grilles.TryGetValue(pair.Key, out float value) || value != pair.Value) return false;
                return true;
            }

            // Same opening cutoff as DuctNetwork.PrepareStep. A closed cut
            // may select only the certified zero-response atmosphere path;
            // it still owns Prepare, Record, Finish and transport.
            internal bool HasActiveGrille
            {
                get { foreach (float value in grilles.Values) if (value > .001f) return true; return false; }
            }

            // Canonical graph-order serialization. Validate both sets before writing.
            internal void Write(System.IO.BinaryWriter writer, int[] fanIds, int[] grilleIds)
            {
                var speeds = Bind(fans, fanIds, new float[fanIds.Length]);
                var openings = Bind(grilles, grilleIds, new float[grilleIds.Length]);
                WriteSet(fanIds, speeds); WriteSet(grilleIds, openings);
                void WriteSet(int[] ids, float[] values)
                {
                    writer.Write(ids.Length);
                    for (int i = 0; i < ids.Length; i++) { writer.Write(ids[i]); writer.Write(values[i]); }
                }
            }

            // Expected graph identities bound allocation and reject missing, extra,
            // reordered or substituted device rows before a snapshot can be published.
            internal static DeviceCommands Read(System.IO.BinaryReader reader, int[] fanIds, int[] grilleIds)
            {
                var speeds = ReadSet(fanIds); var openings = ReadSet(grilleIds);
                try { return new DeviceCommands(fanIds, speeds, grilleIds, openings); }
                catch (System.ArgumentException ex) { throw new System.IO.InvalidDataException("Invalid duct commands.", ex); }
                float[] ReadSet(int[] expected)
                {
                    if (reader.ReadInt32() != expected.Length)
                        throw new System.IO.InvalidDataException("Changed duct command count.");
                    var values = new float[expected.Length];
                    for (int i = 0; i < expected.Length; i++)
                    {
                        if (reader.ReadInt32() != expected[i])
                            throw new System.IO.InvalidDataException("Changed duct command identity.");
                        float value = reader.ReadSingle();
                        if (!(value >= 0f && value <= 1f))
                            throw new System.IO.InvalidDataException("Invalid duct command value.");
                        values[i] = value;
                    }
                    return values;
                }
            }

            private static System.Collections.Generic.Dictionary<int,float> Capture(int[] ids, float[] values,
                System.Collections.Generic.HashSet<int> all)
            {
                if (ids == null || values == null || ids.Length != values.Length)
                    throw new System.ArgumentException("Invalid duct command shape.");
                var result = new System.Collections.Generic.Dictionary<int,float>(ids.Length);
                for (int i = 0; i < ids.Length; i++)
                {
                    float value = values[i];
                    if (ids[i] <= 0 || !all.Add(ids[i]) || !(value >= 0f && value <= 1f))
                        throw new System.ArgumentException("Invalid duct device identity or command.");
                    result.Add(ids[i], value);
                }
                return result;
            }

            private static float[] Bind(System.Collections.Generic.Dictionary<int,float> commands,
                int[] ids, float[] receiver)
            {
                if (ids == null || receiver == null || ids.Length != commands.Count || receiver.Length != ids.Length)
                    throw new System.InvalidOperationException("Changed duct command receiver shape.");
                var seen = new System.Collections.Generic.HashSet<int>();
                var result = new float[ids.Length];
                for (int i = 0; i < ids.Length; i++)
                {
                    if (!seen.Add(ids[i]) || !commands.TryGetValue(ids[i], out result[i]))
                        throw new System.InvalidOperationException("Changed duct command receiver identity.");
                }
                return result;
            }

            private void BindBoth(int[] fanIds, float[] speeds, int[] grilleIds, float[] openings,
                out float[] expectedSpeeds, out float[] expectedOpenings)
            {
                if (speeds != null && speeds.Length != 0 && System.Object.ReferenceEquals(speeds, openings))
                    throw new System.InvalidOperationException("Aliased duct command receivers.");
                expectedSpeeds = Bind(fans, fanIds, speeds);
                expectedOpenings = Bind(grilles, grilleIds, openings);
            }

            internal void ApplyTo(int[] fanIds, float[] speeds, int[] grilleIds, float[] openings)
            {
                BindBoth(fanIds, speeds, grilleIds, openings, out var expectedSpeeds, out var expectedOpenings);
                System.Array.Copy(expectedSpeeds, speeds, speeds.Length);
                System.Array.Copy(expectedOpenings, openings, openings.Length);
            }

            internal void RequireApplied(int[] fanIds, float[] speeds, int[] grilleIds, float[] openings)
            {
                BindBoth(fanIds, speeds, grilleIds, openings, out var expectedSpeeds, out var expectedOpenings);
                for (int i = 0; i < speeds.Length; i++)
                    if (speeds[i] != expectedSpeeds[i])
                        throw new System.InvalidOperationException("Recovery fan target was not applied.");
                for (int i = 0; i < openings.Length; i++)
                    if (openings[i] != expectedOpenings[i])
                        throw new System.InvalidOperationException("Recovery grille command was not applied.");
            }
        }

        // A count alone cannot distinguish two different closed grilles.
        // Store ordered identities by value, independent of mutable comp lists.
        internal readonly struct PoweredLayout
        {
            private readonly int fan, a, b, c, d;
            internal readonly int OpenMask;
            internal bool Bound => OpenMask!=0;
            internal PoweredLayout(int fanId,int[] ids,int mask)
            {
                if(ids==null || ids.Length!=4 || mask<1 || mask>15)
                    throw new System.ArgumentException("Invalid powered command layout");
                fan=fanId; a=ids[0]; b=ids[1]; c=ids[2]; d=ids[3]; OpenMask=mask;
            }
            internal bool Valid(int count)
            {
                if(!Bound)return true; // Historical detached controls have no game IDs.
                int n=0;
                for(int i=0;i<4;i++)n+=(OpenMask>>i)&1;
                return n==count && a!=b && a!=c && a!=d && b!=c && b!=d && c!=d &&
                    fan!=a && fan!=b && fan!=c && fan!=d;
            }
            // Registry and graph order may differ. A sealed command follows
            // the observed device, never a slot in the current registry.
            internal float OpeningFor(int id)
            {
                int bit=id==a?1:id==b?2:id==c?4:id==d?8:0;
                if (!Bound || bit==0) throw new System.InvalidOperationException("Unknown sealed grille.");
                return (OpenMask & bit)==0 ? 0f : 1f;
            }
            internal float SpeedFor(int id, float target)
            {
                if (!Bound || fan!=id) throw new System.InvalidOperationException("Unknown sealed fan.");
                return target;
            }
            internal bool MatchesDevices(int fanId,int first,int second,int third,int fourth) =>
                Bound && fan==fanId && a==first && b==second && c==third && d==fourth;
            internal bool ValidStaged(int count,float target) =>
                count==4 && OpenMask==15 && fan>0 && a>0 && b>0 && c>0 && d>0 && Valid(count) &&
                (target==0f || target==0.1f || target==0.5f || target==1f);
            internal bool ValidEndpoint(int count,float target,int closeGrilleId)
            {
                if(fan<=0 || a<=0 || b<=0 || c<=0 || d<=0 || !Valid(count))return false;
                int closeBit=closeGrilleId==a?1:closeGrilleId==b?2:closeGrilleId==c?4:closeGrilleId==d?8:0;
                return closeBit!=0 && ((target==0f && OpenMask==15)
                    || (target==1f && (OpenMask==15 || OpenMask==(15^closeBit))));
            }
            // Compatibility adapter for the existing four-port checkpoint and policy.
            internal DeviceCommands ToDeviceCommands(float target)
            {
                if (!Bound) throw new System.InvalidOperationException("Unbound powered layout.");
                var ids = new[] { a, b, c, d };
                return new DeviceCommands(new[] { fan }, new[] { target }, ids,
                    new[] { OpeningFor(a), OpeningFor(b), OpeningFor(c), OpeningFor(d) });
            }

            internal bool Matches(PoweredLayout other) => fan==other.fan && OpenMask==other.OpenMask &&
                a==other.a && b==other.b && c==other.c && d==other.d;
        }

        // Carried by value from registry through graph binding to the worker.
        // A zero target during coast-down still owns the powered policy.
        internal readonly struct PoweredCommand
        {
            internal readonly int OpenCount;
            internal readonly float Target;
            internal readonly int? RampCycle;
            internal readonly PoweredPolicy Policy;
            internal readonly int CloseGrilleId;
            internal bool Active => OpenCount!=0;
            internal readonly PoweredLayout Layout;
            internal PoweredCommand(int count,float target,int? cycle,PoweredLayout layout=default)
                : this(count,target,cycle,layout,cycle.HasValue?PoweredPolicy.HistoricalRamp:PoweredPolicy.FixedFull,0) {}
            internal PoweredCommand(int count,float target,PoweredLayout layout,int closeGrilleId)
                : this(count,target,null,layout,PoweredPolicy.EndpointFan,closeGrilleId) {}
            internal PoweredCommand(float target,PoweredLayout layout)
                : this(4,target,null,layout,PoweredPolicy.StagedFan,0) {}
            private PoweredCommand(int count,float target,int? cycle,PoweredLayout layout,PoweredPolicy policy,int closeGrilleId)
            {
                OpenCount=count; Target=target; RampCycle=cycle; Layout=layout;
                Policy=policy; CloseGrilleId=closeGrilleId;
            }
            internal bool BoundedEligible => Layout.Bound && !RampCycle.HasValue &&
                (Policy==PoweredPolicy.FixedFull && Target==1f && (OpenCount==3 || OpenCount==4) && Layout.Valid(OpenCount)
                || Policy==PoweredPolicy.StagedFan && Layout.ValidStaged(OpenCount,Target)
                || Policy==PoweredPolicy.EndpointFan && Layout.ValidEndpoint(OpenCount,Target,CloseGrilleId));
            internal bool Matches(PoweredCommand other) =>
                OpenCount==other.OpenCount && Target==other.Target && RampCycle==other.RampCycle &&
                Policy==other.Policy && CloseGrilleId==other.CloseGrilleId && Layout.Matches(other.Layout);
            internal bool MatchesPrepared(bool[] open)
            {
                if(!Active || open?.Length!=4) return false;
                int count=0, mask=0;
                for(int i=0;i<open.Length;i++) if(open[i]) { count++; mask|=1<<i; }
                return count==OpenCount && (!Layout.Bound || Layout.OpenMask==mask);
            }
        }

        internal readonly struct TopologyDecision
        {
            internal readonly Route SelectedRoute;
            internal readonly Eligibility Eligibility;
            internal readonly TopologyReason Reason;
            internal readonly PoweredCommand Powered;
            internal TopologyDecision(bool optedIn,bool potential,Eligibility eligibility,TopologyReason reason,PoweredCommand powered=default)
            { Powered=powered; SelectedRoute=Select(optedIn,potential,eligibility); Eligibility=eligibility; Reason=reason; }
        }

        // Pure necessary conditions, from actual registry/graph facts. An
        // unknown coupling is treated as potential coupling, never as no duct.
        // This is NOT a numerical/physical certificate or an execution grant.
        internal static TopologyDecision AssessTopology(bool optedIn,bool known,bool compressible,
            int width,int height,int nodes,int grilles,int nonFloor,int fans,int skies,
            bool airMovers,bool temporal,bool schedule,bool allowSky=false,bool allowFan=false,bool allowJet=false,bool allClosed=false)
        {
            if(!optedIn)return new TopologyDecision(false,false,Eligibility.Unknown,TopologyReason.NoRequest);
            if(!known || nodes<0 || grilles<0 || nonFloor<0 || nonFloor>grilles || fans<0 || skies<0)
                return new TopologyDecision(true,true,Eligibility.Unknown,TopologyReason.UnknownTopology);
            if(!compressible || grilles==0)
                return new TopologyDecision(true,false,Eligibility.Unknown,TopologyReason.NoCoupling);
            if(nodes==0 || width<3 || height<3)
                return new TopologyDecision(true,true,Eligibility.Unknown,TopologyReason.UnknownTopology);
            if((long)width*height>GuardedPortBlock.MaxCells)
                return new TopologyDecision(true,true,Eligibility.ResourceLimit,TopologyReason.GridLimit);
            if(grilles>GuardedPortBlock.MaxPorts)
                return new TopologyDecision(true,true,Eligibility.ResourceLimit,TopologyReason.GrilleLimit);
            if(nonFloor!=0)return new TopologyDecision(true,true,Eligibility.UnsupportedTopology,TopologyReason.NonFloorGrille);
            if(fans!=0 && (!allowFan || fans!=1 || skies!=0))return new TopologyDecision(true,true,Eligibility.UnsupportedTopology,TopologyReason.FanInstalled);
            if(skies!=0 && (!allowSky || skies>grilles))return new TopologyDecision(true,true,Eligibility.UnsupportedTopology,TopologyReason.SkyBranch);
            if(airMovers && (!allowJet || fans!=0 || skies!=0))return new TopologyDecision(true,true,Eligibility.UnsupportedTopology,TopologyReason.AirMoverPresent);
            if(allowJet && !airMovers)return new TopologyDecision(true,true,Eligibility.UnsupportedTopology,TopologyReason.JetSourceUnavailable);
            if(temporal)return new TopologyDecision(true,true,Eligibility.UnsupportedTopology,TopologyReason.TemporalActive);
            if(!schedule)return new TopologyDecision(true,true,Eligibility.InvalidOperator,TopologyReason.UnsupportedSchedule);
            // Only a known, passive, all-closed graph is a certified inactive
            // selection. A closed grille does not disable a cowl or source.
            if(allClosed && fans==0 && skies==0 && !airMovers)
                return new TopologyDecision(true,false,Eligibility.Unknown,TopologyReason.NoCoupling);
            return new TopologyDecision(true,true,Eligibility.Supported,airMovers?TopologyReason.JetCandidate:fans!=0?TopologyReason.FanCandidate:skies==0?TopologyReason.PassiveCandidate:TopologyReason.SkyCandidate);
        }

        // Null selects the fixed full-speed request. A ramp must match its
        // authenticated stage even when the fan is still spinning down.
        internal static bool PoweredSpeedMatches(float speed,int? rampCycle)
        {
            if(!rampCycle.HasValue) return speed==1f;
            int n=rampCycle.Value;
            return n>=1 && n<=40 && speed==(n<=8 ? 0f : n<=16 ? .1f : n<=24 ? .5f : n<=32 ? 1f : 0f);
        }

        // Restrict only the authenticated powered Immediate requests. A missing
        // fan or grille must not reroute that request through inactive dispatch.
        internal static TopologyDecision RestrictPowered(TopologyDecision decision,
            int grilles, int openCommands, float speed, bool layoutValid, int? rampCycle=null,PoweredLayout layout=default)
        {
            if(decision.SelectedRoute==Route.Reject) return decision;
            if(decision.SelectedRoute==Route.AffineCandidate && decision.Reason==TopologyReason.FanCandidate &&
                grilles==4 && (openCommands==4 || (!rampCycle.HasValue && openCommands==3)) &&
                PoweredSpeedMatches(speed,rampCycle) && layoutValid && layout.Valid(openCommands))
                return new TopologyDecision(true,true,decision.Eligibility,decision.Reason,
                    new PoweredCommand(openCommands,speed,rampCycle,layout));
            return new TopologyDecision(true,true,Eligibility.UnsupportedTopology,TopologyReason.UnsupportedPoweredLayout);
        }

        // An issued target, independent of stage order, spin or fixture time.
        internal static TopologyDecision RestrictStagedFan(TopologyDecision decision,
            int grilles,int openCommands,float speed,bool layoutValid,PoweredLayout layout)
        {
            if(decision.SelectedRoute==Route.Reject) return decision;
            if(decision.SelectedRoute==Route.AffineCandidate && decision.Reason==TopologyReason.FanCandidate
                && grilles==4 && layoutValid && layout.ValidStaged(openCommands,speed))
                return new TopologyDecision(true,true,decision.Eligibility,decision.Reason,
                    new PoweredCommand(speed,layout));
            return new TopologyDecision(true,true,Eligibility.UnsupportedTopology,TopologyReason.UnsupportedPoweredLayout);
        }

        // Endpoint operation is independent of solve ordinal and of whether
        // the same fan is resting or still spinning at a zero target.
        internal static TopologyDecision RestrictEndpointFan(TopologyDecision decision,
            int grilles,int openCommands,float speed,bool layoutValid,PoweredLayout layout,int closeGrilleId)
        {
            if(decision.SelectedRoute==Route.Reject) return decision;
            if(decision.SelectedRoute==Route.AffineCandidate && decision.Reason==TopologyReason.FanCandidate
                && grilles==4 && layoutValid && layout.ValidEndpoint(openCommands,speed,closeGrilleId))
                return new TopologyDecision(true,true,decision.Eligibility,decision.Reason,
                    new PoweredCommand(openCommands,speed,layout,closeGrilleId));
            return new TopologyDecision(true,true,Eligibility.UnsupportedTopology,TopologyReason.UnsupportedPoweredLayout);
        }

        internal static bool PoweredPortInBounds(int cell,int width,int height)
        {
            return width>2 && height>2 && cell>=0 && cell<(long)width*height &&
                cell%width>0 && cell%width<width-1 && cell/width>0 && cell/width<height-1;
        }

        internal static Failure OnFailure(Stage stage, bool workersSettled, bool solveLocalRestored)
        {
            if (!workersSettled) return Failure.DeferWhileUnsettled;
            switch (stage)
            {
                case Stage.BeforeMutation: return Failure.RejectBeforeMutation;
                case Stage.Solve: return solveLocalRestored ? Failure.ContainSolveLocalRestore : Failure.ContainPartialCycle;
                case Stage.CycleMutation:
                case Stage.Record:
                case Stage.Finish:
                case Stage.Queue:
                case Stage.GasDrain:
                case Stage.Synchronization: return Failure.ContainPartialCycle;
                default: return Failure.ContainUnknown;
            }
        }

    }
}
