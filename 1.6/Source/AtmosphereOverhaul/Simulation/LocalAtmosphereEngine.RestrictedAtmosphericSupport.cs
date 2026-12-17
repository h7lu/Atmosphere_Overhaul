using System;
using System.Collections.Generic;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        // Read actual native arrays; never rebuild a second coupled basis.
        private RestrictedAtmosphericSupport.Decision[] ClassifyAtmosphericSupports(
            float[] physicalX, float[] physicalZ, CoupledCoarseSystem system, RestrictedAtmosphericSupport.Scratch scratch = null)
        {
            var net = Ducts;
            if (net == null || !net.Prepared)
                throw new InvalidOperationException("Missing prepared coupled operator.");
            var ports = new List<int>();
            foreach (var grille in net.Grilles) ports.Add(grille.Port); // Includes closed grilles.
            var nozzles = new List<int>();
            foreach (var pump in nozzlePumps)
            {
                nozzles.Add(pump.Inlet); nozzles.Add(pump.Outlet);
                if (pump.InletCells != null) nozzles.AddRange(pump.InletCells);
            }
            // Check that the native basis map really describes its actual groups.
            var basis = RestrictedAtmosphericSupport.Scratch.ResetBasis(Size, scratch);
            // A null system is permitted only at the actual coarse dispatch's
            // explicit skip; no coupled basis will be applied at this boundary.
            if (system != null)
            {
                for (int g = 0; g < system.Groups.Length; g++)
                    foreach (int c in system.Groups[g].Cells)
                    {
                        if ((uint)c >= (uint)Size || basis[c] >= 0)
                            throw new InvalidOperationException("Invalid native coupled group.");
                        basis[c] = g;
                    }
                if (system.GroupOf == null || system.GroupOf.Length != Size)
                    throw new InvalidOperationException("Missing native coupled group map.");
                for (int i = 0; i < Size; i++)
                    if (basis[i] != system.GroupOf[i])
                        throw new InvalidOperationException("Native coupled group map mismatch.");
            }
            return RestrictedAtmosphericSupport.Classify(Width, Height,
                ObstacleMask, RoofMask, compAlpha, compBeta, compPn, compRhs, Pressure.Read,
                FaceOpenX, FaceOpenZ, physicalX, physicalZ, chokeBaseX, chokeBaseZ,
                enclosureOf, enclosureCells, enclosureStart, enclosureCount,
                aggregateOf, aggregateCells, aggregateStart, aggregateCount, ports, nozzles, basis, scratch);
        }

    }
}
