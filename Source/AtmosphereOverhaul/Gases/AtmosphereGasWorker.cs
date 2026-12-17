using Verse;

namespace AtmosphereOverhaul.Gases
{
    public abstract class AtmosphereGasWorker
    {
        public AtmosphereGasDef Def { get; internal set; }

        public virtual int TickInterval
        {
            get { return 1; }
        }

        public virtual void OnMapInit(AtmosphereGasWorkerContext context, AtmosphereGasState gasState)
        {
        }

        public virtual void BeforeTransport(AtmosphereGasWorkerContext context, AtmosphereGasState gasState)
        {
        }

        public virtual void AfterTransport(AtmosphereGasWorkerContext context, AtmosphereGasState gasState)
        {
        }

        public virtual void TickRareEffects(AtmosphereGasWorkerContext context, AtmosphereGasState gasState)
        {
        }

        public virtual void OnDensityApplied(AtmosphereGasWorkerContext context, AtmosphereGasState gasState, IntVec3 cell, float amount)
        {
        }
    }
}
