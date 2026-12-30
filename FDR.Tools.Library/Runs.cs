using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FDR.Tools.Library
{
    // One operation the web runs in its own process. It's kept apart from the other runs as each FDR.exe was: it has its own
    // reporter and token, and its work creates its own operation objects with that reporter and takes the configuration it
    // needs when it starts. It runs on a thread of its own, and an exception ends only this run, which then shows it as failed.
    public sealed class Run
    {
        private readonly object sync = new();
        private readonly CancellationTokenSource tokenSource = new();
        private DateTime? finishedAt;

        internal Run(int id, Operation operation, IReadOnlyList<string> folders, IReadOnlyDictionary<string, string[]>? sentForm)
        {
            Id = id;
            Operation = operation;
            Folders = folders;
            SentForm = sentForm;
        }

        public int Id { get; }

        public Operation Operation { get; }

        // The folders the run works on, as full paths: no other run can start on them, inside them, or on a folder that contains them
        public IReadOnlyList<string> Folders { get; }

        // The fields of the page's form that started the run, for opening the page again as it was; null if it can't be
        public IReadOnlyDictionary<string, string[]>? SentForm { get; }

        public DateTime StartedAt { get; } = DateTime.Now;

        public DateTime? FinishedAt
        {
            get { lock (sync) return finishedAt; }
        }

        // Until the report has its result; the finish time is set just before, so a run that isn't running has its duration
        public bool IsRunning => Reporter.Result == RunResult.Running;

        // How long the run took, once it has finished
        public TimeSpan? Duration => FinishedAt - StartedAt;

        public MemoryReporter Reporter { get; } = new();

        // Ends when the run has finished, also when it failed (the run catches every exception)
        public Task Task { get; private set; } = Task.CompletedTask;

        // Asks the run to stop: it finishes the files in progress, then ends with what it did so far
        public void Stop() => tokenSource.Cancel();

        internal void Start(Action<IReporter, CancellationToken> work, Action<Run> finished)
        {
            Task = Task.Factory.StartNew(() =>
            {
                Exception? failure = null;
                try
                {
                    using (KeepAwake.While($"{Operation} is running"))
                        work(Reporter, tokenSource.Token);
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
                // The time first, so once the report has its result, the run's duration is known too
                lock (sync) finishedAt = DateTime.Now;
                Reporter.Finish(failure);
                finished(this);
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
    }

    // The runs the web started, kept until they're removed. Several can run at the same time, but not on the same files: a run
    // can't start on or inside a folder another run is working on, nor on a folder that contains it (e.g. a hash of D:\Photos
    // while a rename works in D:\Photos\2026).
    public sealed class Runs
    {
        private readonly object sync = new();
        private readonly List<Run> list = new();
        private int lastId = 0;
        private bool stopping = false;  // the web is shutting down

        public List<Run> GetAll()
        {
            lock (sync) return list.ToList();
        }

        public Run? Get(int id)
        {
            lock (sync) return list.Find(r => r.Id == id);
        }

        // Starts the work on its own thread, with a reporter and a token of its own. The work creates the operation objects with
        // that reporter, so nothing it uses is shared with another run. Throws an InvalidOperationException, naming the run in
        // the way, when another run works on one of the folders.
        public Run Start(Operation operation, IEnumerable<string> folders, Action<IReporter, CancellationToken> work, IReadOnlyDictionary<string, string[]>? sentForm = null)
        {
            ArgumentNullException.ThrowIfNull(folders);
            ArgumentNullException.ThrowIfNull(work);
            var fullFolders = folders.Select(f => Path.TrimEndingDirectorySeparator(Path.GetFullPath(f))).ToList();

            lock (sync)
            {
                if (stopping) throw new InvalidOperationException("The web is shutting down, so no new run can start.");

                foreach (var other in list.Where(r => r.IsRunning))
                    foreach (var folder in fullFolders)
                    {
                        var busy = other.Folders.FirstOrDefault(f => IsSameOrInside(folder, f) || IsSameOrInside(f, folder));
                        if (busy != null)
                            throw new InvalidOperationException($"The {other.Operation} run #{other.Id} is working on {busy}. Wait until it finishes, or stop it.");
                    }

                var run = new Run(++lastId, operation, fullFolders, sentForm);
                list.Add(run);
                run.Start(work, Finished);
                return run;
            }
        }

        // Asks every running run to stop, as Stop does, and returns them. New runs can start afterwards.
        public List<Run> StopAll()
        {
            List<Run> running;
            lock (sync) running = list.Where(r => r.IsRunning).ToList();
            running.ForEach(r => r.Stop());
            return running;
        }

        // When the web shuts down: stops every running run, as StopAll does, and returns them, so the web can wait until they
        // have finished the files in progress. No new run can start after this.
        public List<Run> StopForShutdown()
        {
            lock (sync) stopping = true;
            return StopAll();
        }

        // Only a finished run can be removed; a running one has to be stopped first
        public bool Remove(int id)
        {
            lock (sync) return list.RemoveAll(r => r.Id == id && !r.IsRunning) > 0;
        }

        // Removes every finished run, the running ones stay; returns how many were removed
        public int RemoveAllFinished()
        {
            lock (sync) return list.RemoveAll(r => !r.IsRunning);
        }

        private void Finished(Run run)
        {
            bool idle;
            lock (sync) idle = !list.Any(r => r.IsRunning);

            // ImageSharp keeps the memory of the images it worked with for the next ones. FDR.exe gave it back by ending, the
            // web does when no run is left. Only memory that isn't in use is released, so a run that starts meanwhile is safe.
            if (idle) SixLabors.ImageSharp.Configuration.Default.MemoryAllocator.ReleaseRetainedResources();
        }

        // Whether the folder is the root folder or inside it. Path.GetRelativePath compares the names the way the file system
        // does (on Windows ignoring the case), and a folder like "D:\Photos2" isn't inside "D:\Photos".
        private static bool IsSameOrInside(string folder, string root)
        {
            var relative = Path.GetRelativePath(root, folder);
            if (relative == ".") return true;
            if (Path.IsPathRooted(relative)) return false;  // another drive
            return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar);
        }
    }
}
