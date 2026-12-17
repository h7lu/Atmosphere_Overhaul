namespace AtmosphereOverhaul.Simulation.Global
{

    public sealed class GlobalWeatherClockGate
    {
        public const int ResumeFutureFrames = 3;
        public bool OwnsPause { get; private set; }
        public int ResumeSpeed { get; private set; }
        public int RequiredTick { get; private set; }

        public void Wait(int requiredTick, int currentSpeed)
        {
            RequiredTick = requiredTick;
            if (currentSpeed <= 0) return;
            ResumeSpeed = currentSpeed;
            OwnsPause = true;
        }

        public void UserChangedSpeed(int speed)
        {
            if (!OwnsPause) return;
            if (speed == 0) OwnsPause = false;
            else ResumeSpeed = speed;
        }

        public bool TryResume(int contiguousReadyFrames, bool producerStopped, out int speed)
        {
            speed = ResumeSpeed;
            if (!OwnsPause || producerStopped || contiguousReadyFrames < 1 + ResumeFutureFrames) return false;
            OwnsPause = false;
            return true;
        }
    }
}
