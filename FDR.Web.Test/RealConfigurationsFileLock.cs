using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // Guard 1: while the tests run, the user's real configurations file and its backup are held open for reading only, so
    // Windows refuses any program to write, replace or delete them, should a test's web ever reach them (guard 2 is in
    // WebTestBase). The place is written out here rather than taken from ConfigService, as the guard mustn't depend on the code
    // it guards. Linux doesn't stop the writes this way, so there guard 2 protects alone.
    [SetUpFixture]
    public sealed class RealConfigurationsFileLock
    {
        private readonly List<FileStream> held = [];

        [OneTimeSetUp]
        public void HoldTheRealFiles()
        {
            var systemFolderPath = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(systemFolderPath)) return;
            var path = Path.Combine(systemFolderPath, "FDR", "configurations.json");
            foreach (var filePath in new[] { path, path + ".bak" })
            {
                if (!File.Exists(filePath)) continue;
                try
                {
                    held.Add(HoldForReadingOnly(filePath));
                }
                catch (IOException ex)
                {
                    ReleaseTheRealFiles();
                    Assert.Fail($"The tests didn't start: {filePath} couldn't be held, as another program is writing it. Try again in a moment. {ex.Message}");
                }
            }
        }

        [OneTimeTearDown]
        public void ReleaseTheRealFiles()
        {
            foreach (var stream in held) stream.Dispose();
            held.Clear();
        }

        // Without reading it
        public static FileStream HoldForReadingOnly(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }
}
