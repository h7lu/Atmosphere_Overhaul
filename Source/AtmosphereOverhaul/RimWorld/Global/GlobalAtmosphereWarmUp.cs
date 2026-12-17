using System.Diagnostics;
using System.Threading;
using AtmosphereOverhaul.Simulation.Global;
using Verse;

namespace AtmosphereOverhaul.RimWorld.Global
{

    public sealed partial class GlobalAtmosphereWorldComponent
    {
        private const int WarmUpFutureFrames = 1;
        private const double WarmUpTimeoutSeconds = 600;

        private void QueueWeatherWarmUp()
        {
            LongEventHandler.QueueLongEvent(WarmUpForecast, "AtmosphereOverhaul_PreparingWeather", true, null);
        }

        private void WarmUpForecast()
        {
            EnsureInitialized();
            EnsureSurfaceLayer();
            if (scheduler == null || reader == null || Find.TickManager == null) return;
            var clock = Stopwatch.StartNew();
            int tick = Find.TickManager.TicksGame;
            int frameTick = GlobalClimateConstants.FrameStartTick(tick);
            while (clock.Elapsed.TotalSeconds < WarmUpTimeoutSeconds)
            {
                if (scheduler.WorkerFailure != null) return;
                scheduler.Pump(tick, clock.Elapsed.TotalSeconds, 60f, true);
                if (scheduler.TryPromoteDisplayFrame(tick, out GlobalAtmosphereFrame display)) reader.SetPublishedFrame(display);
                else if (display != null) reader.SetPublishedFrame(display);
                GlobalAtmosphereFrame published = reader.PublishedFrame;
                bool current = published != null && published.FrameTick == frameTick;
                if (current && scheduler.FutureReserveCount >= WarmUpFutureFrames) return;
                LongEventHandler.SetCurrentEventText(("AtmosphereOverhaul_PreparingWeather".Translate() + "\n"
                    + (current ? "AtmosphereOverhaul_PreparingWeatherForecast".Translate() : "AtmosphereOverhaul_PreparingWeatherNow".Translate())
                    + " (" + ((int)clock.Elapsed.TotalSeconds) + " s)"));
                Thread.Sleep(100);
            }
        }
    }
}
