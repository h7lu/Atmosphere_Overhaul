namespace AtmosphereOverhaul.Simulation.Global
{
    public sealed class GlobalForecastReader
    {
        private readonly GlobalForecastRingBuffer frames;
        private GlobalAtmosphereFrame publishedFrame;
        private int publicationVersion;

        private GlobalAtmosphereFrame previewFrame;
        private int displayVersion;

                public GlobalAtmosphereFrame DisplayFrame
        {
            get { return previewFrame ?? publishedFrame; }
        }

        public bool Previewing
        {
            get { return previewFrame != null; }
        }

                public int DisplayVersion
        {
            get { return displayVersion; }
        }

        public void SetPreviewFrame(GlobalAtmosphereFrame frame)
        {
            if (ReferenceEquals(frame, publishedFrame)) frame = null;
            if (ReferenceEquals(previewFrame, frame)) return;
            previewFrame = frame;
            displayVersion++;
        }

        public bool TrySampleDisplayTile(int tileId, out GlobalAtmosphereSample sample)
        {
            GlobalAtmosphereFrame frame = DisplayFrame;
            if (frame != null && frame.IsValidTile(tileId))
            {
                sample = frame.Sample(tileId);
                return true;
            }

            sample = default(GlobalAtmosphereSample);
            return false;
        }

        public GlobalForecastReader(GlobalForecastRingBuffer frames)
        {
            this.frames = frames;
        }

        public GlobalAtmosphereFrame PublishedFrame
        {
            get { return publishedFrame; }
        }

        public void SetPublishedFrame(GlobalAtmosphereFrame frame, bool forceRefresh = false)
        {
            if (!forceRefresh && ReferenceEquals(publishedFrame, frame))
            {
                return;
            }

            publishedFrame = frame;
            publicationVersion++;
            displayVersion++;
        }

        public bool TryGetFrameForTick(int tick, out GlobalAtmosphereFrame frame)
        {
            if (frames == null)
            {
                frame = null;
                return false;
            }

            return frames.TryGetFrameForTick(tick, out frame);
        }

        public bool TrySampleTile(int tick, int tileId, out GlobalAtmosphereSample sample)
        {
            GlobalAtmosphereFrame frame;
            if (TryGetFrameForTick(tick, out frame) && frame.IsValidTile(tileId))
            {
                sample = frame.Sample(tileId);
                return true;
            }

            sample = default(GlobalAtmosphereSample);
            return false;
        }

        public bool TryGetLowerTemperature(int tick, int tileId, out float celsius)
        {
            GlobalAtmosphereFrame frame;
            if (TryGetFrameForTick(tick, out frame) && frame.IsValidTile(tileId))
            {
                celsius = GlobalQuantization.DecodeLowerTemperature(frame.LowerTemperature[tileId]);
                return true;
            }

            celsius = 0f;
            return false;
        }
    }
}
