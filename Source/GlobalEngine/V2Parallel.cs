using System.Threading;
using System.Runtime.ExceptionServices;

namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal static class V2Parallel
    {
        public static int WorkerCount = Math.Max(1, Math.Min(8, Environment.ProcessorCount - 2));

        private const int ChunksPerWorker = 16;
        private static void RunChunks(int count, int workers, Action<int> body)
        {
            int chunks = Math.Min(count, workers * ChunksPerWorker), size = (count + chunks - 1) / chunks, next = -1;
            Parallel.For(0, workers, new ParallelOptions { MaxDegreeOfParallelism = workers }, w =>
            {
                int k;
                while ((k = Interlocked.Increment(ref next)) < chunks)
                {
                    int end = Math.Min(count, (k + 1) * size);
                    for (int i = k * size; i < end; i++) body(i);
                }
            });
        }

        public static void For(int count, Action<int> body)
        {
            int workers = WorkerCount;
            if (workers <= 1 || count < 4096)
            { for (int i = 0; i < count; i++) body(i); return; }
            try
            {
                RunChunks(count, workers, body);
            }
            catch (AggregateException aggregate) when (aggregate.Flatten().InnerExceptions.Count == 1)
            { ExceptionDispatchInfo.Capture(aggregate.Flatten().InnerExceptions[0]).Throw(); }
        }
    }
}
