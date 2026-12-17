using System;
using System.Linq;
using AtmosphereOverhaul.Simulation;
using Input = AtmosphereOverhaul.Simulation.GuardedPortBlock.Input;

internal static partial class Cases
{
    private static void ImmediateStoreWitness()
    {
        // B10-0071 Normal C1, generation 35, window 4, sweep 1.
        // b10-port-block-rejected-0035.csv SHA-256
        // 0B7E74886DBCC3F9C50BE7A8D02DEBABF8A954A4FD94842A77479DEA7D3D0F01.
        // Each row is cell, diagonal, RHS, alpha, Pn, beta, then four face weights.
        double[][] rows =
        {
            new[] {2346d, 4.00029993057251, -0.005956019274890423, 0.0003000000142492354, -0.007886032573878765, 0d, 1d, 1d, 1d, 1d},
            new[] {2355d, 4.2002997398376465, -0.002779722213745117, 0.0003000000142492354, -0.005878118332475424, 0.20000000298023224, 1d, 1d, 1d, 1d},
            new[] {4846d, 4.00029993057251, -0.005827208515256643, 0.0003000000142492354, -0.008412567898631096, 0d, 1d, 1d, 1d, 1d},
            new[] {7346d, 3.0002999305725098, -0.003157141851261258, 0.0003000000142492354, -0.008360040374100208, 0d, 0d, 1d, 1d, 1d}
        };
        double[] before = {-0.11085059493780136, -0.008046277798712254, -0.10932538658380508, -0.10313772410154343};
        double[] trial = {-0.11085059493780136, -0.008046277798712254, -0.10932538658380508, -0.10313771665096283};
        double[] neighbours =
        {
            -0.10637497901916504, -0.11658401787281036, -0.11321704834699631, -0.10963872075080872,
            -0.016157738864421844, 0.008133767172694206, 0.005063058342784643, -0.008232817985117435,
            -0.10834943503141403, -0.11135421693325043, -0.11037751287221909, -0.10927064716815948,
            0d, -0.1030292958021164, -0.10470107197761536, -0.10219090431928635
        };
        const double lower = 1.0660524800883186E-19, upper = 1.0660806559289203E-19;
        const int width = 250, height = 32, count = width * height;
        var input = new Input
        {
            Width = width, Height = height, Sweeps = 1,
            Pressure = new float[count], Mask = new float[count], Alpha = new float[count],
            Beta = new float[count], Pn = new float[count], Rhs = new float[count],
            X = new float[count], Z = new float[count],
            Ports = rows.Select(r => (int)r[0]).ToArray(),
            F0 = new[] {-0.005839344434214377, 0.014087145457862613, -0.0056396444743118486, -0.0026081565493363866},
            Y = new[,]
            {
                {0.133406065198015, -0.019167439293951864, -0.05711931295203156, -0.05711931295203156},
                {-0.019167439293951864, 0.05750231788185561, -0.019167439293951864, -0.019167439293951864},
                {-0.05711931295203156, -0.019167439293951864, 0.133406065198015, -0.05711931295203156},
                {-0.05711931295203156, -0.019167439293951864, -0.05711931295203156, 0.133406065198015}
            },
            PaPerUnit = 1900d, FPerQ = 0.101325d, FlowLimitQ = 40d,
            CertifyCombinedDominance = true
        };

        CheckStoredProposal(input, rows, before, trial, neighbours, lower, upper);
        CheckManufacturedTrialPressureEnvelope();
        CheckMatchedR10Proposal();
        CheckPoweredR06Proposal();
        CheckPoweredFloorScope();
        CheckPassiveFloorScope();

        // Check the Immediate admission predicate using the captured port
        // layout in a 250x250 scope descriptor. This does not run the grid solve.
        var scope = new Input
        {
            Width = 250, Height = 250, Ports = (int[])input.Ports.Clone(),
            PressureLimitPa = GuardedPortBlock.MaxPa, FlowLimitQ = 40d,
            CoarseGroups = new[] {new[] {input.Ports[0]}}, DiscardPortStoreFloorTrial = true
        };
        var topology = new DynamicOperatorEpoch.Topology
        {
            GrilleOpen = new[] {true, true, true, true}, GrilleComponents = new[] {0, 0, 0, 0}
        };
        Action requireWorking = () => DynamicGuardedSolve.RequireVentFloorScope(scope, topology, GuardedPortBlock.SeedPolicy.WorkingOnly);
        requireWorking();
        topology.GrilleComponents[3] = 1;
        Reject(requireWorking, "Immediate port floor topology");
        topology.GrilleComponents[3] = 0;
        topology.GrilleOpen[3] = false;
        Reject(requireWorking, "Immediate port floor topology");
        topology.GrilleOpen[3] = true;
        scope.Ports[3]++;
        Reject(requireWorking, "Immediate port floor requires B v4 VentCycle");
        scope.Ports[3]--;
        Reject(() => DynamicGuardedSolve.RequireVentFloorScope(scope, topology, GuardedPortBlock.SeedPolicy.DetachedFourPort),
            "Immediate port floor requires B v4 VentCycle");

        // Exercise the public Immediate entry point with the full, otherwise
        // valid vent-floor layout. A changed port must fail before callbacks;
        // the restored layout must enter and complete the solve.
        const int immediateCount=250*250;
        float[] Expand(float[] values) { var result=new float[immediateCount];Array.Copy(values,result,values.Length);return result; }
        var immediate=new Input { Width=250,Height=250,Sweeps=24,JacobiWeight=1f,
            PressureLimitPa=GuardedPortBlock.MaxPa,FlowLimitQ=40d,Ports=(int[])input.Ports.Clone(),
            Y=(double[,])input.Y.Clone(),F0=(double[])input.F0.Clone(),InitialFlow=(double[])input.InitialFlow.Clone(),
            PaPerUnit=input.PaPerUnit,FPerQ=input.FPerQ,
            Pressure=Expand(input.Pressure),Mask=Expand(input.Mask),Alpha=Expand(input.Alpha),Beta=Expand(input.Beta),
            Pn=Expand(input.Pn),Rhs=Expand(input.Rhs),X=Expand(input.X),Z=Expand(input.Z),
            Omega=Enumerable.Repeat(1f,immediateCount).ToArray(),
            CoarseGroups=new[] {new[] {input.Ports[0]}},CertifyCombinedDominance=true,DiscardPortStoreFloorTrial=true };
        int callbacks=0,evaluations=0;
        Action<float[],double[]> evaluate=(pressure,flow)=>{
            evaluations++;
            for(int i=0;i<flow.Length;i++)
            {
                double value=immediate.F0[i];
                for(int j=0;j<flow.Length;j++)value+=immediate.Y[i,j]*pressure[immediate.Ports[j]];
                flow[i]=value;
            }
        };
        immediate.Ports[3]++;
        Reject(()=>DynamicGuardedSolve.RunImmediate(immediate,topology,_=>callbacks++,evaluate),
            "Immediate port floor requires B v4 VentCycle");
        Check(callbacks==0&&evaluations==0,"changed vent-floor port reached Immediate callbacks");
        immediate.Ports[3]--;
        var admitted=DynamicGuardedSolve.RunImmediate(immediate,topology,_=>callbacks++,evaluate);
        Check(callbacks>0&&evaluations>0&&admitted.Windows.Count>0,
            "admitted vent-floor layout did not enter the Immediate solve");
    }

    private static void CheckPassiveFloorScope()
    {
        var a = new Input {Width=250, Height=250, FlowLimitQ=20d, CoarseGroups=new[] {new[] {2578}}};
        int[] ports = {2578,2585};
        bool[] open = {true,true};
        int[] components = {0,0};
        bool Eligible(GuardedPortBlock.SeedPolicy entry = GuardedPortBlock.SeedPolicy.WorkingOnly)
            => DynamicGuardedSolve.PassiveFloorEligible(a,ports,open,components,entry);
        Check(Eligible(), "nominal passive floor");
        foreach(var policy in new[] {GuardedPortBlock.SeedPolicy.InitialCoarse,
            GuardedPortBlock.SeedPolicy.HighInitialCoarse, GuardedPortBlock.SeedPolicy.DetachedFourPort})
            Check(!Eligible(policy), "detached floor");
        foreach(int bad in new[] {-1,2578,2579,2828,62500})
        {
            ports[1]=bad;
            Check(!Eligible(), "invalid, shared or adjacent port");
        }
        ports[1]=2585;
        open[1]=false; Check(!Eligible(), "closed port"); open[1]=true;
        components[1]=1; Check(!Eligible(), "split component"); components[1]=0;
        a.AdditionalBlockCells=new[] {2580}; Check(!Eligible(), "extended block"); a.AdditionalBlockCells=null;
        a.AllowCertifiedExtendedBacktrack=true; Check(!Eligible(), "extended policy"); a.AllowCertifiedExtendedBacktrack=false;
        a.FlowLimitQ=40; Check(!Eligible(), "different flow envelope"); a.FlowLimitQ=20;
        a.PressureLimitPa=4500; Check(!Eligible(), "different pressure envelope"); a.PressureLimitPa=2000;
        for(int n=1;n<=5;n++)
        {
            ports=Enumerable.Range(0,n).Select(i=>2578+i*7).ToArray();
            open=Enumerable.Repeat(true,n).ToArray();
            components=new int[n];
            Check(Eligible()==(n>=2 && n<=4), "passive port count");
        }
        ports=new[] {2578,2585}; open=new[] {true,true}; components=new int[2];
        a.CoarseGroups=null; Check(!Eligible(), "missing closed support");
    }

    private static void CheckMatchedR10Proposal()
    {
        // B10-0078, generation 3, window 4. Rejected CSV SHA-256
        // 5B7B302D5369E5CA4A34F3984BA2596FA836B168868EFC5E9C04C561B7421815.
        double[][] rows =
        {
            new[] {2578d, 4.00029993057251, 0.0045306808315217495, 0.0003000000142492354, -1.3369053602218628, 0d, 1d, 1d, 1d, 1d},
            new[] {2585d, 4.2002997398376465, -0.08364513516426086, 0.0003000000142492354, -0.1927655041217804, 0.20000000298023224, 1d, 1d, 1d, 1d}
        };
        const int count = 250 * 32;
        var input = new Input
        {
            Width = 250, Height = 32, Sweeps = 1,
            Pressure = new float[count], Mask = new float[count], Alpha = new float[count],
            Beta = new float[count], Pn = new float[count], Rhs = new float[count],
            X = new float[count], Z = new float[count], Ports = new[] {2578, 2585},
            F0 = new[] {0.015479707175222419, -0.015479707175222417},
            Y = new[,] {{0.06404439010739467, -0.06404439010739466},
                        {-0.06404439010739466, 0.06404439010739467}},
            PaPerUnit = 12d, FPerQ = 0.101325d, FlowLimitQ = 20d, CertifyCombinedDominance = true
        };
        CheckStoredProposal(input, rows,
            new[] {-0.5010393857955933, 0.013842974789440632},
            new[] {-0.5010393857955933, 0.013842975720763206},
            new[] {-0.4996011257171631, -0.5126476883888245, -0.5069831609725952, -0.5067009925842285,
                   0.03107215277850628, 0.043627746403217316, 0.0603552870452404, 0.02428804337978363},
            1.7639687763188882E-19, 1.7639711068033568E-19);
    }

    private static void CheckPoweredFloorScope()
    {
        var input=new Input { Width=250, Height=250, FlowLimitQ=40,
            CoarseGroups=new[]{new[]{2346}}, DiscardPortStoreFloorTrial=true };
        var full=R08Response(false,1);
        full.PortCells=new[]{2346,2355,4846,7346};
        bool Eligible(bool compact=false, GuardedPortBlock.SeedPolicy entry=GuardedPortBlock.SeedPolicy.WorkingOnly)
            => DynamicGuardedSolve.PoweredFloorEligible(input,full.PortCells,full.Open,full.Components,entry,compact);
        Check(Eligible() && Eligible(true),"powered all-open scope");
        Check(!Eligible(false,GuardedPortBlock.SeedPolicy.DetachedFourPort),"powered detached exclusion");
        input.AdditionalBlockCells=new[]{2345}; Check(!Eligible(),"powered extended exclusion");
        input.AdditionalBlockCells=null;
        input.FlowLimitQ=20; Check(!Eligible(),"powered flow cap"); input.FlowLimitQ=40;
        full.Components[3]=1; Check(!Eligible(),"powered split exclusion"); full.Components[3]=0;
        full.Open[2]=false;
        Check(Eligible() && !Eligible(true),"powered full versus compact topology");
        full.PortCells[2]=2347; Check(!Eligible(),"adjacent inactive port"); full.PortCells[2]=4846;
        full.Open[1]=false; Check(!Eligible(),"two inactive ports"); full.Open[1]=true;
        // Test both closures with a non-identity packed order and balanced fan intercept.
        foreach(int closed in new[]{1,2})
        {
            var r=full.Capture();
            r.Open[2]=true; r.Open[closed]=false;
            r.F0=new[]{.01,0d,0d,-.01};
            int slot=Array.IndexOf(r.Order,closed);
            Reject(()=>AffinePortLayout.Build(r,62500),"inactive response");
            for(int j=0;j<4;j++) r.Y[4*slot+j]=r.Y[4*j+slot]=0;
            r.F0[closed]=.01;
            Reject(()=>AffinePortLayout.Build(r,62500),"inactive affine");
            r.F0[closed]=0;
            var layout=AffinePortLayout.Build(r,62500);
            Check(layout.ActiveGrilles.SequenceEqual(r.Order.Where(g=>g!=closed)) &&
                layout.Ports.SequenceEqual(layout.ActiveGrilles.Select(g=>r.PortCells[g])) &&
                DynamicGuardedSolve.PoweredFloorEligible(input,layout.Ports,new[]{true,true,true},
                    layout.Components,GuardedPortBlock.SeedPolicy.WorkingOnly,true),"powered compact mapping");
            Check(layout.ExpandFlows(layout.ProjectFlows(r.F0)).SequenceEqual(r.F0),"powered zero flow expansion");
            var bad=(double[])r.F0.Clone(); bad[closed]=1e-10;
            Reject(()=>layout.ProjectFlows(bad),"inactive/full flow");
        }
    }

    private static void CheckPoweredR06Proposal()
    {
        // Powered R06, generation 19, window 5, sweep 1. Rejected CSV SHA-256
        // 49D016D330ED6EACC53E597D672A4F03CBA56678DA91402DDE640987360F4760.
        // Unit scales from b10-direct-terminal-0011.json in the same launch.
        double[][] rows =
        {
            new[] {2346d, 4.00029993057251, -0.000640423153527081, 0.0003000000142492354, -17.63250160217285, 0d, 1d, 1d, 1d, 1d},
            new[] {2355d, 4.2002997398376465, -0.004359085112810135, 0.0003000000142492354, 0.014240290969610214, 0.20000000298023224, 1d, 1d, 1d, 1d},
            new[] {7346d, 3.0002999305725098, 0.01204244140535593, 0.0003000000142492354, -17.633100509643555, 0d, 0d, 1d, 1d, 1d}
        };
        const int width = 250, height = 32, count = width * height;
        var input = new Input
        {
            Width = width, Height = height, Sweeps = 1,
            Pressure = new float[count], Mask = new float[count], Alpha = new float[count],
            Beta = new float[count], Pn = new float[count], Rhs = new float[count],
            X = new float[count], Z = new float[count], Ports = new[] {2346, 2355, 7346},
            F0 = new[] {0.054280944505457854, -0.10865512072112868, 0.054374176215670804},
            Y = new[,]
            {
                {0.09676718504971639, -0.003008991949386217, -0.09375819310033018},
                {-0.003008991949386217, 0.006017983898772421, -0.003008991949386217},
                {-0.09375819310033018, -0.003008991949386217, 0.09676718504971639}
            },
            PaPerUnit = 12d, FPerQ = 0.101325d, FlowLimitQ = 40d,
            PressureLimitPa = GuardedPortBlock.MaxPa, CertifyCombinedDominance = true
        };
        CheckStoredProposal(input, rows,
            new[] {-18.404727935791016, 0.006419600453227758, -18.401273727416992},
            new[] {-18.404727935791016, 0.006419601384550333, -18.401273727416992},
            new[] {-18.40067481994629, -18.40927505493164, -18.405731201171875, -18.404258728027344,
                   -0.0019942543003708124, 0.017626293003559113, 0.015407619997859001, 0.0024118744768202305,
                   0d, -18.414072036743164, -18.4039249420166, -18.398784637451172},
            2.7422292686031735E-18, 2.742229410774846E-18);

        // The compact response has three active ports during the grille closure.
        var scope = new Input
        {
            Width = width, Height = 250, Ports = input.Ports,
            PressureLimitPa = input.PressureLimitPa, FlowLimitQ = input.FlowLimitQ,
            CoarseGroups = new[] {new[] {input.Ports[0]}}, DiscardPortStoreFloorTrial = true
        };
        var topology = new DynamicOperatorEpoch.Topology
        {
            GrilleOpen = new[] {true, true, true}, GrilleComponents = new[] {0, 0, 0}
        };
        Reject(() => DynamicGuardedSolve.RequireVentFloorScope(scope, topology, GuardedPortBlock.SeedPolicy.WorkingOnly),
            "Immediate port floor requires B v4 VentCycle");
        Console.WriteLine("powered R06 generation 19 strict rejection and kernel-only exact no-op PASS");
    }

    private static void CheckStoredProposal(Input input, double[][] rows, double[] before, double[] trial,
        double[] neighbours, double lower, double upper)
    {
        int width = input.Width;
        // The CSV contains post-smoothing block operands only. Use synthetic
        // neighbour rows with diagonal 1024 and RHS chosen to leave their exact
        // captured pressure through one Jacobi sweep. Keep the original port
        // coordinates and faces. The rest of the map and the Native evaluator
        // are outside this reconstruction.
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            int cell = input.Ports[i];
            input.Mask[cell] = 1f;
            input.Pressure[cell] = (float)before[i];
            input.Rhs[cell] = (float)row[2];
            input.Alpha[cell] = (float)row[3];
            input.Pn[cell] = (float)row[4];
            input.Beta[cell] = (float)row[5];
            input.X[cell - 1] = (float)row[6];
            input.X[cell] = (float)row[7];
            input.Z[cell - width] = (float)row[8];
            input.Z[cell] = (float)row[9];

            int[] adjacent = {cell - 1, cell + 1, cell - width, cell + width};
            for (int k = 0; k < adjacent.Length; k++)
            {
                float face = (float)row[6 + k];
                if (face == 0f) continue;
                int neighbour = adjacent[k];
                float stored = (float)neighbours[4 * i + k];
                input.Mask[neighbour] = 1f;
                input.Pressure[neighbour] = stored;
                input.Alpha[neighbour] = 1024f - face;
                input.Rhs[neighbour] = 1024f * stored - face * input.Pressure[cell];
            }
        }
        double[] Flow(double[] values)
        {
            var flow = (double[])input.F0.Clone();
            for (int i = 0; i < rows.Length; i++)
                for (int j = 0; j < rows.Length; j++)
                    flow[i] += input.Y[i,j] * values[j];
            return flow;
        }
        input.InitialFlow = Flow(before);
        var initialPressure = (float[])input.Pressure.Clone();
        var initialFlow = (double[])input.InitialFlow.Clone();
        GuardedPortBlock.BlockEnergyWitness rejection = null;
        try { GuardedPortBlock.SolveAffine(input); }
        catch (InvalidOperationException error)
        {
            Check(error.Message == "GuardedPortBlock: uncertified stored block energy", error.Message);
            rejection = error.Data[GuardedPortBlock.BlockEnergyWitnessKey] as GuardedPortBlock.BlockEnergyWitness;
        }
        Check(rejection != null && rejection.Width == width && rejection.Sweep == 1
            && rejection.Ports.SequenceEqual(input.Ports) && rejection.Rows.Length == rows.Length
            && rejection.Rows.Zip(rows, (a, b) => a.SequenceEqual(b)).All(equal => equal)
            && rejection.Before.SequenceEqual(before) && rejection.After.SequenceEqual(trial)
            && rejection.Neighbours.SequenceEqual(neighbours) && rejection.Lower == lower && rejection.Upper == upper,
            "strict rejection did not reproduce the captured block operands and energy interval");
        Check(input.Pressure.SequenceEqual(initialPressure) && input.InitialFlow.SequenceEqual(initialFlow),
            "strict rejection changed caller stores");

        input.DiscardPortStoreFloorTrial = true;
        var solved = GuardedPortBlock.SolveAffine(input);
        var frame = solved.Frames.Single();
        Check(frame.BlockSkippedEnergy && frame.BlockSkippedEnergyUpper == upper && frame.EnergyUpper == 0d
            && !frame.ResidualGuardUsed && frame.BlockSkipResidualBefore <= frame.BlockSkipResidualFloor
            && frame.BlockSkipResidualTrial <= frame.BlockSkipResidualFloor
            && frame.Before.SequenceEqual(before) && frame.After.SequenceEqual(before)
            && frame.Neighbours.SequenceEqual(neighbours),
            "opt-in did not discard the captured positive-energy port proposal");
        Check(solved.Pressure.SequenceEqual(initialPressure) && solved.Flow.SequenceEqual(initialFlow)
            && frame.Flow.SequenceEqual(initialFlow) && input.Pressure.SequenceEqual(initialPressure)
            && input.InitialFlow.SequenceEqual(initialFlow),
            "opt-in changed the retained pressure or flow");
        // Observe checks the trial envelope even when the retained flow is smaller.
        Check(frame.MaxPressurePa == initialPressure.Select(p => (double)p).Concat(trial).Max(Math.Abs) * input.PaPerUnit
            && frame.MaxFlowQ == initialFlow.Concat(Flow(trial)).Max(Math.Abs) / input.FPerQ,
            "port envelope omitted a retained or proposed value");
    }

    private static void CheckManufacturedTrialPressureEnvelope()
    {
        const float ulp=1f/8388608f;
        var a=new Input {Width=5,Height=5,Sweeps=1,Ports=new[]{6,8},
            Y=new[,] {{1d,-1d},{-1d,1d}},F0=new double[2],InitialFlow=new double[2],
            Pressure=new float[25],Mask=new float[25],Alpha=new float[25],Beta=new float[25],Pn=new float[25],
            Rhs=new float[25],X=new float[25],Z=new float[25],PaPerUnit=1900d,FPerQ=.101325d,
            FlowLimitQ=40d,PressureLimitPa=GuardedPortBlock.MaxPa,CertifyCombinedDominance=true,
            DiscardPortStoreFloorTrial=true};
        foreach(int c in a.Ports){a.Mask[c]=1f;a.Alpha[c]=1f;a.Pn[c]=1f;a.Pressure[c]=1f;}
        // The exact block correction is [0.51, 0.49] ULP. Float storage
        // retains [1 ULP, 0], whose upper energy bound is positive while both
        // row residuals remain at the existing storage floor.
        a.Rhs[6]=.53f*ulp;a.Rhs[8]=.47f*ulp;
        var retained=(float[])a.Pressure.Clone();
        var solved=GuardedPortBlock.SolveAffine(a);var frame=solved.Frames.Single();
        float trial=(float)(1f+ulp);
        Check(frame.BlockSkippedEnergy&&frame.Before.SequenceEqual(new[]{1d,1d})
            && frame.After.SequenceEqual(frame.Before),"manufactured pressure trial was not discarded");
        Check(trial>retained.Max(Math.Abs)&&solved.Pressure.SequenceEqual(retained),
            "manufactured discarded trial did not exceed retained pressure");
        Check(frame.MaxPressurePa==trial*a.PaPerUnit,
            "pressure diagnostic omitted manufactured discarded trial: "+frame.MaxPressurePa+" / "+trial*a.PaPerUnit);
    }
}
