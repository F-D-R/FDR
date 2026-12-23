using System.Collections.Concurrent;
using System.Diagnostics;
using FDR.Tools.Library;

namespace FDR.Tuning
{
    public enum CollectorState
    {
        NotStarted,
        Listing,
        Reading,
        Done,
        Stopped,
        Failed
    }

    // What the page shows of a run. Photos are the ones found, their files while the folders are listed; ToRead are new or changed; Unreadable are the ones read
    // now that couldn't be. SamplesTurned are the samples put right after it. Away is the folder that can't be reached just now, and Error why the run ended.
    public sealed record CollectorStatus(CollectorState State, int Folders, int Photos, int ToRead, int Read, int Unreadable, int SamplesTurned, IReadOnlyList<string> FoldersNotListed,
        string? Folder, string? Away, TimeSpan Elapsed, string? Error, TimeSpan? Remaining = null)
    {
        public static readonly CollectorStatus NotStarted = new(CollectorState.NotStarted, 0, 0, 0, 0, 0, 0, [], null, null, TimeSpan.Zero, null);

        public bool IsRunning => State is CollectorState.Listing or CollectorState.Reading;
    }

    // Collects the list of the library's photos, one run at a time: lists the sample folders, then reads the photos that are new or
    // changed since the last run, the newest day first, and saves each folder when it's done. The photos are only read.
    public sealed class LibraryCollector : IHostedService
    {
        // The NAS reads no more a second with more at a time
        private const int ReadsAtATime = 8;
        private const int ListingsAtATime = 12;

        private readonly object sync = new();
        private readonly ConfigService configService;
        private readonly TuningSettingsFile settingsFile;
        private readonly WorkFolder workFolder;
        private readonly Func<LibraryPhoto, string, string?, LibraryPhoto> read;
        private long startedAt;
        private TimeSpan? endedAfter = TimeSpan.Zero;
        private ProgressTime progressTime = new(0);
        private CollectorStatus status = CollectorStatus.NotStarted;
        private CancellationTokenSource? stop;
        private Task run = Task.CompletedTask;

        public LibraryCollector(ConfigService configService, TuningSettingsFile settingsFile, WorkFolder workFolder) : this(configService, settingsFile, workFolder, LibraryReader.Read)
        {
        }

        internal LibraryCollector(ConfigService configService, TuningSettingsFile settingsFile, WorkFolder workFolder, Func<LibraryPhoto, string, string?, LibraryPhoto> read)
        {
            this.configService = configService;
            this.settingsFile = settingsFile;
            this.workFolder = workFolder;
            this.read = read;
        }

        // Between the tries of a file the network failed on, and how long a sample folder that can't be reached is waited for
        internal IReadOnlyList<TimeSpan> Pauses { get; init; } = [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2)];

        internal TimeSpan AwayPause { get; init; } = TimeSpan.FromSeconds(10);

        internal TimeSpan LongestAway { get; init; } = TimeSpan.FromMinutes(10);

        internal TimeProvider Clock { get; init; } = TimeProvider.System;

        private TimeSpan Elapsed => endedAfter ?? Clock.GetElapsedTime(startedAt);

        public CollectorStatus Status
        {
            get
            {
                lock (sync) return status with { Elapsed = Elapsed, Remaining = status.State == CollectorState.Reading ? progressTime.Remaining(status.ToRead, Elapsed) : null };
            }
        }

        // The run, ended or not; it never fails, as its error is in the status
        internal Task Running
        {
            get
            {
                lock (sync) return run;
            }
        }

        // Does nothing while one is running
        public void Start()
        {
            lock (sync)
            {
                if (status.IsRunning) return;
                status = CollectorStatus.NotStarted with { State = CollectorState.Listing };
                StartTheTime();
                stop = new CancellationTokenSource();
                var token = stop.Token;
                run = Task.Run(() => RunToItsEnd(token));
            }
        }

        // What's read is saved, so the next run goes on from there
        public void Stop()
        {
            lock (sync) stop?.Cancel();
        }

        Task IHostedService.StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        Task IHostedService.StopAsync(CancellationToken cancellationToken)
        {
            Stop();
            return Running.WaitAsync(cancellationToken);
        }

        private void RunToItsEnd(CancellationToken token)
        {
            using var awake = KeepAwake.While("The reading of the photo library is running");
            try
            {
                Run(token);
                End(CollectorState.Done, null);
            }
            catch (OperationCanceledException)
            {
                End(CollectorState.Stopped, null);
            }
            catch (Exception exception)
            {
                End(CollectorState.Failed, exception.Message);
            }
        }

        private void End(CollectorState state, string? error)
        {
            lock (sync)
            {
                endedAfter = Elapsed;
                status = status with { State = state, Folder = null, Away = null, Error = error };
            }
        }

        // Called under the lock
        private void StartTheTime()
        {
            startedAt = Clock.GetTimestamp();
            endedAfter = null;
        }

        private void Change(Func<CollectorStatus, CollectorStatus> change)
        {
            lock (sync) status = change(status);
        }

        private void Run(CancellationToken token)
        {
            var configurations = configService.Current;
            var settings = settingsFile.Load().Settings;
            var (workFolderError, sampleFolderErrors) = TuningFolders.ErrorsOf(configurations, settings);
            if ((workFolderError ?? sampleFolderErrors.Values.FirstOrDefault()) is { } error) throw new InvalidDataException(error);
            if (settings.SampleFolders.Count == 0) throw new InvalidDataException("Choose the sample folders on the Settings page first.");
            var list = workFolder.OpenLibrary()!;
            var workFolderPath = list.WorkFolderPath;

            var found = FoldersIn(settings.SampleFolders.Select(folder => TuningFolders.SampleFolderOf(configurations, folder.Folder).Path!).ToList(), JpgAndRawFolders.Of(configurations), token);
            var library = list.Load();
            var toDo = new List<(string Folder, ListedFolder Listed, Dictionary<string, LibraryPhoto> Known)>();
            var names = new HashSet<string>(PhotoLibrary.FolderComparer);
            var toRead = 0;
            foreach (var listed in found)
            {
                var folder = configurations.FolderWrittenWithVariable(listed.Path, null).Replace(Path.DirectorySeparatorChar, '/');
                names.Add(folder);
                var listedBefore = library.Folders.GetValueOrDefault(folder);
                var before = listedBefore?.Photos ?? [];
                var beforeByName = before.ToDictionary(photo => photo.Name, StringComparer.Ordinal);
                var known = listed.Photos.Where(photo => beforeByName.TryGetValue(photo.Photo.Name, out var one) && IsAsBefore(one, photo.Photo) && !LibraryReader.IsOutdated(listedBefore!.Version, one)).ToDictionary(photo => photo.Photo.Name, photo => beforeByName[photo.Photo.Name], StringComparer.Ordinal);
                if (known.Count == listed.Photos.Count && known.Count == before.Count) continue;
                toDo.Add((folder, listed, known));
                toRead += listed.Photos.Count - known.Count;
            }
            // Only when it's sure they are gone, not just out of reach
            if (names.Count > 0 && Status.FoldersNotListed.Count == 0)
                foreach (var gone in library.Folders.Keys.Where(folder => !names.Contains(folder)).ToList())
                    Patiently(workFolderPath, () => list.Save(new LibraryFolder(gone, DateTime.Now, [])), token);

            Change(status =>
            {
                StartTheTime();
                progressTime = new ProgressTime(0);
                return status with { State = CollectorState.Reading, ToRead = toRead };
            });
            foreach (var (folder, listed, known) in toDo)
            {
                token.ThrowIfCancellationRequested();
                Change(status => status with { Folder = folder });
                ReadFolder(list, workFolderPath, folder, listed, known, token);
            }
            Patiently(workFolderPath, list.Tidy, token);
            Change(status => status with { Folder = null });
            TurnSamples(configurations, workFolder.Open()!, list.Load(), token);
        }

        // One that can't be is tried again by the next run
        private void TurnSamples(AppConfig configurations, SampleStore store, PhotoLibrary library, CancellationToken token)
        {
            var toTurn = SampleTurner.Find(Patiently(store.WorkFolderPath, store.Load, token), library);
            Parallel.ForEach(toTurn, new ParallelOptions() { MaxDegreeOfParallelism = ReadsAtATime, CancellationToken = token }, one =>
            {
                try
                {
                    var path = Path.GetFullPath(Path.Combine(configurations.FillInVariables(one.Photo.FolderOfFile), one.Photo.FileName));
                    if (Patiently(Path.GetDirectoryName(path)!, () => SampleTurner.Turn(store, one.Sample, one.Photo, path), token)) Change(status => status with { SamplesTurned = status.SamplesTurned + 1 });
                }
                catch (Exception exception) when (exception is not (OperationCanceledException or LibraryAwayException))
                {
                }
            });
        }

        // Unreadable ones are tried again
        private static bool IsAsBefore(LibraryPhoto before, LibraryPhoto now) =>
            before.Error == null && before.Length == now.Length && before.Changed == now.Changed && before.HasJpg == now.HasJpg;

        // Folders in a sample folder that's in another one are found once
        private IReadOnlyList<ListedFolder> FoldersIn(IReadOnlyList<string> sampleFolderPaths, JpgAndRawFolders folders, CancellationToken token)
        {
            var listed = new ConcurrentDictionary<string, (DirectoryInfo Folder, IReadOnlyList<FileInfo> Photos)>(PhotoLibrary.FolderComparer);
            var options = new ParallelOptions() { MaxDegreeOfParallelism = ListingsAtATime, CancellationToken = token };
            foreach (var sampleFolderPath in sampleFolderPaths)
                for (IReadOnlyList<DirectoryInfo> level = [new DirectoryInfo(sampleFolderPath)]; level.Count > 0;)
                {
                    var subfolders = new ConcurrentBag<DirectoryInfo>();
                    Parallel.ForEach(level, options, folder =>
                    {
                        try
                        {
                            var (photos, found) = Patiently(sampleFolderPath, () => LibraryFiles.In(folder), token);
                            foreach (var subfolder in found) subfolders.Add(subfolder);
                            if (photos.Count > 0) listed.TryAdd(folder.FullName, (folder, photos));
                            Change(status => status with { Folders = status.Folders + 1, Photos = status.Photos + photos.Count });
                        }
                        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && exception is not LibraryAwayException)
                        {
                            Change(status => status with { FoldersNotListed = [.. status.FoldersNotListed, $"{folder.FullName}: {exception.Message}"] });
                        }
                    });
                    level = subfolders.ToList();
                }
            var photoFolders = LibraryFiles.FoldersOf(listed.Values, folders);
            Change(status => status with { Folders = photoFolders.Count, Photos = photoFolders.Sum(folder => folder.Photos.Count) });
            return photoFolders;
        }

        // What's read of it is saved, also when the run is stopped in the middle; the rest is new to the next one
        private void ReadFolder(LibraryList list, string workFolderPath, string folder, ListedFolder listed, Dictionary<string, LibraryPhoto> known, CancellationToken token)
        {
            var photos = new ConcurrentDictionary<string, LibraryPhoto>(known, StringComparer.Ordinal);
            try
            {
                Parallel.ForEach(listed.Photos.Where(photo => !known.ContainsKey(photo.Photo.Name)), new ParallelOptions() { MaxDegreeOfParallelism = ReadsAtATime, CancellationToken = token }, photo =>
                {
                    if (ReadPhoto(listed, photo, token) is { } one) photos[one.Name] = one;
                });
            }
            catch (AggregateException exception)
            {
                throw exception.InnerExceptions[0];
            }
            finally
            {
                Patiently(workFolderPath, () => list.Save(new LibraryFolder(folder, DateTime.Now, photos.Values.OrderBy(photo => photo.Name, StringComparer.Ordinal).ToList(), LibraryReader.Version)), CancellationToken.None);
            }
        }

        // Null when it was deleted meanwhile. Whatever else is wrong with it is its own error: one photo doesn't end a night's run.
        private LibraryPhoto? ReadPhoto(ListedFolder folder, ListedPhoto listed, CancellationToken token)
        {
            LibraryPhoto? photo;
            try
            {
                photo = Patiently(folder.Path, () => read(listed.Photo, listed.Path, listed.JpgPath), token);
            }
            catch (Exception exception) when (exception is not (OperationCanceledException or LibraryAwayException))
            {
                photo = File.Exists(listed.Path) ? listed.Photo with { Error = exception.Message } : null;
            }
            Change(status =>
            {
                progressTime.Add(Elapsed, status.Read + 1);
                return status with { Read = status.Read + 1, Unreadable = status.Unreadable + (photo?.Error != null ? 1 : 0) };
            });
            return photo;
        }

        private void Patiently(string folderPath, System.Action action, CancellationToken token) => Patiently(folderPath, () => { action(); return true; }, token);

        // A network drive fails now and then, for a moment or, when it's restarted, for minutes: then it's waited for
        private T Patiently<T>(string folderPath, Func<T> action, CancellationToken token)
        {
            for (var tries = 0; ; tries++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    return action();
                }
                catch (IOException exception)
                {
                    if (WasAway(folderPath, token)) tries = -1;
                    else if (tries >= Pauses.Count || exception is FileNotFoundException or DirectoryNotFoundException) throw;
                    else token.WaitHandle.WaitOne(Pauses[tries]);
                }
            }
        }

        // Waits until the folder is there again; false if it was there all the time
        private bool WasAway(string folderPath, CancellationToken token)
        {
            if (Directory.Exists(folderPath)) return false;
            var away = Stopwatch.StartNew();
            Change(status => status with { Away = folderPath });
            while (!Directory.Exists(folderPath))
            {
                if (away.Elapsed >= LongestAway) throw new LibraryAwayException($"{folderPath} couldn't be reached for {Common.GetTimeString(LongestAway)}. What was read is kept: start it again when the folder is there.");
                token.WaitHandle.WaitOne(AwayPause);
                token.ThrowIfCancellationRequested();
            }
            Change(status => status with { Away = null });
            return true;
        }

        private sealed class LibraryAwayException(string message) : IOException(message);
    }
}
