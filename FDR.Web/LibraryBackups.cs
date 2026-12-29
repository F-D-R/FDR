using FDR.Tools.Library;
using FDR.Web.Shared;

namespace FDR.Web
{
    // Makes the backup of the photo library when it's needed, beside the pages: when the web starts, in case one was missed, after a
    // save if the last one is older than a day, and before the web quits, within the host's shutdown time (see RunsShutdown)
    public sealed class LibraryBackups : IHostedService
    {
        private readonly ConfigService configService;
        private readonly LibraryChanges changes;
        private readonly ILogger<LibraryBackups> logger;
        private readonly CancellationTokenSource stopping = new();
        private readonly object sync = new();
        private Task making = Task.CompletedTask;

        public LibraryBackups(ConfigService configService, LibraryChanges changes, ILogger<LibraryBackups> logger)
        {
            this.configService = configService;
            this.changes = changes;
            this.logger = logger;
        }

        public bool IsBeingMade
        {
            get
            {
                lock (sync) return !making.IsCompleted;
            }
        }

        // If it's needed, e.g. as the folder was changed
        public void Make() => Start(_ => true, false);

        // The backup of another library, which the user doesn't need
        public void ReplaceAnother() => Start(_ => true, true);

        public Task StartAsync(CancellationToken cancellationToken)
        {
            changes.Changed += MakeAfterASave;
            // Waited for, as any page would open the library
            Make(backup => backup.MakeBeforeTheStructureChanges(Tell, stopping.Token));
            Make();
            return Task.CompletedTask;
        }

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            changes.Changed -= MakeAfterASave;
            var last = Start(Tell, false);
            using var giveUp = cancellationToken.Register(stopping.Cancel);
            try
            {
                await last.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                logger.LogWarning("The backup of the photo library wasn't done within the shutdown time. It's made when the web starts again.");
            }
        }

        // The user waits for it
        private bool Tell(LibraryBackupState state)
        {
            logger.LogInformation("Making the backup of the photo library...");
            return true;
        }

        private void MakeAfterASave() => Start(LibraryBackup.IsDueAfterASave, false);

        // One after the other
        private Task Start(Predicate<LibraryBackupState> isDue, bool withReplacingAnother)
        {
            lock (sync) return making = making.ContinueWith(_ => Make(backup => backup.Make(isDue, withReplacingAnother, stopping.Token)), CancellationToken.None, TaskContinuationOptions.LongRunning, TaskScheduler.Default);
        }

        private void Make(Action<LibraryBackup> make)
        {
            try
            {
                if (configService.LibraryBackup is { } backup) make(backup);
            }
            // The pages show it too
            catch (Exception exception) when (exception.IsOfTheLibraryOrTheSettings())
            {
                logger.LogWarning("The backup of the photo library couldn't be made: {Error}", exception.Message);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }
}
