using System;
using System.Linq;

// Exercise the Legacy mask reconciliation with one door between two air cells.
partial class Mask
{
    const int Width=5, Height=3, Size=Width*Height;
    sealed class Grid<T>
    {
        internal readonly T[] Read=new T[Size], Write=new T[Size], Snapshot=new T[Size];
    }
    readonly Grid<float> Temperature=new Grid<float>(), Moisture=new Grid<float>(), Mist=new Grid<float>(),
        VelocityX=new Grid<float>(), VelocityZ=new Grid<float>();
    readonly Grid<byte> Oxygen=new Grid<byte>();
    readonly float[] ObstacleMask=new float[Size], StoredPressurePa=new float[Size],
        oxygenResidual=new float[Size], localRainfall=new float[Size];
    static float ClampTemperature(float t) => t;
    static class LocalAtmosphereSettings { internal const int DefaultOxygenPercent=21; }
    static class Mathf
    {
        public static float Abs(float value) => Math.Abs(value);
        public static float Max(float a,float b) => Math.Max(a,b);
        public static int Clamp(int v,int lo,int hi) => Math.Clamp(v,lo,hi);
        public static int RoundToInt(float v) => (int)Math.Round(v);
    }

    // Sum only active air. Inactive pressure and vapor can remain in backing
    // arrays. Use the map temperature receipt weight from 172 for diagnostics.
    double[] Content(int i)
    {
        double w=5*Math.Max(1000d,100000d+StoredPressurePa[i])/101325d;
        return new[]{w,w*Temperature.Read[i],w*Moisture.Read[i],w*Mist.Read[i],w*Oxygen.Read[i]};
    }

    double[][] Snapshot()
    {
        return Enumerable.Range(0,Size).Select(i=>ObstacleMask[i]>0 ? Content(i) : new double[5]).ToArray();
    }

    static bool Explained(double[][] before,double[][] after,int changed,double[] signed)
    {
        for(int k=0;k<signed.Length;k++)
        {
            if(!double.IsFinite(signed[k])) return false;
            for(int i=0;i<Size;i++)
                if(i!=changed && before[i][k]!=after[i][k]) return false;
            double delta=after.Sum(v=>v[k])-before.Sum(v=>v[k]);
            if(!double.IsFinite(delta) || Math.Abs(delta-signed[k])>1e-10) return false;
        }
        return true;
    }

    void Audit()
    {
        for(int i=6;i<=8;i++) ObstacleMask[i]=1;
        StoredPressurePa[6]=100;
        StoredPressurePa[7]=400;
        StoredPressurePa[8]=-100;
        Temperature.Read[6]=16; Temperature.Read[7]=30; Temperature.Read[8]=24;
        Moisture.Read[6]=2; Moisture.Read[7]=9; Moisture.Read[8]=4;
        Mist.Read[6]=1; Mist.Read[7]=4; Mist.Read[8]=3;
        Oxygen.Read[6]=18; Oxygen.Read[7]=15; Oxygen.Read[8]=22;
        double[] removed=null, added=null;
        for(int cycle=0;cycle<3;cycle++)
        {
            var before=Snapshot();
            removed=before[7].Select(v=>-v).ToArray();
            ObstacleMask[7]=0;
            SetBlockedCellsToAmbient(20);
            var closed=Snapshot();
            if(!Explained(before,closed,7,removed) || Temperature.Read[7]!=20 ||
                Mist.Read[7]!=0 || Oxygen.Read[7]!=21) throw new Exception("unexplained closure");
            var old=(float[])ObstacleMask.Clone();
            ObstacleMask[7]=1;
            ReconcileOpenedCells(old);
            double w=5*100000d/101325d;
            added=new[]{w,20*w,3*w,2*w,20*w};
            var opened=Snapshot();
            if(!Explained(closed,opened,7,added) || (cycle>0 && !Explained(before,opened,7,new double[5])))
                throw new Exception("unexplained opening");
            if(cycle==0)
            {
                Console.WriteLine("removed "+string.Join(",",removed)+" added "+string.Join(",",added));
                // Opposing weighted errors cancel globally.
                opened[6][3]+=1;
                opened[8][3]-=1;
                if(Explained(closed,opened,7,added)) throw new Exception("hidden neighbor mutation");
            }
        }
        // Without an open donor Legacy leaves stale backing values in place.
        Array.Clear(ObstacleMask);
        SetBlockedCellsToAmbient(20);
        var empty=(float[])ObstacleMask.Clone();
        Moisture.Read[7]=9;
        StoredPressurePa[7]=400;
        ObstacleMask[7]=1;
        ReconcileOpenedCells(empty);
        if(Moisture.Read[7]!=9 || StoredPressurePa[7]!=400) throw new Exception("isolated opening");
        Console.WriteLine("PASS three reset ledgers, opposite neighbor errors detected, isolated stale fields witnessed");
    }

    readonly float[] FaceOpenX=new float[Size], FaceOpenZ=new float[Size];
    readonly Grid<float> Pressure=new Grid<float>();

    void VentOperator()
    {
        Vents = new VentCells {Count=1, Cell=new[]{7}, AxisX=new[]{true}, Limit=new[]{10f},
            Face=new[]{6,7}, Conductance=new[]{VentInitialConductance,VentInitialConductance}};
        FaceOpenX[6]=FaceOpenX[7]=1;
        Pressure.Read[6]=20;
        UpdateVentConductance(1);
        ApplyVentConductance();
        if(FaceOpenX[6]!=.5f || FaceOpenX[7]!=1) throw new Exception("unequal live vent faces");
        Vents.Conductance=new[]{VentInitialConductance,VentInitialConductance};
        ApplyVentConductance();
        if(FaceOpenX[6]!=.01f || FaceOpenX[7]!=.01f) throw new Exception("missing vent history witness");
        Console.WriteLine("Vent reload without history changes first pressure faces from .5/1 to .01/.01");
    }

    internal void Run()
    {
        new Mask().VentOperator();
        CheckVentHistory();
        ObstacleMask[6]=ObstacleMask[7]=ObstacleMask[8]=1;
        Mist.Read[6]=1;
        Mist.Read[7]=4;
        Mist.Read[8]=3;
        new Mask().Audit();
        float initial=Mist.Read.Sum();
        ObstacleMask[7]=0;
        SetBlockedCellsToAmbient(20);
        float closed=Mist.Read.Sum();
        var old=(float[])ObstacleMask.Clone();
        ObstacleMask[7]=1;
        ReconcileOpenedCells(old);
        if(initial!=8 || closed!=4 || Mist.Read[7]!=2 || Mist.Read.Sum()!=6 ||
            Mist.Write[7]!=2 || Mist.Snapshot[7]!=2 || Mist.Read[6]!=1 || Mist.Read[8]!=3)
            throw new Exception("mask storage witness");
        Console.WriteLine($"equal-cell mist sum {initial} closed {closed} reopened {Mist.Read.Sum()}");
    }
}
