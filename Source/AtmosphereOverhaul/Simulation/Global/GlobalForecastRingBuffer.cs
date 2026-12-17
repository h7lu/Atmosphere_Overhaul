namespace AtmosphereOverhaul.Simulation.Global
{
    public sealed class GlobalForecastRingBuffer
    {
        private readonly GlobalAtmosphereFrame[] frames;

        public GlobalForecastRingBuffer(int capacityFrames)
        {
            frames = new GlobalAtmosphereFrame[capacityFrames];
        }

        public void Clear()
        {
            for (int i = 0; i < frames.Length; i++)
            {
                frames[i] = null;
            }
        }

        public void DiscardBefore(int frameTick)
        {
            for (int i = 0; i < frames.Length; i++)
            {
                GlobalAtmosphereFrame frame = frames[i];
                if (frame != null && frame.FrameTick < frameTick)
                {
                    frames[i] = null;
                }
            }
        }

        public int DiscardAfter(int frameTick)
        {
            int dropped = 0;
            for (int i = 0; i < frames.Length; i++)
            {
                GlobalAtmosphereFrame frame = frames[i];
                if (frame != null && frame.FrameTick > frameTick)
                {
                    frames[i] = null;
                    dropped++;
                }
            }

            return dropped;
        }

        public void KeepOnly(GlobalAtmosphereFrame retainedFrame)
        {
            Clear();
            Publish(retainedFrame);
        }

        public int CountFutureFrames(int publishedFrameTick, int maxFrames)
        {
            int count = 0;
            for (int offset = 1; offset <= maxFrames; offset++)
            {
                GlobalAtmosphereFrame frame;
                int frameIndex = GlobalClimateConstants.FrameIndexForTick(publishedFrameTick) + offset;
                if (!TryGetFrameForIndex(frameIndex, out frame))
                {
                    break;
                }

                count++;
            }

            return count;
        }

        public void Publish(GlobalAtmosphereFrame frame)
        {
            if (frame == null || frames.Length == 0)
            {
                return;
            }

            frames[SlotForFrameIndex(frame.FrameIndex)] = frame;
        }

        public GlobalAtmosphereFrame TakeOrCreateFrame(int frameTick, int tileCount)
        {
            int frameIndex = GlobalClimateConstants.FrameIndexForTick(frameTick);
            int slot = SlotForFrameIndex(frameIndex);
            frames[slot] = null;

            return new GlobalAtmosphereFrame(frameTick, tileCount);
        }

        public bool TryGetFrameForTick(int tick, out GlobalAtmosphereFrame frame)
        {
            int frameTick = GlobalClimateConstants.FrameStartTick(tick);
            int frameIndex = GlobalClimateConstants.FrameIndexForTick(frameTick);
            if (TryGetFrameForIndex(frameIndex, out frame))
            {
                return true;
            }

            frame = null;
            return false;
        }

        public bool TryGetLatestFrameBefore(int tick, out GlobalAtmosphereFrame frame)
        {
            int targetFrameTick = GlobalClimateConstants.FrameStartTick(tick);
            GlobalAtmosphereFrame bestFrame = null;
            int bestTick = int.MinValue;
            for (int i = 0; i < frames.Length; i++)
            {
                GlobalAtmosphereFrame candidate = frames[i];
                if (candidate == null || candidate.FrameTick >= targetFrameTick)
                {
                    continue;
                }

                if (candidate.FrameTick > bestTick)
                {
                    bestTick = candidate.FrameTick;
                    bestFrame = candidate;
                }
            }

            frame = bestFrame;
            return frame != null;
        }

        public bool TryGetFrameForIndex(int frameIndex, out GlobalAtmosphereFrame frame)
        {
            if (frames.Length == 0)
            {
                frame = null;
                return false;
            }

            frame = frames[SlotForFrameIndex(frameIndex)];
            if (frame != null && frame.FrameIndex == frameIndex)
            {
                return true;
            }

            frame = null;
            return false;
        }

        public bool ContainsFrameTick(int frameTick)
        {
            GlobalAtmosphereFrame frame;
            return TryGetFrameForTick(frameTick, out frame);
        }

        private int SlotForFrameIndex(int frameIndex)
        {
            int slot = frameIndex % frames.Length;
            if (slot < 0)
            {
                slot += frames.Length;
            }

            return slot;
        }
    }
}
