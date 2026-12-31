using FDR.Tools.Library;
using SixLabors.ImageSharp;

namespace FDR.Tuning
{
    // Measures the eyes the user marked, for the results. Each needs its whole photo.
    public sealed class MarkedEyeMeasurer
    {
        // So the page can tell how far it is
        public const int MostAtOnce = 12;

        // Each takes a whole photo in the memory
        private const int SideBySide = 3;

        private readonly WorkFolder workFolder;
        private readonly SemaphoreSlim oneRequest = new(1);

        public MarkedEyeMeasurer(WorkFolder workFolder)
        {
            this.workFolder = workFolder;
        }

        internal static IReadOnlyList<EyeToJudge> MissingOf(SampleStore store)
        {
            var measured = store.MarkedEyes.Load();
            return SharpnessResults.JudgedOf(store.Load()).Where(eye => MarkedEye.LineOf(eye) is { } line && !measured.ContainsKey((eye.Photo.Id, line))).ToList();
        }

        // Up to MostAtOnce of them: how many are left. An InvalidDataException if none could be measured, though some are left.
        public async Task<int> MeasureMore(CancellationToken token)
        {
            await oneRequest.WaitAsync(token);
            try
            {
                if (workFolder.Open() is not { } store) return 0;
                using var awake = KeepAwake.While("The marked eyes are being measured");
                var missing = MissingOf(store);
                var measured = 0;
                var errors = new List<InvalidDataException>();
                foreach (var some in missing.Chunk(SideBySide))
                {
                    if (measured >= MostAtOnce) break;
                    var outcomes = await Task.WhenAll(some.Select(eye => Task.Run(() => Measure(store, eye), token)));
                    measured += outcomes.Count(error => error == null);
                    errors.AddRange(outcomes.OfType<InvalidDataException>());
                }
                if (measured == 0 && errors.Count > 0) throw errors[0];
                return missing.Count - measured;
            }
            finally
            {
                oneRequest.Release();
            }
        }

        // Null, or why it couldn't be
        private static InvalidDataException? Measure(SampleStore store, EyeToJudge eye)
        {
            try
            {
                store.MarkedEyes.Add(MarkedEye.Of(store, eye));
                return null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ImageFormatException or MetadataExtractor.ImageProcessingException)
            {
                return new InvalidDataException($"The copy of {eye.Photo.Name} can't be read: {exception.Message}", exception);
            }
        }
    }
}
