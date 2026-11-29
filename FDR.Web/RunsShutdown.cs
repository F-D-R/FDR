using FDR.Tools.Library;

namespace FDR.Web
{
    // When the web shuts down (Ctrl+C in its console), the running runs stop as with their Stop button: they finish the files in
    // progress, so no half-written photo, resized image or hash file is left behind. The web waits for them, at most for the
    // host's shutdown time (30 seconds by default); after that the process ends and takes the runs with it. Started by
    // "fdr -web", a second Ctrl+C stops the web at once.
    public sealed class RunsShutdown : IHostedService
    {
        private readonly Runs runs;
        private readonly ILogger<RunsShutdown> logger;

        public RunsShutdown(Runs runs, ILogger<RunsShutdown> logger)
        {
            this.runs = runs;
            this.logger = logger;
        }

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            var stopping = runs.StopForShutdown();
            if (stopping.Count == 0) return;

            logger.LogInformation("Stopping {Count} run(s) after the files in progress...", stopping.Count);
            try
            {
                await Task.WhenAll(stopping.Select(r => r.Task)).WaitAsync(cancellationToken);
                logger.LogInformation("The runs have stopped.");
            }
            catch (OperationCanceledException)
            {
                logger.LogWarning("The runs didn't stop within the shutdown time, so the files they were working on may be incomplete.");
            }
        }
    }
}
