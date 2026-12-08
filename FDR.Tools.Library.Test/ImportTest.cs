using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NUnit.Framework;
using AwesomeAssertions;
using System.Linq;
using Newtonsoft.Json;
using System.Threading;
using System.Threading.Tasks;
using MetadataExtractor.Formats.Exif;
using static MetadataExtractor.DirectoryExtensions;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class ImportTest : TempFolderTestBase
    {
        private string dcim0 = null!;
        private string dcim1 = null!;
        private string dcim2 = null!;
        private string dcim3 = null!;
        private string dcim4 = null!;
        private string source1 = null!;
        private string source101 = null!;
        private string source2 = null!;
        private string destinationRoot = null!;
        private string dest1 = null!;
        private string dest2 = null!;
        private string raw1 = null!;
        private string raw2 = null!;

        private CancellationToken token = new();
        private ActionRunner EmptyRunner => new(new AppConfig(), reporter);     // for imports without actions

        private const int importConfigCount = 4;
        private const int renameConfigCount = 2;
        private const string appConfigJson = """
{
  "RenameConfigs": {
    "yymmdd_ccc": { "FileFilter": "*.*", "FileNamePattern": "{cdate:yyMMdd}_{counter:3}", "Recursive": false, "StopOnError": true },
    "raw": { "FileFilter": "*.CR3|*.CR2|*.CRW|*.DNG", "FilenamePattern": "RAW/{name}", "AdditionalFiles": false } },
  "ImportConfigs": {
    "import1": {
      "Name": "import1",
      "DestStructure": "date",
      "DateFormat": "yyyyMMdd",
      "Rules": [ { "Type": "contains_folder", "Param": "???CANON" }, { "Type": "contains_folder", "Param": "CANONMSC" } ],
      "Actions": [ { "Type": "rename", "Config": "yymmdd_ccc" }, { "Type": "rename", "Config": "raw" } ]
    },
    "import2": {
      "Name": "import2",
      "DestStructure": "date",
      "DateFormat": "yyyyMMdd",
      "Rules": [ { "Type": "contains_folder", "Param": "pictures" } ],
      "Actions": [ { "Type": "rename", "Config": "yymmdd_ccc" }, { "Type": "rename", "Config": "raw" } ]
    },
    "import3": {
      "Name": "import3",
      "Rules": [ { "Type": "contains_file", "Param": "dummy" } ]
    },
    "import4": {
      "Name": "import4",
      "Rules": [ { "Type": "volume_label", "Param": "dummy" } ]
    }
  }
}
""";

        AppConfig appConfig = null!;
        RenameConfig renameConfig = null!;
        RenameConfig rawConfig = null!;
        ImportConfig importConfig = null!;


        [SetUp]
        public override void SetUp()
        {
            base.SetUp();

            dcim0 = Path.Combine(tempFolderPath, "drive0", "DCIM");
            Directory.CreateDirectory(dcim0);
            dcim1 = Path.Combine(tempFolderPath, "drive1", "DCIM");
            Directory.CreateDirectory(dcim1);
            dcim2 = Path.Combine(tempFolderPath, "drive2", "DCIM");
            Directory.CreateDirectory(dcim2);
            dcim3 = Path.Combine(tempFolderPath, "drive3", "DCIM");
            Directory.CreateDirectory(dcim3);
            dcim4 = Path.Combine(tempFolderPath, "drive4", "DCIM");
            Directory.CreateDirectory(dcim4);

            source1 = Path.Combine(dcim1, "100CANON");
            Directory.CreateDirectory(source1);
            source101 = Path.Combine(dcim1, "101CANON");
            Directory.CreateDirectory(source1);
            Directory.CreateDirectory(Path.Combine(dcim1, "CANONMSC"));
            source2 = Path.Combine(dcim2, "pictures");
            Directory.CreateDirectory(source2);

            destinationRoot = Path.Combine(tempFolderPath, "ROOT");
            Directory.CreateDirectory(destinationRoot);

            dest1 = Path.Combine(destinationRoot, "20220101");
            Directory.CreateDirectory(dest1);
            dest2 = Path.Combine(destinationRoot, "20220202");
            Directory.CreateDirectory(dest2);

            raw1 = Path.Combine(dest1, "RAW");
            Directory.CreateDirectory(raw1);
            raw2 = Path.Combine(dest2, "RAW");
            Directory.CreateDirectory(raw2);

            appConfig = new AppConfig();
            renameConfig = new RenameConfig() { FilenamePattern = "{cdate:yyMMdd}_{counter:auto}" };
            rawConfig = new RenameConfig() { FileFilter = "*.CR?|*.DNG", FilenamePattern = "RAW/{name}", AdditionalFiles = false };
            importConfig = new ImportConfig() { DestRoot = destinationRoot, DestStructure = FolderStructure.year_date };
            appConfig.RenameConfigs.Add("rc", renameConfig);
            appConfig.RenameConfigs.Add("raw", rawConfig);
            var renameAction = new Action() { Type = ActionType.rename, Config = "rc" };
            var rawAction = new Action() { Type = ActionType.rename, Config = "raw" };
            importConfig.Actions.Add(renameAction);
            importConfig.Actions.Add(rawAction);
            appConfig.ImportConfigs.Add("ic", importConfig);
        }

        [Test]
        public void FindConfigTests()
        {
            var appConfig = JsonConvert.DeserializeObject<AppConfig>(appConfigJson);
            appConfig.Should().NotBeNull();
            appConfig.ImportConfigs.Should().HaveCount(importConfigCount);

            var import0 = Import.FindConfig(new DirectoryInfo(dcim0), appConfig.ImportConfigs);
            import0.Should().BeNull("import0");

            // contains_folder (???CANON, CANONMSC)
            var import1 = Import.FindConfig(new DirectoryInfo(dcim1), appConfig.ImportConfigs);
            import1.Should().NotBeNull("import1");
            import1.Name.Should().Be("import1");

            // contains_folder (pictures)
            var import2 = Import.FindConfig(new DirectoryInfo(dcim2), appConfig.ImportConfigs);
            import2.Should().NotBeNull("import2");
            import2.Name.Should().Be("import2");

            // contains_file (dummy)
            File.WriteAllText(Path.Combine(dcim3, "dummy"), "");
            var import3 = Import.FindConfig(new DirectoryInfo(dcim3), appConfig.ImportConfigs);
            import3.Should().NotBeNull("import3");
            import3.Name.Should().Be("import3");

            // volume_label
            var volume = Import.GetVolumeLabel(dcim4);
            appConfig.ImportConfigs["import4"].Rules[0].Param = volume;
            var import4 = Import.FindConfig(new DirectoryInfo(dcim4), appConfig.ImportConfigs);
            import4.Should().NotBeNull("import4");
            import4.Name.Should().Be("import4");
        }

        [TestCase(FolderStructure.date, "20211231", false)]
        [TestCase(FolderStructure.year_date, "2021\\20211231", false)]
        [TestCase(FolderStructure.year_month_date, "2021\\12\\20211231", false)]
        [TestCase(FolderStructure.year_month_day, "2021\\12\\31", false)]
        [TestCase(FolderStructure.year_month, "2021\\12", false)]
        [TestCase((FolderStructure)999, "", true)]
        public void GetRelativeDestFolderTests(FolderStructure destStruct, string result, bool exception)
        {
            var date = new DateTime(2021, 12, 31);
            if (exception)
            {
                Func<string> func = () => Import.GetRelativeDestFolder(destStruct, date, "yyyyMMdd");
                func.Should().Throw<NotImplementedException>();
            }
            else
                Import.GetRelativeDestFolder(destStruct, date, "yyyyMMdd").Should().Be(result);
        }

        [TestCase(FolderStructure.date, "C:\\dummy\\20211231", false)]
        [TestCase(FolderStructure.year_date, "C:\\dummy\\2021\\20211231", false)]
        [TestCase(FolderStructure.year_month_date, "C:\\dummy\\2021\\12\\20211231", false)]
        [TestCase(FolderStructure.year_month_day, "C:\\dummy\\2021\\12\\31", false)]
        [TestCase(FolderStructure.year_month, "C:\\dummy\\2021\\12", false)]
        [TestCase((FolderStructure)999, "", true)]
        public void GetAbsoluteDestFolderTests(FolderStructure destStruct, string result, bool exception)
        {
            var date = new DateTime(2021, 12, 31);
            if (exception)
            {
                Func<string> func = () => Import.GetAbsoluteDestFolder("C:\\dummy\\", destStruct, date, "yyyyMMdd");
                func.Should().Throw<NotImplementedException>();
            }
            else
                Import.GetAbsoluteDestFolder("C:\\dummy\\", destStruct, date, "yyyyMMdd").Should().Be(result);
        }

        private ImportConfig NewImportConfig(string? rule)
        {
            var config = new ImportConfig() { DestRoot = destinationRoot, DestStructure = FolderStructure.date, DateFormat = "yyyyMMdd" };
            if (rule != null) config.Rules.Add(new ImportRule() { Type = ImportRuleType.contains_folder, Param = rule });
            return config;
        }

        [Test]
        public void ImportWizardAutoUsesTheMatchingConfig()
        {
            // The second config matches the source by its rule, so no key press is needed
            var configs = new Dictionary<string, ImportConfig>() { { "other", NewImportConfig("pictures") }, { "matching", NewImportConfig("???CANON") } };
            files.Add(source1, "01.cr3", Path.Combine(destinationRoot, "20220303"), "100CANON_01.cr3", new DateTime(2022, 03, 03));
            files.CreateFiles();

            new Import(reporter, EmptyRunner).ImportWizard(configs, new DirectoryInfo(dcim1), true, false, false, token).Should().BeTrue();

            files.Validate();
        }

        [Test]
        public void ImportWizardAutoUsesTheOnlyConfig()
        {
            // The web sends only the selected config, which doesn't need to match the source
            var configs = new Dictionary<string, ImportConfig>() { { "tmp", NewImportConfig(null) } };
            files.Add(source1, "01.cr3", Path.Combine(destinationRoot, "20220304"), "100CANON_01.cr3", new DateTime(2022, 03, 04));
            files.CreateFiles();

            new Import(reporter, EmptyRunner).ImportWizard(configs, new DirectoryInfo(dcim1), true, false, false, token).Should().BeTrue();

            files.Validate();
        }

        [Test]
        public void ImportWizardWithNoActionsKeepsTheConfigsActions()
        {
            // -noactions imports without the rename and the move, but the configuration (maybe shared) keeps its actions
            var configs = new Dictionary<string, ImportConfig>() { { "ic", importConfig } };
            files.Add(source1, "01.cr3", Path.Combine(destinationRoot, "2022", "220305"), "100CANON_01.cr3", new DateTime(2022, 03, 05));
            files.CreateFiles();

            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportWizard(configs, new DirectoryInfo(dcim1), true, true, false, token).Should().BeTrue();

            files.Validate();
            importConfig.Actions.Should().HaveCount(2);
        }

        [Test]
        public void ImportWizardAutoWithoutMatchingConfig()
        {
            // None of the configs matches the source, so the import stops instead of waiting for a key press
            var configs = new Dictionary<string, ImportConfig>() { { "other1", NewImportConfig("pictures") }, { "other2", NewImportConfig("999NONE") } };
            files.Add(source1, "01.cr3", Path.Combine(destinationRoot, "20220305"), "100CANON_01.cr3", new DateTime(2022, 03, 05));
            files.CreateFiles();

            var imported = new Import(reporter, EmptyRunner).ImportWizard(configs, new DirectoryInfo(dcim1), true, false, false, token);

            imported.Should().BeFalse("the import didn't run, so the command line ends with an error code");
            Directory.Exists(Path.Combine(destinationRoot, "20220305")).Should().BeFalse();
            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().StartWith("No import configuration matches the source");
        }

        [Test]
        public void ImportWizardAsksForTheSourceAndTheConfiguration()
        {
            // Two sources and no -auto: the wizard asks which source, then which configuration (the answers are the second ones)
            var configs = new Dictionary<string, ImportConfig>() { { "first", NewImportConfig("nothing") }, { "second", NewImportConfig("nothing") } };
            files.Add(source1, "01.cr3", Path.Combine(destinationRoot, "20220306"), "100CANON_01.cr3", new DateTime(2022, 03, 06));
            files.CreateFiles();
            configs["first"].DestStructure = FolderStructure.year_date;     // so the folder of the file shows which configuration was used
            reporter.Answers.Enqueue(0);
            reporter.Answers.Enqueue(1);
            reporter.Answers.Enqueue(1);        // no more cards

            new Import(reporter, EmptyRunner).ImportWizard(configs, new DirectoryInfo(dcim1), false, false, false, token).Should().BeTrue();

            files.Validate();
            reporter.Messages.Select(m => m.Message).Should().ContainInOrder("Select source:", "Select configuration:");
        }

        [Test]
        public void TheComputerMaySleepWhileTheImportAsks()
        {
            // The command line keeps the computer awake around the import (see KeepAwake), but not while it waits for an answer
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Only Windows is kept awake; elsewhere there's nothing to hold");
            var configs = new Dictionary<string, ImportConfig>() { { "first", NewImportConfig("nothing") }, { "second", NewImportConfig("nothing") } };
            files.Add(source1, "01.cr3", Path.Combine(destinationRoot, "20220306"), "100CANON_01.cr3", new DateTime(2022, 03, 06));
            files.CreateFiles();
            Answer(0, 1, 1);    // the source, the configuration, no more cards
            var before = KeepAwake.Held;
            var copying = -1;
            reporter.WhenReported(MessageType.Verbose, "Copying ", () => copying = KeepAwake.Held);

            using (KeepAwake.While("An import test is running"))
            {
                new Import(reporter, EmptyRunner).ImportWizard(configs, new DirectoryInfo(dcim1), false, false, false, token).Should().BeTrue();
                KeepAwake.Held.Should().Be(before + 1, "after the last answer it's held again");
            }

            files.Validate();
            reporter.HeldWhenAsked.Should().Equal(0, 0, 0);
            copying.Should().Be(before + 1);
        }

        [Test]
        public void ImportWizardTakesTheGivenConfiguration()
        {
            // -config names the configuration: the wizard doesn't ask for it, though the card's rules match another one, and asks
            // the rest as without it (the source, another card)
            var configs = new Dictionary<string, ImportConfig>() { { "first", NewImportConfig("100CANON") }, { "second", NewImportConfig("nothing") } };
            configs["first"].DestStructure = FolderStructure.year_date;     // so the folder of the file shows which configuration was used
            files.Add(source1, "01.cr3", Path.Combine(destinationRoot, "20220306"), "100CANON_01.cr3", new DateTime(2022, 03, 06));
            files.CreateFiles();
            Answer(0, 1);       // the source, no more cards

            new Import(reporter, EmptyRunner).ImportWizard(configs, new DirectoryInfo(dcim1), false, false, false, token, "second").Should().BeTrue();

            files.Validate();
            reporter.Messages.Select(m => m.Message).Should().Contain("Select source:").And.NotContain("Select configuration:");
        }

        // E.g. one a sync brought: only a run with the configuration that has it stops, before copying anything
        [Test]
        public void AConfigurationWithAVariableWithoutAValueStopsTheImportWhenChosen()
        {
            var withVariable = new AppConfig();
            withVariable.Variables.Add("library", null);
            var first = NewImportConfig("100CANON");
            first.DestRoot = Path.Combine(destinationRoot, "<library>");
            withVariable.ImportConfigs.Add("first", first);
            withVariable.ImportConfigs.Add("second", NewImportConfig("nothing"));
            var import = new Import(reporter, new ActionRunner(withVariable, reporter));
            files.Add(source1, "01.cr3", Path.Combine(destinationRoot, "20220306"), "100CANON_01.cr3", new DateTime(2022, 03, 06));
            files.CreateFiles();

            System.Action byItsRules = () => import.ImportWizard(withVariable.ImportConfigsForRun(), new DirectoryInfo(dcim1), true, false, false, token);

            byItsRules.Should().Throw<InvalidDataException>().WithMessage($"The destination root folder \"{first.DestRoot}\" has the variable \"library\", which has no value on this computer: set it on the Settings page's Variables tab.");
            Directory.Exists(Path.Combine(destinationRoot, "20220306")).Should().BeFalse("nothing was copied");

            Answer(0, 1, 1);    // the source, the second configuration, no more cards
            import.ImportWizard(withVariable.ImportConfigsForRun(), new DirectoryInfo(dcim1), false, false, false, token).Should().BeTrue();
            files.Validate();
        }

        [Test]
        public void ImportWizardStopsWhenTheUserAborts()
        {
            var configs = new Dictionary<string, ImportConfig>() { { "only", NewImportConfig("nothing") } };
            files.Add(source1, "01.cr3", Path.Combine(destinationRoot, "20220307"), "100CANON_01.cr3", new DateTime(2022, 03, 07));
            files.CreateFiles();

            // No answers: Choose answers "aborted", as on ESC
            new Import(reporter, EmptyRunner).ImportWizard(configs, new DirectoryInfo(dcim1), false, false, false, token).Should().BeFalse();

            Directory.Exists(Path.Combine(destinationRoot, "20220307")).Should().BeFalse();
            reporter.Of(MessageType.Error).Should().Equal("Import aborted...");
        }

        [Test]
        public void ImportFilesStopsBetweenFilesWhenCancelled()
        {
            // Cancelled while the second file is copied: that file is finished, with its hash file, the others aren't copied
            var dest = Path.Combine(destinationRoot, "20220306");
            for (int n = 1; n <= 5; n++)
                files.Add(source1, $"0{n}.cr3", dest, $"100CANON_0{n}.cr3", new DateTime(2022, 03, 06, 10, 0, n));
            files.CreateFiles();

            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "Copying ", 2);
            System.Action import = () => new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(source1), NewImportConfig(null), false, tokenSource.Token);
            import.Should().Throw<OperationCanceledException>().WithMessage("Import cancelled after 2 of 5 files!*");

            AllNamesIn(dest).Should().Equal(".100CANON_01.cr3.md5", ".100CANON_02.cr3.md5", "100CANON_01.cr3", "100CANON_02.cr3");
        }

        [Test]
        public void TheCardIsReadAheadOfTheCopy()
        {
            // The card and the destination are different devices, so the next file is read while one is written: the first file's
            // copy waits here until the second file is read, which it would wait for in vain if the card were read between copies
            var dest = Path.Combine(destinationRoot, "20220306");
            for (int n = 1; n <= 3; n++)
                files.Add(source1, $"0{n}.cr3", dest, $"100CANON_0{n}.cr3", new DateTime(2022, 03, 06, 10, 0, n));
            files.CreateFiles();
            var read = new ConcurrentQueue<string>();
            using var secondRead = new ManualResetEventSlim();
            var readAhead = false;
            reporter.WhenReported(MessageType.Verbose, "Copying ", () => readAhead = secondRead.Wait(TimeSpan.FromSeconds(10)));
            var import = new Import(reporter, EmptyRunner)
            {
                ReadCardFile = path =>
                {
                    read.Enqueue(Path.GetFileName(path));
                    if (read.Count >= 2) secondRead.Set();
                    return File.ReadAllBytes(path);
                }
            };

            import.ImportFiles(new DirectoryInfo(source1), NewImportConfig(null), false, token);

            readAhead.Should().BeTrue("the second file was read while the first one's copy waited");
            read.Should().Equal("01.cr3", "02.cr3", "03.cr3");
            files.Validate();
        }

        [Test]
        public void TheReadAheadHoldsNoMoreThanItsLimit()
        {
            // Here two files' worth: the one being written and the next one, so a card of thousands of photos doesn't fill the
            // memory
            var dest = Path.Combine(destinationRoot, "20220306");
            for (int n = 1; n <= 5; n++)
                files.Add(source1, $"0{n}.cr3", dest, $"100CANON_0{n}.cr3", new DateTime(2022, 03, 06, 10, 0, n));
            files.CreateFiles();
            var read = new ConcurrentQueue<string>();
            var readWhileTheFirstIsCopied = -1;
            reporter.WhenReported(MessageType.Verbose, "Copying ", () =>
            {
                Thread.Sleep(300);
                readWhileTheFirstIsCopied = read.Count;
            });
            var import = new Import(reporter, EmptyRunner)
            {
                ReadAheadLength = new FileInfo(Path.Combine(source1, "01.cr3")).Length + new FileInfo(Path.Combine(source1, "02.cr3")).Length,
                ReadCardFile = path =>
                {
                    read.Enqueue(Path.GetFileName(path));
                    return File.ReadAllBytes(path);
                }
            };

            var run = Task.Run(() => import.ImportFiles(new DirectoryInfo(source1), NewImportConfig(null), false, token));

            run.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue("the written files make room");
            readWhileTheFirstIsCopied.Should().Be(2);
            read.Should().HaveCount(5);
            files.Validate();
        }

        [Test]
        public void ACancelledImportStopsReadingTheCard()
        {
            // The reading waits for room, which the files read ahead and dropped don't make, so it's stopped instead of waiting
            // forever; the copy stops between two files as before
            var dest = Path.Combine(destinationRoot, "20220306");
            for (int n = 1; n <= 5; n++)
                files.Add(source1, $"0{n}.cr3", dest, $"100CANON_0{n}.cr3", new DateTime(2022, 03, 06, 10, 0, n));
            files.CreateFiles();
            var reads = 0;
            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "Copying ", 2);
            var import = new Import(reporter, EmptyRunner)
            {
                ReadAheadLength = new FileInfo(Path.Combine(source1, "01.cr3")).Length,
                ReadCardFile = path =>
                {
                    Interlocked.Increment(ref reads);
                    return File.ReadAllBytes(path);
                }
            };

            var run = Task.Run(() => import.ImportFiles(new DirectoryInfo(source1), NewImportConfig(null), false, tokenSource.Token));

            // Wait throws the import's error once it ended, and returns false if it didn't end in time
            System.Action wait = () => run.Wait(TimeSpan.FromSeconds(30));
            wait.Should().Throw<AggregateException>().WithInnerException<OperationCanceledException>().WithMessage("Import cancelled after 2 of 5 files!*");
            AllNamesIn(dest).Should().Equal(".100CANON_01.cr3.md5", ".100CANON_02.cr3.md5", "100CANON_01.cr3", "100CANON_02.cr3");
            reads.Should().BeInRange(2, 3, "the reading stopped with the copy");
        }

        [Test]
        public void FilesLargerThanTheReadAheadAreCopiedToo()
        {
            // A photo to check is still read whole, alone, once nothing else is held, and a file Hash takes but doesn't check (a
            // video) streams to its copy, hashed on the way; the reading never waits for room forever
            var dest = Path.Combine(destinationRoot, "20220306");
            files.Add(source1, "01.cr3", dest, "100CANON_01.cr3", new DateTime(2022, 03, 06, 10, 0, 1));
            files.Add(source1, "02.mp4", dest, "100CANON_02.mp4", new DateTime(2022, 03, 06, 10, 0, 2));
            files.Add(source1, "03.cr3", dest, "100CANON_03.cr3", new DateTime(2022, 03, 06, 10, 0, 3));
            files.CreateFiles();
            var read = new ConcurrentQueue<string>();
            var import = new Import(reporter, EmptyRunner)
            {
                ReadAheadLength = 1,
                ReadCardFile = path =>
                {
                    read.Enqueue(Path.GetFileName(path));
                    return File.ReadAllBytes(path);
                }
            };

            var run = Task.Run(() => import.ImportFiles(new DirectoryInfo(source1), NewImportConfig(null), false, token));

            run.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue("the import doesn't wait for room forever");
            read.Should().Equal(["01.cr3", "03.cr3"], "the video streams");
            files.Validate();
            AllNamesIn(dest).Should().Equal(".100CANON_01.cr3.md5", ".100CANON_02.mp4.md5", ".100CANON_03.cr3.md5", "100CANON_01.cr3", "100CANON_02.mp4", "100CANON_03.cr3");
        }

        [Test]
        public void ACardFileThatCantBeReadStopsTheImportAfterTheFilesBefore()
        {
            // The files before it are copied, as they were read and written in order; it and the ones after it aren't, and the
            // folder stays marked as unfinished
            var dest = Path.Combine(destinationRoot, "20220306");
            for (int n = 1; n <= 3; n++)
                files.Add(source1, $"0{n}.cr3", dest, $"100CANON_0{n}.cr3", new DateTime(2022, 03, 06, 10, 0, n));
            files.CreateFiles();
            var reads = 0;
            var import = new Import(reporter, EmptyRunner) { ReadCardFile = path => Interlocked.Increment(ref reads) == 2 ? throw new IOException("The card can't be read") : File.ReadAllBytes(path) };

            System.Action act = () => import.ImportFiles(new DirectoryInfo(source1), NewImportConfig(null), false, token);

            act.Should().Throw<IOException>().WithMessage("The card can't be read");
            AllNamesIn(dest).Should().Equal(".100CANON_01.cr3.md5", "100CANON_01.cr3");
            File.Exists(Import.GetImportMarker(dest)).Should().BeTrue();
        }

        [Test]
        public void ImportFilesRemovesTheMarkerWhenFinished()
        {
            var dest = Path.Combine(destinationRoot, "20220307");
            files.Add(source1, "01.cr3", dest, "100CANON_01.cr3", new DateTime(2022, 03, 07));
            files.Add(source1, "02.cr3", dest, "100CANON_02.cr3", new DateTime(2022, 03, 07));
            files.CreateFiles();

            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(source1), NewImportConfig(null), false, token);

            files.Validate();
            File.Exists(Path.Combine(destinationRoot, ".20220307.importing")).Should().BeFalse();
        }

        [Test]
        public void ImportFilesChecksTheActionsBeforeCopying()
        {
            files.Add(source1, "01.cr3", Path.Combine(destinationRoot, "20220308"), "100CANON_01.cr3", new DateTime(2022, 03, 08));
            files.CreateFiles();
            var config = NewImportConfig(null);
            config.Actions.Add(new Action() { Type = ActionType.rename, Config = "missing" });

            // Actions, but nothing to run them with
            System.Action withoutRunner = () => new Import(reporter, null!).ImportFiles(new DirectoryInfo(source1), config, false, token);
            withoutRunner.Should().Throw<ArgumentNullException>();

            // An action that names a configuration the AppConfig doesn't have
            System.Action withMissingConfig = () => new Import(reporter, new ActionRunner(new AppConfig(), reporter)).ImportFiles(new DirectoryInfo(source1), config, false, token);
            withMissingConfig.Should().Throw<InvalidDataException>().WithMessage("The rename action's Config \"missing\" isn't one of the RenameConfigs!*");

            Directory.Exists(Path.Combine(destinationRoot, "20220308")).Should().BeFalse("nothing is copied when the actions can't run");
        }

        [Test]
        public void ImportFilesSkipsADayWhoseFolderIsThere()
        {
            // A day whose folder is already there isn't imported again, also when the folder got a description after the date:
            // a warning, as it was imported before (unlike an unfinished import, which is an error); the other days are imported
            var existing = Path.Combine(destinationRoot, "20220309 Trip");
            Directory.CreateDirectory(existing);
            File.WriteAllText(Path.Combine(existing, "earlier.cr3"), "earlier");
            files.Add(source1, "01.cr3", Path.Combine(destinationRoot, "20220309"), "100CANON_01.cr3", new DateTime(2022, 03, 09, 10, 0, 1));
            files.Add(source1, "02.cr3", Path.Combine(destinationRoot, "20220309"), "100CANON_02.cr3", new DateTime(2022, 03, 09, 10, 0, 2));
            files.Add(source1, "03.cr3", Path.Combine(destinationRoot, "20220310"), "100CANON_03.cr3", new DateTime(2022, 03, 10, 10, 0, 3));
            files.CreateFiles();
            files[0].Keep = false;
            files[1].Keep = false;

            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(source1), NewImportConfig(null), false, token);

            files.ValidateExistance();
            reporter.Of(MessageType.Warning).Should().Equal($"2022-03-09: Destination exists (1 files in {existing}), ignoring 2 files");
            Directory.GetFiles(existing).Select(f => Path.GetFileName(f)).Should().Equal("earlier.cr3");
            Directory.Exists(Path.Combine(destinationRoot, "20220309")).Should().BeFalse();
            File.Exists(Path.Combine(destinationRoot, ".20220309.importing")).Should().BeFalse("only the imported days get a marker");
        }

        [Test]
        public void TheCopyCountsTheFilesItCopies()
        {
            // A card whose first day was imported before: the EXIF dates are loaded for its 4 files, but the copy counts the 2 it
            // copies, across their days, in one count (it counted the 4, so it ended at 1 / 4 = 25%)
            var existing = Path.Combine(destinationRoot, "20220309 Trip");
            Directory.CreateDirectory(existing);
            files.Add(source1, "01.cr3", Path.Combine(destinationRoot, "20220309"), "100CANON_01.cr3", new DateTime(2022, 03, 09, 10, 0, 1));
            files.Add(source1, "02.cr3", Path.Combine(destinationRoot, "20220309"), "100CANON_02.cr3", new DateTime(2022, 03, 09, 10, 0, 2));
            files.Add(source1, "03.cr3", Path.Combine(destinationRoot, "20220310"), "100CANON_03.cr3", new DateTime(2022, 03, 10, 10, 0, 3));
            files.Add(source1, "04.cr3", Path.Combine(destinationRoot, "20220311"), "100CANON_04.cr3", new DateTime(2022, 03, 11, 10, 0, 4));
            files.CreateFiles();
            files[0].Keep = false;
            files[1].Keep = false;

            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(source1), NewImportConfig(null), false, token);

            files.ValidateExistance();
            var progress = reporter.ReportedProgress;
            progress.Take(5).Should().BeEquivalentTo(new[] { (0, 4), (1, 4), (2, 4), (3, 4), (4, 4) }, "the EXIF dates of the card's files, 8 at a time");
            progress.Skip(5).Should().Equal((0, 2), (1, 2));
        }

        [Test]
        public void ImportStopsBetweenTheCopyAndTheActions()
        {
            // Cancelled when the copy has finished: the photos are all copied, but neither renamed nor moved, and the folder
            // keeps its marker, as the import isn't finished. The actions were listed as details before the import started.
            var configs = new Dictionary<string, ImportConfig>() { { "ic", importConfig } };
            var dest = Path.Combine(destinationRoot, "2022", "220311");
            files.Add(source1, "01.cr3", dest, "100CANON_01.cr3", new DateTime(2022, 03, 11, 10, 0, 1));
            files.Add(source1, "02.cr3", dest, "100CANON_02.cr3", new DateTime(2022, 03, 11, 10, 0, 2));
            files.CreateFiles();

            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "Copied ", 1, MessageType.Detail);
            System.Action import = () => new Import(reporter, new ActionRunner(appConfig, reporter)).ImportWizard(configs, new DirectoryInfo(dcim1), true, false, false, tokenSource.Token);
            import.Should().Throw<OperationCanceledException>().WithMessage("Import cancelled after copying, before all the actions were run! Delete the imported folder(s) and import again.");

            files.Validate();
            Directory.Exists(Path.Combine(dest, "RAW")).Should().BeFalse("the move action didn't run");
            File.Exists(Path.Combine(destinationRoot, "2022", ".220311.importing")).Should().BeTrue();
            reporter.Of(MessageType.Verbose).Should().ContainInOrder("Action: rename - rc", "Action: rename - raw");
        }

        [Test]
        public void ImportWizardStopsWhenTheUserAbortsTheConfiguration()
        {
            // Without -auto the wizard asks for the configuration even when a rule matched the source; it shows the matched
            // one first. Aborting that question (no answer left) stops the import before anything is copied.
            var configs = new Dictionary<string, ImportConfig>() { { "matching", NewImportConfig("???CANON") }, { "other", NewImportConfig("pictures") } };
            configs["matching"].Name = "matching";
            files.Add(source1, "01.cr3", Path.Combine(destinationRoot, "20220312"), "100CANON_01.cr3", new DateTime(2022, 03, 12));
            files.CreateFiles();
            reporter.Answers.Enqueue(0);

            new Import(reporter, EmptyRunner).ImportWizard(configs, new DirectoryInfo(dcim1), false, false, false, token).Should().BeFalse();

            reporter.Messages.Select(m => m.Message).Should().ContainInOrder("Select source:", "Select configuration:");
            reporter.Of(MessageType.Info).Should().Contain(m => m.StartsWith($"Selected source: {dcim1}\tConfig: matching (1 files on drive "));
            reporter.Of(MessageType.Error).Should().Equal("Import aborted...");
            Directory.Exists(Path.Combine(destinationRoot, "20220312")).Should().BeFalse();
        }

        [Test]
        public void ImportFilesWarnsAboutAnUnfinishedImport()
        {
            // The first import is cancelled after 2 of 5 files, so its marker stays next to the folder
            var dest = Path.Combine(destinationRoot, "20220308");
            for (int n = 1; n <= 5; n++)
                files.Add(source1, $"0{n}.cr3", dest, $"100CANON_0{n}.cr3", new DateTime(2022, 03, 08, 10, 0, n));
            files.CreateFiles();

            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "Copying ", 2);
            System.Action import = () => new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(source1), NewImportConfig(null), false, tokenSource.Token);
            import.Should().Throw<OperationCanceledException>();
            var marker = Path.Combine(destinationRoot, ".20220308.importing");
            File.Exists(marker).Should().BeTrue();

            // The next import warns in red, doesn't copy into the unfinished folder and ends with an error
            var output = new StringWriter();
            var originalOutput = Console.Out;
            Console.SetOut(output);
            try
            {
                System.Action importAgain = () => new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(source1), NewImportConfig(null), false, token);
                importAgain.Should().Throw<IOException>().WithMessage("1 date(s) weren't imported, because an earlier import into their folder didn't finish!*");
            }
            finally
            {
                Console.SetOut(originalOutput);
            }

            output.ToString().Should().Contain($"2022-03-08: The previous import into {dest} didn't finish!");
            NamesIn(dest).Should().HaveCount(2);
            File.Exists(marker).Should().BeTrue();
        }

        [Test]
        public void ImportFileTests()
        {
            files.Add(source1, "01.crw", dest1, "100CANON_01.crw", new DateTime(2022, 01, 01));
            files.Add(source1, "02.cr2", dest1, "100CANON_02.cr2", new DateTime(2022, 01, 01));
            files.Add(source1, "03.cr3", dest1, "100CANON_03.cr3", new DateTime(2022, 01, 01));
            files.Add(source1, "04.dng", dest1, "100CANON_04.dng", new DateTime(2022, 01, 01));
            files.Add(source1, "05.jpg", dest1, "100CANON_05.jpg", new DateTime(2022, 01, 01));
            files.CreateFiles();

            var import = new Import(reporter, EmptyRunner);
            foreach (var f in files)
                import.ImportFile(destinationRoot, new ExifFile(new FileInfo(f.GetSourcePath())), FolderStructure.date, "yyyyMMdd");

            files.Validate();
        }

        [Test]
        public void TheRawsMoveIntoTheRawFolderAndTheirJpgsStay()
        {
            // A rename into a folder, without the additional files: a RAW's JPG of the same name stays
            files.Add(dest1, "01.crw", raw1, "01.crw");
            files.Add(dest1, "02.cr2", raw1, "02.cr2");
            files.Add(dest1, "03.cr3", raw1, "03.cr3");
            files.Add(dest1, "04.dng", raw1, "04.dng");
            files.Add(dest1, "03.jpg", dest1, "03.jpg");
            files.Add(dest1, "05.jpg", dest1, "05.jpg");
            files.CreateFiles();

            var config = new RenameConfig() { FileFilter = "*.CR3|*.CR2|*.CRW|*.DNG", FilenamePattern = "RAW/{name}", AdditionalFiles = false };

            new Rename(reporter).RenameFilesInFolder(new DirectoryInfo(dest1), config);

            files.Validate();
        }

        [Test]
        public void ImportTest1()
        {
            var appConfig = JsonConvert.DeserializeObject<AppConfig>(appConfigJson);
            appConfig.Should().NotBeNull();
            appConfig.ImportConfigs.Should().HaveCount(importConfigCount);
            appConfig.ImportConfigs.ToList().ForEach(ic => ic.Value.DestRoot = destinationRoot);
            appConfig.Validate();

            files.Add(source1, "aaa.cr3", raw1, "220101_004.cr3", new DateTime(2022, 1, 1, 13, 59, 4));
            files.Add(source1, "aaa.jpg", dest1, "220101_004.jpg", new DateTime(2022, 1, 1, 13, 59, 4));
            files.Add(source1, "bbb.cr2", raw1, "220101_003.cr2", new DateTime(2022, 1, 1, 13, 59, 3));
            files.Add(source1, "bbb.jpg", dest1, "220101_003.jpg", new DateTime(2022, 1, 1, 13, 59, 3));
            files.Add(source1, "ccc.crw", raw1, "220101_002.crw", new DateTime(2022, 1, 1, 13, 59, 2));
            files.Add(source1, "ccc.jpg", dest1, "220101_002.jpg", new DateTime(2022, 1, 1, 13, 59, 2));
            files.Add(source1, "ddd.dng", raw1, "220101_001.dng", new DateTime(2022, 1, 1, 13, 59, 1));
            files.Add(source1, "ddd.jpg", dest1, "220101_001.jpg", new DateTime(2022, 1, 1, 13, 59, 1));
            files.CreateFiles();

            Directory.Delete(dest1, true);
            var import1 = appConfig.ImportConfigs["import1"];
            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(source1), import1, false, token);

            files.Validate();
        }

        [Test]
        public void ImportTest1WithoutActions()
        {
            var appConfig = JsonConvert.DeserializeObject<AppConfig>(appConfigJson);
            appConfig.Should().NotBeNull();
            appConfig.ImportConfigs.Should().HaveCount(importConfigCount);
            appConfig.ImportConfigs.ToList().ForEach(ic => ic.Value.DestRoot = destinationRoot);
            appConfig.Validate();

            files.Add(source1, "aaa.cr3", dest1, "100CANON_aaa.cr3", new DateTime(2022, 1, 1, 13, 59, 4));
            files.Add(source1, "aaa.jpg", dest1, "100CANON_aaa.jpg", new DateTime(2022, 1, 1, 13, 59, 4));
            files.Add(source1, "bbb.cr2", dest1, "100CANON_bbb.cr2", new DateTime(2022, 1, 1, 13, 59, 3));
            files.Add(source1, "bbb.jpg", dest1, "100CANON_bbb.jpg", new DateTime(2022, 1, 1, 13, 59, 3));
            files.Add(source1, "ccc.crw", dest1, "100CANON_ccc.crw", new DateTime(2022, 1, 1, 13, 59, 2));
            files.Add(source1, "ccc.jpg", dest1, "100CANON_ccc.jpg", new DateTime(2022, 1, 1, 13, 59, 2));
            files.Add(source1, "ddd.dng", dest1, "100CANON_ddd.dng", new DateTime(2022, 1, 1, 13, 59, 1));
            files.Add(source1, "ddd.jpg", dest1, "100CANON_ddd.jpg", new DateTime(2022, 1, 1, 13, 59, 1));
            files.CreateFiles();

            Directory.Delete(dest1, true);
            var import1 = appConfig.ImportConfigs["import1"];
            import1.Actions?.Clear();
            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(source1), import1, false, token);

            files.Validate();
        }

        [Test]
        public void ImportTest2()
        {
            var appConfig = JsonConvert.DeserializeObject<AppConfig>(appConfigJson);
            appConfig.Should().NotBeNull();
            appConfig.ImportConfigs.Should().HaveCount(importConfigCount);
            appConfig.ImportConfigs.ToList().ForEach(ic => ic.Value.DestRoot = destinationRoot);
            appConfig.Validate();

            files.Add(source2, "aaa.cr3", raw2, "220202_004.cr3", new DateTime(2022, 2, 2, 13, 59, 4));
            files.Add(source2, "aaa.jpg", dest2, "220202_004.jpg", new DateTime(2022, 2, 2, 13, 59, 4));
            files.Add(source2, "bbb.cr2", raw2, "220202_003.cr2", new DateTime(2022, 2, 2, 13, 59, 3));
            files.Add(source2, "bbb.jpg", dest2, "220202_003.jpg", new DateTime(2022, 2, 2, 13, 59, 3));
            files.Add(source2, "ccc.crw", raw2, "220202_002.crw", new DateTime(2022, 2, 2, 13, 59, 2));
            files.Add(source2, "ccc.jpg", dest2, "220202_002.jpg", new DateTime(2022, 2, 2, 13, 59, 2));
            files.Add(source2, "ddd.dng", raw2, "220202_001.dng", new DateTime(2022, 2, 2, 13, 59, 1));
            files.Add(source2, "ddd.jpg", dest2, "220202_001.jpg", new DateTime(2022, 2, 2, 13, 59, 1));
            files.CreateFiles();

            Directory.Delete(dest2, true);
            var import2 = appConfig.ImportConfigs["import2"];
            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(source2), import2, false, token);

            files.Validate();
        }

        [Test]
        public void ImportTest2WithoutActions()
        {
            var appConfig = JsonConvert.DeserializeObject<AppConfig>(appConfigJson);
            appConfig.Should().NotBeNull();
            appConfig.ImportConfigs.Should().HaveCount(importConfigCount);
            appConfig.ImportConfigs.ToList().ForEach(ic => ic.Value.DestRoot = destinationRoot);
            appConfig.Validate();

            files.Add(source2, "aaa.cr3", dest2, "pictures_aaa.cr3", new DateTime(2022, 2, 2, 13, 59, 4));
            files.Add(source2, "aaa.jpg", dest2, "pictures_aaa.jpg", new DateTime(2022, 2, 2, 13, 59, 4));
            files.Add(source2, "bbb.cr2", dest2, "pictures_bbb.cr2", new DateTime(2022, 2, 2, 13, 59, 3));
            files.Add(source2, "bbb.jpg", dest2, "pictures_bbb.jpg", new DateTime(2022, 2, 2, 13, 59, 3));
            files.Add(source2, "ccc.crw", dest2, "pictures_ccc.crw", new DateTime(2022, 2, 2, 13, 59, 2));
            files.Add(source2, "ccc.jpg", dest2, "pictures_ccc.jpg", new DateTime(2022, 2, 2, 13, 59, 2));
            files.Add(source2, "ddd.dng", dest2, "pictures_ddd.dng", new DateTime(2022, 2, 2, 13, 59, 1));
            files.Add(source2, "ddd.jpg", dest2, "pictures_ddd.jpg", new DateTime(2022, 2, 2, 13, 59, 1));
            files.CreateFiles();

            Directory.Delete(dest2, true);
            var import2 = appConfig.ImportConfigs["import2"];
            import2.Actions?.Clear();
            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(source2), import2, false, token);

            files.Validate();
        }

        [Test]
        public void ImportFromSeveralDirectoriesIntoOneWithSameNamedFiles()
        {
            var appConfig = JsonConvert.DeserializeObject<AppConfig>(appConfigJson);
            appConfig.Should().NotBeNull();
            appConfig.ImportConfigs.Should().HaveCount(importConfigCount);
            appConfig.ImportConfigs.ToList().ForEach(ic => ic.Value.DestRoot = destinationRoot);
            appConfig.Validate();

            files.Add(source1, "aaa.cr3", raw1, "220101_004.cr3", new DateTime(2022, 1, 1, 13, 59, 4));
            files.Add(source1, "aaa.jpg", dest1, "220101_004.jpg", new DateTime(2022, 1, 1, 13, 59, 4));
            files.Add(source1, "bbb.cr2", raw1, "220101_003.cr2", new DateTime(2022, 1, 1, 13, 59, 3));
            files.Add(source1, "bbb.jpg", dest1, "220101_003.jpg", new DateTime(2022, 1, 1, 13, 59, 3));
            files.Add(source1, "ccc.crw", raw1, "220101_002.crw", new DateTime(2022, 1, 1, 13, 59, 2));
            files.Add(source1, "ccc.jpg", dest1, "220101_002.jpg", new DateTime(2022, 1, 1, 13, 59, 2));
            files.Add(source1, "ddd.dng", raw1, "220101_001.dng", new DateTime(2022, 1, 1, 13, 59, 1));
            files.Add(source1, "ddd.jpg", dest1, "220101_001.jpg", new DateTime(2022, 1, 1, 13, 59, 1));

            files.Add(source101, "aaa.cr3", raw1, "220101_008.cr3", new DateTime(2022, 1, 1, 13, 59, 8));
            files.Add(source101, "aaa.jpg", dest1, "220101_008.jpg", new DateTime(2022, 1, 1, 13, 59, 8));
            files.Add(source101, "bbb.cr2", raw1, "220101_007.cr2", new DateTime(2022, 1, 1, 13, 59, 7));
            files.Add(source101, "bbb.jpg", dest1, "220101_007.jpg", new DateTime(2022, 1, 1, 13, 59, 7));
            files.Add(source101, "ccc.crw", raw1, "220101_006.crw", new DateTime(2022, 1, 1, 13, 59, 6));
            files.Add(source101, "ccc.jpg", dest1, "220101_006.jpg", new DateTime(2022, 1, 1, 13, 59, 6));
            files.Add(source101, "ddd.dng", raw1, "220101_005.dng", new DateTime(2022, 1, 1, 13, 59, 5));
            files.Add(source101, "ddd.jpg", dest1, "220101_005.jpg", new DateTime(2022, 1, 1, 13, 59, 5));

            files.CreateFiles();

            Directory.Delete(dest1, true);
            var import1 = appConfig.ImportConfigs["import1"];
            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(dcim1), import1, false, token);

            files.Validate();
        }

        [Test]
        public void ImportFromSeveralDirectoriesIntoOneWithSameNamedFilesWithoutActions()
        {
            var appConfig = JsonConvert.DeserializeObject<AppConfig>(appConfigJson);
            appConfig.Should().NotBeNull();
            appConfig.ImportConfigs.Should().HaveCount(importConfigCount);
            appConfig.ImportConfigs.ToList().ForEach(ic => ic.Value.DestRoot = destinationRoot);
            appConfig.Validate();

            files.Add(source1, "aaa.cr3", dest1, "100CANON_aaa.cr3", new DateTime(2022, 1, 1, 13, 59, 4));
            files.Add(source1, "aaa.jpg", dest1, "100CANON_aaa.jpg", new DateTime(2022, 1, 1, 13, 59, 4));
            files.Add(source1, "bbb.cr2", dest1, "100CANON_bbb.cr2", new DateTime(2022, 1, 1, 13, 59, 3));
            files.Add(source1, "bbb.jpg", dest1, "100CANON_bbb.jpg", new DateTime(2022, 1, 1, 13, 59, 3));
            files.Add(source1, "ccc.crw", dest1, "100CANON_ccc.crw", new DateTime(2022, 1, 1, 13, 59, 2));
            files.Add(source1, "ccc.jpg", dest1, "100CANON_ccc.jpg", new DateTime(2022, 1, 1, 13, 59, 2));
            files.Add(source1, "ddd.dng", dest1, "100CANON_ddd.dng", new DateTime(2022, 1, 1, 13, 59, 1));
            files.Add(source1, "ddd.jpg", dest1, "100CANON_ddd.jpg", new DateTime(2022, 1, 1, 13, 59, 1));

            files.Add(source101, "aaa.cr3", dest1, "101CANON_aaa.cr3", new DateTime(2022, 1, 1, 13, 59, 8));
            files.Add(source101, "aaa.jpg", dest1, "101CANON_aaa.jpg", new DateTime(2022, 1, 1, 13, 59, 8));
            files.Add(source101, "bbb.cr2", dest1, "101CANON_bbb.cr2", new DateTime(2022, 1, 1, 13, 59, 7));
            files.Add(source101, "bbb.jpg", dest1, "101CANON_bbb.jpg", new DateTime(2022, 1, 1, 13, 59, 7));
            files.Add(source101, "ccc.crw", dest1, "101CANON_ccc.crw", new DateTime(2022, 1, 1, 13, 59, 6));
            files.Add(source101, "ccc.jpg", dest1, "101CANON_ccc.jpg", new DateTime(2022, 1, 1, 13, 59, 6));
            files.Add(source101, "ddd.dng", dest1, "101CANON_ddd.dng", new DateTime(2022, 1, 1, 13, 59, 5));
            files.Add(source101, "ddd.jpg", dest1, "101CANON_ddd.jpg", new DateTime(2022, 1, 1, 13, 59, 5));

            files.CreateFiles();

            Directory.Delete(dest1, true);
            var import1 = appConfig.ImportConfigs["import1"];
            import1.Actions?.Clear();
            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(dcim1), import1, false, token);

            files.Validate();
        }

        [Test]
        public void ForceImportWithExistingFiles()
        {
            var appConfig = JsonConvert.DeserializeObject<AppConfig>(appConfigJson);
            appConfig.Should().NotBeNull();
            appConfig.ImportConfigs.Should().HaveCount(importConfigCount);
            appConfig.ImportConfigs.ToList().ForEach(ic => ic.Value.DestRoot = destinationRoot);
            appConfig.Validate();

            files.Add(source1, "aaa.cr3", raw1, "220101_004.cr3", new DateTime(2022, 1, 1, 13, 59, 4));
            files.Add(source1, "aaa.jpg", dest1, "220101_004.jpg", new DateTime(2022, 1, 1, 13, 59, 4));
            files.Add(source1, "bbb.cr2", raw1, "220101_003.cr2", new DateTime(2022, 1, 1, 13, 59, 3));
            files.Add(source1, "bbb.jpg", dest1, "220101_003.jpg", new DateTime(2022, 1, 1, 13, 59, 3));
            files.Add(source1, "ccc.crw", raw1, "220101_002.crw", new DateTime(2022, 1, 1, 13, 59, 2));
            files.Add(source1, "ccc.jpg", dest1, "220101_002.jpg", new DateTime(2022, 1, 1, 13, 59, 2));
            files.Add(source1, "ddd.dng", raw1, "220101_001.dng", new DateTime(2022, 1, 1, 13, 59, 1));
            files.Add(source1, "ddd.jpg", dest1, "220101_001.jpg", new DateTime(2022, 1, 1, 13, 59, 1));

            files.Add(dest1, "aaa.cr3", raw1, "220101_008.cr3", new DateTime(2022, 1, 1, 13, 59, 8));
            files.Add(dest1, "aaa.jpg", dest1, "220101_008.jpg", new DateTime(2022, 1, 1, 13, 59, 8));
            files.Add(dest1, "bbb.cr2", raw1, "220101_007.cr2", new DateTime(2022, 1, 1, 13, 59, 7));
            files.Add(dest1, "bbb.jpg", dest1, "220101_007.jpg", new DateTime(2022, 1, 1, 13, 59, 7));
            files.Add(dest1, "ccc.crw", raw1, "220101_006.crw", new DateTime(2022, 1, 1, 13, 59, 6));
            files.Add(dest1, "ccc.jpg", dest1, "220101_006.jpg", new DateTime(2022, 1, 1, 13, 59, 6));
            files.Add(dest1, "ddd.dng", raw1, "220101_005.dng", new DateTime(2022, 1, 1, 13, 59, 5));
            files.Add(dest1, "ddd.jpg", dest1, "220101_005.jpg", new DateTime(2022, 1, 1, 13, 59, 5));

            Directory.Delete(dest1, true);
            files.CreateFiles();

            var import1 = appConfig.ImportConfigs["import1"];
            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(source1), import1, true, token);

            files.Validate();
        }

        [Test]
        public void ImportMultipleDaysInReverseOrder()
        {
            var appConfig = JsonConvert.DeserializeObject<AppConfig>(appConfigJson);
            appConfig.Should().NotBeNull();
            appConfig.RenameConfigs.Should().HaveCount(renameConfigCount);
            appConfig.RenameConfigs["yymmdd_ccc"].Should().NotBeNull();
            appConfig.RenameConfigs["yymmdd_ccc"].FilenamePattern = "{cdate:yyMMdd}_{counter:auto}";
            appConfig.ImportConfigs.Should().HaveCount(importConfigCount);
            appConfig.ImportConfigs.ToList().ForEach(ic => ic.Value.DestRoot = destinationRoot);
            appConfig.Validate();

            files.Add(source1, "aaa.cr3", raw2, "220202_12.cr3", new DateTime(2022, 2, 2, 13, 59, 14));
            files.Add(source1, "aaa.jpg", dest2, "220202_12.jpg", new DateTime(2022, 2, 2, 13, 59, 14));
            files.Add(source1, "bbb.cr3", raw2, "220202_11.cr3", new DateTime(2022, 2, 2, 13, 59, 13));
            files.Add(source1, "bbb.jpg", dest2, "220202_11.jpg", new DateTime(2022, 2, 2, 13, 59, 13));
            files.Add(source1, "ccc.cr3", raw2, "220202_10.cr3", new DateTime(2022, 2, 2, 13, 59, 12));
            files.Add(source1, "ccc.jpg", dest2, "220202_10.jpg", new DateTime(2022, 2, 2, 13, 59, 12));
            files.Add(source1, "ddd.cr3", raw2, "220202_09.cr3", new DateTime(2022, 2, 2, 13, 59, 11));
            files.Add(source1, "ddd.jpg", dest2, "220202_09.jpg", new DateTime(2022, 2, 2, 13, 59, 11));
            files.Add(source1, "eee.cr3", raw2, "220202_08.cr3", new DateTime(2022, 2, 2, 13, 59, 10));
            files.Add(source1, "eee.jpg", dest2, "220202_08.jpg", new DateTime(2022, 2, 2, 13, 59, 10));
            files.Add(source1, "fff.cr3", raw2, "220202_07.cr3", new DateTime(2022, 2, 2, 13, 59, 9));
            files.Add(source1, "fff.jpg", dest2, "220202_07.jpg", new DateTime(2022, 2, 2, 13, 59, 9));
            files.Add(source1, "ggg.cr3", raw2, "220202_06.cr3", new DateTime(2022, 2, 2, 13, 59, 8));
            files.Add(source1, "ggg.jpg", dest2, "220202_06.jpg", new DateTime(2022, 2, 2, 13, 59, 8));
            files.Add(source1, "hhh.cr3", raw2, "220202_05.cr3", new DateTime(2022, 2, 2, 13, 59, 7));
            files.Add(source1, "hhh.jpg", dest2, "220202_05.jpg", new DateTime(2022, 2, 2, 13, 59, 7));
            files.Add(source1, "iii.cr3", raw2, "220202_04.cr3", new DateTime(2022, 2, 2, 13, 59, 6));
            files.Add(source1, "iii.jpg", dest2, "220202_04.jpg", new DateTime(2022, 2, 2, 13, 59, 6));
            files.Add(source1, "jjj.cr3", raw2, "220202_03.cr3", new DateTime(2022, 2, 2, 13, 59, 5));
            files.Add(source1, "jjj.jpg", dest2, "220202_03.jpg", new DateTime(2022, 2, 2, 13, 59, 5));
            files.Add(source1, "kkk.cr3", raw2, "220202_02.cr3", new DateTime(2022, 2, 2, 13, 59, 4));
            files.Add(source1, "kkk.jpg", dest2, "220202_02.jpg", new DateTime(2022, 2, 2, 13, 59, 4));
            files.Add(source1, "lll.cr2", raw2, "220202_01.cr2", new DateTime(2022, 2, 2, 13, 59, 3));
            files.Add(source1, "lll.jpg", dest2, "220202_01.jpg", new DateTime(2022, 2, 2, 13, 59, 3));
            files.Add(source1, "mmm.crw", raw1, "220101_2.crw", new DateTime(2022, 1, 1, 13, 59, 2));
            files.Add(source1, "mmm.jpg", dest1, "220101_2.jpg", new DateTime(2022, 1, 1, 13, 59, 2));
            files.Add(source1, "nnn.dng", raw1, "220101_1.dng", new DateTime(2022, 1, 1, 13, 59, 1));
            files.Add(source1, "nnn.jpg", dest1, "220101_1.jpg", new DateTime(2022, 1, 1, 13, 59, 1));
            files.CreateFiles();

            Directory.Delete(dest1, true);
            Directory.Delete(dest2, true);
            var import1 = appConfig.ImportConfigs["import1"];
            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(source1), import1, false, token);

            files.Validate();
        }

        [Test]
        public void ImportMultipleDaysInDirectOrder()
        {
            var appConfig = JsonConvert.DeserializeObject<AppConfig>(appConfigJson);
            appConfig.Should().NotBeNull();
            appConfig.RenameConfigs.Should().HaveCount(renameConfigCount);
            appConfig.RenameConfigs["yymmdd_ccc"].Should().NotBeNull();
            appConfig.RenameConfigs["yymmdd_ccc"].FilenamePattern = "{cdate:yyMMdd}_{counter:auto}";
            appConfig.ImportConfigs.Should().HaveCount(importConfigCount);
            appConfig.ImportConfigs.ToList().ForEach(ic => ic.Value.DestRoot = destinationRoot);
            appConfig.Validate();

            files.Add(source1, "aaa.dng", raw1, "220101_1.dng", new DateTime(2022, 1, 1, 13, 59, 1));
            files.Add(source1, "aaa.jpg", dest1, "220101_1.jpg", new DateTime(2022, 1, 1, 13, 59, 1));
            files.Add(source1, "bbb.crw", raw1, "220101_2.crw", new DateTime(2022, 1, 1, 13, 59, 2));
            files.Add(source1, "bbb.jpg", dest1, "220101_2.jpg", new DateTime(2022, 1, 1, 13, 59, 2));
            files.Add(source1, "ccc.cr2", raw2, "220202_01.cr2", new DateTime(2022, 2, 2, 13, 59, 3));
            files.Add(source1, "ccc.jpg", dest2, "220202_01.jpg", new DateTime(2022, 2, 2, 13, 59, 3));
            files.Add(source1, "ddd.cr3", raw2, "220202_02.cr3", new DateTime(2022, 2, 2, 13, 59, 4));
            files.Add(source1, "ddd.jpg", dest2, "220202_02.jpg", new DateTime(2022, 2, 2, 13, 59, 4));
            files.Add(source1, "eee.cr3", raw2, "220202_03.cr3", new DateTime(2022, 2, 2, 13, 59, 5));
            files.Add(source1, "eee.jpg", dest2, "220202_03.jpg", new DateTime(2022, 2, 2, 13, 59, 5));
            files.Add(source1, "fff.cr3", raw2, "220202_04.cr3", new DateTime(2022, 2, 2, 13, 59, 6));
            files.Add(source1, "fff.jpg", dest2, "220202_04.jpg", new DateTime(2022, 2, 2, 13, 59, 6));
            files.Add(source1, "ggg.cr3", raw2, "220202_05.cr3", new DateTime(2022, 2, 2, 13, 59, 7));
            files.Add(source1, "ggg.jpg", dest2, "220202_05.jpg", new DateTime(2022, 2, 2, 13, 59, 7));
            files.Add(source1, "hhh.cr3", raw2, "220202_06.cr3", new DateTime(2022, 2, 2, 13, 59, 8));
            files.Add(source1, "hhh.jpg", dest2, "220202_06.jpg", new DateTime(2022, 2, 2, 13, 59, 8));
            files.Add(source1, "iii.cr3", raw2, "220202_07.cr3", new DateTime(2022, 2, 2, 13, 59, 9));
            files.Add(source1, "iii.jpg", dest2, "220202_07.jpg", new DateTime(2022, 2, 2, 13, 59, 9));
            files.Add(source1, "jjj.cr3", raw2, "220202_08.cr3", new DateTime(2022, 2, 2, 13, 59, 10));
            files.Add(source1, "jjj.jpg", dest2, "220202_08.jpg", new DateTime(2022, 2, 2, 13, 59, 10));
            files.Add(source1, "kkk.cr3", raw2, "220202_09.cr3", new DateTime(2022, 2, 2, 13, 59, 11));
            files.Add(source1, "kkk.jpg", dest2, "220202_09.jpg", new DateTime(2022, 2, 2, 13, 59, 11));
            files.Add(source1, "lll.cr3", raw2, "220202_10.cr3", new DateTime(2022, 2, 2, 13, 59, 12));
            files.Add(source1, "lll.jpg", dest2, "220202_10.jpg", new DateTime(2022, 2, 2, 13, 59, 12));
            files.Add(source1, "mmm.cr3", raw2, "220202_11.cr3", new DateTime(2022, 2, 2, 13, 59, 13));
            files.Add(source1, "mmm.jpg", dest2, "220202_11.jpg", new DateTime(2022, 2, 2, 13, 59, 13));
            files.Add(source1, "nnn.cr3", raw2, "220202_12.cr3", new DateTime(2022, 2, 2, 13, 59, 14));
            files.Add(source1, "nnn.jpg", dest2, "220202_12.jpg", new DateTime(2022, 2, 2, 13, 59, 14));
            files.CreateFiles();

            Directory.Delete(dest1, true);
            Directory.Delete(dest2, true);
            var import1 = appConfig.ImportConfigs["import1"];
            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(source1), import1, false, token);

            files.Validate();
        }

        [Test]
        public void ImportDate()
        {
            renameConfig.FilenamePattern = "{cdate:yyMMdd}_{counter:auto}";
            importConfig.DestStructure = FolderStructure.date;
            appConfig.Validate();

            files.Add(source1, "aaa.dng", destinationRoot, "230101/RAW/230101_1.dng", new DateTime(2023, 1, 1, 13, 59, 1));
            files.Add(source1, "aaa.jpg", destinationRoot, "230101/230101_1.jpg", new DateTime(2023, 1, 1, 13, 59, 1));
            files.Add(source1, "bbb.crw", destinationRoot, "230101/RAW/230101_2.crw", new DateTime(2023, 1, 1, 13, 59, 2));
            files.Add(source1, "bbb.jpg", destinationRoot, "230101/230101_2.jpg", new DateTime(2023, 1, 1, 13, 59, 2));
            files.Add(source1, "ccc.cr2", destinationRoot, "230102/RAW/230102_1.cr2", new DateTime(2023, 1, 2, 13, 59, 3));
            files.Add(source1, "ccc.jpg", destinationRoot, "230102/230102_1.jpg", new DateTime(2023, 1, 2, 13, 59, 3));
            files.Add(source1, "ddd.cr3", destinationRoot, "230102/RAW/230102_2.cr3", new DateTime(2023, 1, 2, 13, 59, 4));
            files.Add(source1, "ddd.jpg", destinationRoot, "230102/230102_2.jpg", new DateTime(2023, 1, 2, 13, 59, 4));
            files.Add(source1, "eee.cr3", destinationRoot, "230201/RAW/230201_1.cr3", new DateTime(2023, 2, 1, 13, 59, 5));
            files.Add(source1, "eee.jpg", destinationRoot, "230201/230201_1.jpg", new DateTime(2023, 2, 1, 13, 59, 5));
            files.Add(source1, "fff.cr3", destinationRoot, "230201/RAW/230201_2.cr3", new DateTime(2023, 2, 1, 13, 59, 6));
            files.Add(source1, "fff.jpg", destinationRoot, "230201/230201_2.jpg", new DateTime(2023, 2, 1, 13, 59, 6));
            files.Add(source1, "ggg.cr3", destinationRoot, "240101/RAW/240101_1.cr3", new DateTime(2024, 1, 1, 13, 59, 7));
            files.Add(source1, "ggg.jpg", destinationRoot, "240101/240101_1.jpg", new DateTime(2024, 1, 1, 13, 59, 7));
            files.Add(source1, "hhh.cr3", destinationRoot, "240101/RAW/240101_2.cr3", new DateTime(2024, 1, 1, 13, 59, 8));
            files.Add(source1, "hhh.jpg", destinationRoot, "240101/240101_2.jpg", new DateTime(2024, 1, 1, 13, 59, 8));
            files.Add(source1, "iii.cr3", destinationRoot, "240202/RAW/240202_1.cr3", new DateTime(2024, 2, 2, 13, 59, 9));
            files.Add(source1, "iii.jpg", destinationRoot, "240202/240202_1.jpg", new DateTime(2024, 2, 2, 13, 59, 9));
            files.CreateFiles();

            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(source1), importConfig, false, token);

            files.Validate();
        }

        [Test]
        public void ImportYearDate()
        {
            renameConfig.FilenamePattern = "{cdate:yyMMdd}_{counter:auto}";
            importConfig.DestStructure = FolderStructure.year_date;
            appConfig.Validate();

            files.Add(source1, "aaa.dng", destinationRoot, "2023/230101/RAW/230101_1.dng", new DateTime(2023, 1, 1, 13, 59, 1));
            files.Add(source1, "aaa.jpg", destinationRoot, "2023/230101/230101_1.jpg", new DateTime(2023, 1, 1, 13, 59, 1));
            files.Add(source1, "bbb.crw", destinationRoot, "2023/230101/RAW/230101_2.crw", new DateTime(2023, 1, 1, 13, 59, 2));
            files.Add(source1, "bbb.jpg", destinationRoot, "2023/230101/230101_2.jpg", new DateTime(2023, 1, 1, 13, 59, 2));
            files.Add(source1, "ccc.cr2", destinationRoot, "2023/230102/RAW/230102_1.cr2", new DateTime(2023, 1, 2, 13, 59, 3));
            files.Add(source1, "ccc.jpg", destinationRoot, "2023/230102/230102_1.jpg", new DateTime(2023, 1, 2, 13, 59, 3));
            files.Add(source1, "ddd.cr3", destinationRoot, "2023/230102/RAW/230102_2.cr3", new DateTime(2023, 1, 2, 13, 59, 4));
            files.Add(source1, "ddd.jpg", destinationRoot, "2023/230102/230102_2.jpg", new DateTime(2023, 1, 2, 13, 59, 4));
            files.Add(source1, "eee.cr3", destinationRoot, "2023/230201/RAW/230201_1.cr3", new DateTime(2023, 2, 1, 13, 59, 5));
            files.Add(source1, "eee.jpg", destinationRoot, "2023/230201/230201_1.jpg", new DateTime(2023, 2, 1, 13, 59, 5));
            files.Add(source1, "fff.cr3", destinationRoot, "2023/230201/RAW/230201_2.cr3", new DateTime(2023, 2, 1, 13, 59, 6));
            files.Add(source1, "fff.jpg", destinationRoot, "2023/230201/230201_2.jpg", new DateTime(2023, 2, 1, 13, 59, 6));
            files.Add(source1, "ggg.cr3", destinationRoot, "2024/240101/RAW/240101_1.cr3", new DateTime(2024, 1, 1, 13, 59, 7));
            files.Add(source1, "ggg.jpg", destinationRoot, "2024/240101/240101_1.jpg", new DateTime(2024, 1, 1, 13, 59, 7));
            files.Add(source1, "hhh.cr3", destinationRoot, "2024/240101/RAW/240101_2.cr3", new DateTime(2024, 1, 1, 13, 59, 8));
            files.Add(source1, "hhh.jpg", destinationRoot, "2024/240101/240101_2.jpg", new DateTime(2024, 1, 1, 13, 59, 8));
            files.Add(source1, "iii.cr3", destinationRoot, "2024/240202/RAW/240202_1.cr3", new DateTime(2024, 2, 2, 13, 59, 9));
            files.Add(source1, "iii.jpg", destinationRoot, "2024/240202/240202_1.jpg", new DateTime(2024, 2, 2, 13, 59, 9));
            files.CreateFiles();

            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(source1), importConfig, false, token);

            files.Validate();
        }

        [Test]
        public void ImportYearMonthDate()
        {
            renameConfig.FilenamePattern = "{cdate:yyMMdd}_{counter:auto}";
            importConfig.DestStructure = FolderStructure.year_month_date;
            appConfig.Validate();

            files.Add(source1, "aaa.dng", destinationRoot, "2023/01/230101/RAW/230101_1.dng", new DateTime(2023, 1, 1, 13, 59, 1));
            files.Add(source1, "aaa.jpg", destinationRoot, "2023/01/230101/230101_1.jpg", new DateTime(2023, 1, 1, 13, 59, 1));
            files.Add(source1, "bbb.crw", destinationRoot, "2023/01/230101/RAW/230101_2.crw", new DateTime(2023, 1, 1, 13, 59, 2));
            files.Add(source1, "bbb.jpg", destinationRoot, "2023/01/230101/230101_2.jpg", new DateTime(2023, 1, 1, 13, 59, 2));
            files.Add(source1, "ccc.cr2", destinationRoot, "2023/01/230102/RAW/230102_1.cr2", new DateTime(2023, 1, 2, 13, 59, 3));
            files.Add(source1, "ccc.jpg", destinationRoot, "2023/01/230102/230102_1.jpg", new DateTime(2023, 1, 2, 13, 59, 3));
            files.Add(source1, "ddd.cr3", destinationRoot, "2023/01/230102/RAW/230102_2.cr3", new DateTime(2023, 1, 2, 13, 59, 4));
            files.Add(source1, "ddd.jpg", destinationRoot, "2023/01/230102/230102_2.jpg", new DateTime(2023, 1, 2, 13, 59, 4));
            files.Add(source1, "eee.cr3", destinationRoot, "2023/02/230201/RAW/230201_1.cr3", new DateTime(2023, 2, 1, 13, 59, 5));
            files.Add(source1, "eee.jpg", destinationRoot, "2023/02/230201/230201_1.jpg", new DateTime(2023, 2, 1, 13, 59, 5));
            files.Add(source1, "fff.cr3", destinationRoot, "2023/02/230201/RAW/230201_2.cr3", new DateTime(2023, 2, 1, 13, 59, 6));
            files.Add(source1, "fff.jpg", destinationRoot, "2023/02/230201/230201_2.jpg", new DateTime(2023, 2, 1, 13, 59, 6));
            files.Add(source1, "ggg.cr3", destinationRoot, "2024/01/240101/RAW/240101_1.cr3", new DateTime(2024, 1, 1, 13, 59, 7));
            files.Add(source1, "ggg.jpg", destinationRoot, "2024/01/240101/240101_1.jpg", new DateTime(2024, 1, 1, 13, 59, 7));
            files.Add(source1, "hhh.cr3", destinationRoot, "2024/01/240101/RAW/240101_2.cr3", new DateTime(2024, 1, 1, 13, 59, 8));
            files.Add(source1, "hhh.jpg", destinationRoot, "2024/01/240101/240101_2.jpg", new DateTime(2024, 1, 1, 13, 59, 8));
            files.Add(source1, "iii.cr3", destinationRoot, "2024/02/240202/RAW/240202_1.cr3", new DateTime(2024, 2, 2, 13, 59, 9));
            files.Add(source1, "iii.jpg", destinationRoot, "2024/02/240202/240202_1.jpg", new DateTime(2024, 2, 2, 13, 59, 9));
            files.CreateFiles();

            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(source1), importConfig, false, token);

            files.Validate();
        }

        [Test]
        public void ImportYearMonthDay()
        {
            renameConfig.FilenamePattern = "{cdate:yyMMdd}_{counter:auto}";
            importConfig.DestStructure = FolderStructure.year_month_day;
            appConfig.Validate();

            files.Add(source1, "aaa.dng", destinationRoot, "2023/01/01/RAW/230101_1.dng", new DateTime(2023, 1, 1, 13, 59, 1));
            files.Add(source1, "aaa.jpg", destinationRoot, "2023/01/01/230101_1.jpg", new DateTime(2023, 1, 1, 13, 59, 1));
            files.Add(source1, "bbb.crw", destinationRoot, "2023/01/01/RAW/230101_2.crw", new DateTime(2023, 1, 1, 13, 59, 2));
            files.Add(source1, "bbb.jpg", destinationRoot, "2023/01/01/230101_2.jpg", new DateTime(2023, 1, 1, 13, 59, 2));
            files.Add(source1, "ccc.cr2", destinationRoot, "2023/01/02/RAW/230102_1.cr2", new DateTime(2023, 1, 2, 13, 59, 3));
            files.Add(source1, "ccc.jpg", destinationRoot, "2023/01/02/230102_1.jpg", new DateTime(2023, 1, 2, 13, 59, 3));
            files.Add(source1, "ddd.cr3", destinationRoot, "2023/01/02/RAW/230102_2.cr3", new DateTime(2023, 1, 2, 13, 59, 4));
            files.Add(source1, "ddd.jpg", destinationRoot, "2023/01/02/230102_2.jpg", new DateTime(2023, 1, 2, 13, 59, 4));
            files.Add(source1, "eee.cr3", destinationRoot, "2023/02/01/RAW/230201_1.cr3", new DateTime(2023, 2, 1, 13, 59, 5));
            files.Add(source1, "eee.jpg", destinationRoot, "2023/02/01/230201_1.jpg", new DateTime(2023, 2, 1, 13, 59, 5));
            files.Add(source1, "fff.cr3", destinationRoot, "2023/02/01/RAW/230201_2.cr3", new DateTime(2023, 2, 1, 13, 59, 6));
            files.Add(source1, "fff.jpg", destinationRoot, "2023/02/01/230201_2.jpg", new DateTime(2023, 2, 1, 13, 59, 6));
            files.Add(source1, "ggg.cr3", destinationRoot, "2024/01/01/RAW/240101_1.cr3", new DateTime(2024, 1, 1, 13, 59, 7));
            files.Add(source1, "ggg.jpg", destinationRoot, "2024/01/01/240101_1.jpg", new DateTime(2024, 1, 1, 13, 59, 7));
            files.Add(source1, "hhh.cr3", destinationRoot, "2024/01/01/RAW/240101_2.cr3", new DateTime(2024, 1, 1, 13, 59, 8));
            files.Add(source1, "hhh.jpg", destinationRoot, "2024/01/01/240101_2.jpg", new DateTime(2024, 1, 1, 13, 59, 8));
            files.Add(source1, "iii.cr3", destinationRoot, "2024/02/02/RAW/240202_1.cr3", new DateTime(2024, 2, 2, 13, 59, 9));
            files.Add(source1, "iii.jpg", destinationRoot, "2024/02/02/240202_1.jpg", new DateTime(2024, 2, 2, 13, 59, 9));
            files.CreateFiles();

            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(source1), importConfig, false, token);

            files.Validate();
        }

        [Ignore("Monthly folders don't work yet")]
        [Test]
        public void ImportYearMonth()
        {
            renameConfig.FilenamePattern = "{cdate:yyMMdd}_{counter:auto}";
            importConfig.DestStructure = FolderStructure.year_month;
            appConfig.Validate();

            files.Add(source1, "aaa.dng", destinationRoot, "2023/01/RAW/230101_1.dng", new DateTime(2023, 1, 1, 13, 59, 1));
            files.Add(source1, "aaa.jpg", destinationRoot, "2023/01/230101_1.jpg", new DateTime(2023, 1, 1, 13, 59, 1));
            files.Add(source1, "bbb.crw", destinationRoot, "2023/01/RAW/230101_2.crw", new DateTime(2023, 1, 1, 13, 59, 2));
            files.Add(source1, "bbb.jpg", destinationRoot, "2023/01/230101_2.jpg", new DateTime(2023, 1, 1, 13, 59, 2));
            files.Add(source1, "ccc.cr2", destinationRoot, "2023/01/RAW/230102_1.cr2", new DateTime(2023, 1, 2, 13, 59, 3));
            files.Add(source1, "ccc.jpg", destinationRoot, "2023/01/230102_1.jpg", new DateTime(2023, 1, 2, 13, 59, 3));
            files.Add(source1, "ddd.cr3", destinationRoot, "2023/01/RAW/230102_2.cr3", new DateTime(2023, 1, 2, 13, 59, 4));
            files.Add(source1, "ddd.jpg", destinationRoot, "2023/01/230102_2.jpg", new DateTime(2023, 1, 2, 13, 59, 4));
            files.Add(source1, "eee.cr3", destinationRoot, "2023/02/RAW/230201_1.cr3", new DateTime(2023, 2, 1, 13, 59, 5));
            files.Add(source1, "eee.jpg", destinationRoot, "2023/02/230201_1.jpg", new DateTime(2023, 2, 1, 13, 59, 5));
            files.Add(source1, "fff.cr3", destinationRoot, "2023/02/RAW/230201_2.cr3", new DateTime(2023, 2, 1, 13, 59, 6));
            files.Add(source1, "fff.jpg", destinationRoot, "2023/02/230201_2.jpg", new DateTime(2023, 2, 1, 13, 59, 6));
            files.Add(source1, "ggg.cr3", destinationRoot, "2024/01/RAW/240101_1.cr3", new DateTime(2024, 1, 1, 13, 59, 7));
            files.Add(source1, "ggg.jpg", destinationRoot, "2024/01/240101_1.jpg", new DateTime(2024, 1, 1, 13, 59, 7));
            files.Add(source1, "hhh.cr3", destinationRoot, "2024/01/RAW/240101_2.cr3", new DateTime(2024, 1, 1, 13, 59, 8));
            files.Add(source1, "hhh.jpg", destinationRoot, "2024/01/240101_2.jpg", new DateTime(2024, 1, 1, 13, 59, 8));
            files.Add(source1, "iii.cr3", destinationRoot, "2024/02/RAW/240202_1.cr3", new DateTime(2024, 2, 2, 13, 59, 9));
            files.Add(source1, "iii.jpg", destinationRoot, "2024/02/240202_1.jpg", new DateTime(2024, 2, 2, 13, 59, 9));
            files.CreateFiles();

            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(source1), importConfig, false, token);

            files.Validate();
        }

        // The names of a folder's files, in order, without the copies' hash files (see EachCopyGetsItsHashFileWhichTheActionsTakeAlong)
        private static string[] NamesIn(string folder) => AllNamesIn(folder).Where(name => !(name.StartsWith('.') && name.EndsWith(".md5", StringComparison.OrdinalIgnoreCase))).ToArray();

        // The names of all of a folder's files, in order, the hash files too
        private static string[] AllNamesIn(string folder) => Directory.GetFiles(folder).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToArray();

        // A copy with the original's dates, as the import makes it
        private static void CopyWithDates(string from, string to)
        {
            File.Copy(from, to);
            File.SetCreationTime(to, File.GetCreationTime(from));
            File.SetLastWriteTime(to, File.GetLastWriteTime(from));
        }

        [Test]
        public void ImportSkipsThePhotosAlreadyInTheDaysFolders()
        {
            // An in-camera backup card holds photos the main card's import brought in already, which its actions renamed and
            // moved since, in a folder renamed with a subject: they are told by their size and shooting time, whatever their names
            var backup = Path.Combine(tempFolderPath, "backup", "DCIM");
            var day = Path.Combine(destinationRoot, "20220401");
            var trip = Path.Combine(destinationRoot, "20220401 Trip");
            files.Add(Path.Combine(backup, "100CANON"), "IMG_0001.cr3", day, "x", new DateTime(2022, 4, 1, 10, 0, 1));
            files.Add(Path.Combine(backup, "100CANON"), "IMG_0002.jpg", day, "x", new DateTime(2022, 4, 1, 10, 0, 2));
            files.Add(Path.Combine(backup, "100CANON"), "IMG_0003.cr3", day, "x", new DateTime(2022, 4, 1, 10, 0, 3));
            files.CreateFiles();
            Directory.CreateDirectory(Path.Combine(trip, "RAW"));
            CopyWithDates(files[0].GetSourcePath(), Path.Combine(trip, "RAW", "220401_001.cr3"));
            CopyWithDates(files[1].GetSourcePath(), Path.Combine(trip, "220401_002.jpg"));

            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(backup), NewImportConfig(null), true, token);

            NamesIn(day).Should().Equal("100CANON_IMG_0003.cr3");
            reporter.Of(MessageType.Info).Should().Contain($"2022-04-01: Importing 1 files to {day}, skipping 2 files imported already");
        }

        [Test]
        public void ImportingACardAgainCopiesNothingAndRunsTheActions()
        {
            // The same card imported again with -force, e.g. after its rename failed and its configuration was fixed: every photo
            // is there, so nothing is copied (the copy used to stop with "file exists"), and the actions run on the day
            var card = Path.Combine(tempFolderPath, "again", "DCIM");
            var day = Path.Combine(destinationRoot, "20220402");
            files.Add(Path.Combine(card, "100CANON"), "IMG_0001.cr3", day, "x", new DateTime(2022, 4, 2, 10, 0, 1));
            files.Add(Path.Combine(card, "100CANON"), "IMG_0002.cr3", day, "x", new DateTime(2022, 4, 2, 10, 0, 2));
            files.CreateFiles();
            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(card), NewImportConfig(null), false, token);
            NamesIn(day).Should().Equal("100CANON_IMG_0001.cr3", "100CANON_IMG_0002.cr3");

            var withRename = NewImportConfig(null);
            withRename.Actions.Add(new Action() { Type = ActionType.rename, Config = "rc" });
            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(card), withRename, true, token);

            NamesIn(day).Should().Equal("220402_1.cr3", "220402_2.cr3");
            reporter.Of(MessageType.Info).Should().Contain($"2022-04-02: Importing 0 files to {day}, skipping 2 files imported already");
            File.Exists(Path.Combine(destinationRoot, ".20220402.importing")).Should().BeFalse();
        }

        [Test]
        public void ACardWhoseNamesAreTakenGetsTheNextFreeNumber()
        {
            // Three cards of one camera model, with the same folder and file names but other photos, imported into one day: the
            // first card's names stay, the second's files get "card2_" in front, the third's "card3_", all of a card's files
            // alike, also those whose names are free (the copy used to stop with "file exists")
            var day = Path.Combine(destinationRoot, "20220403");
            var cards = new[] { "first", "second", "third" }.Select(c => Path.Combine(tempFolderPath, c, "DCIM")).ToArray();
            for (int c = 0; c < 3; c++)
            {
                files.Add(Path.Combine(cards[c], "100CANON"), "IMG_0001.cr3", day, "x", new DateTime(2022, 4, 3, 10 + c, 0, 1));
                files.Add(Path.Combine(cards[c], "100CANON"), "IMG_0002.cr3", day, "x", new DateTime(2022, 4, 3, 10 + c, 0, 2));
            }
            files.Add(Path.Combine(cards[1], "100CANON"), "IMG_0005.cr3", day, "x", new DateTime(2022, 4, 3, 11, 0, 5));
            files.Add(Path.Combine(cards[1], "101CANON"), "IMG_0006.cr3", day, "x", new DateTime(2022, 4, 3, 11, 0, 6));
            files.CreateFiles();

            for (int c = 0; c < 3; c++)
                new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(cards[c]), NewImportConfig(null), c > 0, token);

            NamesIn(day).Should().Equal(
                "100CANON_IMG_0001.cr3", "100CANON_IMG_0002.cr3",
                "card2_100CANON_IMG_0001.cr3", "card2_100CANON_IMG_0002.cr3", "card2_100CANON_IMG_0005.cr3", "card2_101CANON_IMG_0006.cr3",
                "card3_100CANON_IMG_0001.cr3", "card3_100CANON_IMG_0002.cr3");
            reporter.Of(MessageType.Warning).Should().Equal(
                $"The names of the files from {cards[1]} are already taken (e.g. 100CANON_IMG_0001.cr3): they get \"card2_\" in front of their names",
                $"The names of the files from {cards[2]} are already taken (e.g. 100CANON_IMG_0001.cr3): they get \"card3_\" in front of their names");
        }

        [Test]
        public void CardsCopiedIntoOneFolderGetTheirNumbersToo()
        {
            // Two cards copied into the subfolders of one DCIM folder, with the same names but other photos: the second card's
            // files get "card2_"; a photo both cards hold (an in-camera backup) is copied once
            var dcim = Path.Combine(tempFolderPath, "merged", "DCIM");
            var day = Path.Combine(destinationRoot, "20220404");
            files.Add(Path.Combine(dcim, "a", "100CANON"), "IMG_0001.cr3", day, "x", new DateTime(2022, 4, 4, 10, 0, 1));
            files.Add(Path.Combine(dcim, "a", "100CANON"), "IMG_0002.cr3", day, "x", new DateTime(2022, 4, 4, 10, 0, 2));
            files.Add(Path.Combine(dcim, "b", "100CANON"), "IMG_0001.cr3", day, "x", new DateTime(2022, 4, 4, 11, 0, 1));
            files.CreateFiles();
            CopyWithDates(files[1].GetSourcePath(), Path.Combine(dcim, "b", "100CANON", "IMG_0002.cr3"));

            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(dcim), NewImportConfig(null), false, token);

            NamesIn(day).Should().Equal("100CANON_IMG_0001.cr3", "100CANON_IMG_0002.cr3", "card2_100CANON_IMG_0001.cr3");
            reporter.Of(MessageType.Info).Should().Contain($"2022-04-04: Importing 3 files to {day}, skipping 1 files imported already");
        }

        [Test]
        public void FilesOfTheSameSizeAndTimeWithOtherContentAreAllCopied()
        {
            // Files without a shooting time of their own have only their file dates, e.g. a camera's catalog files, which also
            // have the same size: they're told apart by their content, from the day's file already there as from each other
            var card = Path.Combine(tempFolderPath, "catalogs", "DCIM");
            var day = Path.Combine(destinationRoot, "20220406");
            var time = new DateTime(2022, 4, 6, 10, 0, 0);
            Directory.CreateDirectory(Path.Combine(card, "CANONMSC"));
            Directory.CreateDirectory(day);
            foreach (var (path, content) in new[] { (Path.Combine(card, "CANONMSC", "M0100.CTG"), "catalog 1"), (Path.Combine(card, "CANONMSC", "M0101.CTG"), "catalog 2"), (Path.Combine(day, "earlier.CTG"), "catalog 3") })
            {
                File.WriteAllText(path, content);
                File.SetCreationTime(path, time);
                File.SetLastWriteTime(path, time);
            }

            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(card), NewImportConfig(null), true, token);

            NamesIn(day).Should().Equal("CANONMSC_M0100.CTG", "CANONMSC_M0101.CTG", "earlier.CTG");
        }

        [Test]
        public void TheHiddenFilesOfACardArentImported()
        {
            // A camera may hide its own files, as the catalog file here, and a Mac leaves its ._ files on a card it has seen; neither
            // is a photo. A name starting with a dot is hidden everywhere, as on Linux; the attribute is set on Windows only.
            var card = Path.Combine(tempFolderPath, "hidden", "DCIM");
            var day = Path.Combine(destinationRoot, "20220407");
            var time = new DateTime(2022, 4, 7, 10, 0, 0);
            var video = Path.Combine(card, "100CANON", "MVI_0001.MOV");
            var mac = Path.Combine(card, "100CANON", "._MVI_0001.MOV");
            var catalog = Path.Combine(card, "CANONMSC", "M0100.CTG");
            var inHiddenFolder = Path.Combine(card, "HIDDEN", "MVI_0002.MOV");
            var inMacFolder = Path.Combine(card, ".Trashes", "MVI_0003.MOV");
            foreach (var path in new[] { video, mac, catalog, inHiddenFolder, inMacFolder })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, Path.GetFileName(path));
                File.SetCreationTime(path, time);
                File.SetLastWriteTime(path, time);
            }
            if (OperatingSystem.IsWindows())
            {
                File.SetAttributes(catalog, File.GetAttributes(catalog) | FileAttributes.Hidden);
                new DirectoryInfo(Path.GetDirectoryName(inHiddenFolder)!).Attributes |= FileAttributes.Hidden;
            }
            string[] imported = OperatingSystem.IsWindows() ? ["100CANON_MVI_0001.MOV"] : ["100CANON_MVI_0001.MOV", "CANONMSC_M0100.CTG", "HIDDEN_MVI_0002.MOV"];

            Common.GetFiles(new DirectoryInfo(card), NewImportConfig(null)).Should().HaveCount(imported.Length, "the wizard shows the files it imports");
            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(card), NewImportConfig(null), true, token);

            NamesIn(day).Should().Equal(imported);
        }

        [Test]
        public void SameNamesWithinOneCardStopTheImportBeforeCopying()
        {
            // Two folders of the same name deeper in one card's folder can't be told apart by a card number: the import stops
            // before it copies anything (it used to stop halfway, leaving its marker)
            var dcim = Path.Combine(tempFolderPath, "nested", "DCIM");
            var day = Path.Combine(destinationRoot, "20220405");
            files.Add(Path.Combine(dcim, "a", "x", "100CANON"), "IMG_0001.cr3", day, "x", new DateTime(2022, 4, 5, 10, 0, 1));
            files.Add(Path.Combine(dcim, "a", "y", "100CANON"), "IMG_0001.cr3", day, "x", new DateTime(2022, 4, 5, 11, 0, 1));
            files.CreateFiles();

            System.Action import = () => new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(dcim), NewImportConfig(null), false, token);

            import.Should().Throw<IOException>().WithMessage($"Several files from {Path.Combine(dcim, "a")} would get the same name (100CANON_IMG_0001.cr3)!*");
            Directory.Exists(day).Should().BeFalse();
            File.Exists(Path.Combine(destinationRoot, ".20220405.importing")).Should().BeFalse();
        }

        [Test]
        public void EachCopyGetsItsHashFileWhichTheActionsTakeAlong()
        {
            // Hashed from the card's bytes as they're copied, so a later Hash doesn't read the copies back from the NAS: as Hash
            // would make it, hidden, with the photo's date, next to the copy, so the renames take it along (the CR3's into RAW)
            var day = Path.Combine(destinationRoot, "20220406");
            var date = new DateTime(2022, 4, 6, 10, 0, 1);
            files.Add(source1, "IMG_0001.cr3", day, "x", date);
            files.Add(source1, "IMG_0001.jpg", day, "x", date);
            files.CreateFiles();
            var config = ConfigWithRename();
            config.Actions.Add(new Action() { Type = ActionType.rename, Config = "raw" });

            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(dcim1), config, false, token);

            var photos = Directory.GetFiles(day, "*", SearchOption.AllDirectories).Where(f => !Path.GetFileName(f).StartsWith('.')).ToList();
            photos.Select(p => Path.GetFileName(Path.GetDirectoryName(p))).Should().BeEquivalentTo("RAW", "20220406");
            photos.Should().NotContain(p => Path.GetFileName(p).StartsWith("100CANON_"));
            foreach (var photo in photos) ShouldHaveItsHashFile(photo, date);
            Directory.GetFiles(day, ".*.md5", SearchOption.AllDirectories).Should().HaveCount(2);
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        [Test]
        public void WithoutHashTheCopiesGetNoHashFiles()
        {
            var day = Path.Combine(destinationRoot, "20220406");
            files.Add(source1, "IMG_0001.cr3", day, "100CANON_IMG_0001.cr3", new DateTime(2022, 4, 6, 10, 0, 1));
            files.CreateFiles();
            var config = NewImportConfig(null);
            config.Hash = false;

            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(dcim1), config, false, token);

            AllNamesIn(day).Should().Equal("100CANON_IMG_0001.cr3");
            files.Validate();
        }

        [Test]
        public void ACardFileThatIsntWholeIsCopiedWithoutAHashFile()
        {
            // Verify doesn't check the structure of a photo that matches its hash file, so a broken file of the card mustn't get
            // one: it's copied as it is, the warning names it before the card is formatted, and Hash marks it later
            var day = Path.Combine(destinationRoot, "20220406");
            files.Add(source1, "IMG_0001.jpg", day, "100CANON_IMG_0001.jpg", new DateTime(2022, 4, 6, 10, 0, 1));
            files.CreateFiles();
            var broken = File.ReadAllBytes(files[0].GetSourcePath())[..^20];
            File.WriteAllBytes(files[0].GetSourcePath(), broken);

            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(dcim1), NewImportConfig(null), false, token);

            AllNamesIn(day).Should().Equal("100CANON_IMG_0001.jpg");
            File.ReadAllBytes(Path.Combine(day, "100CANON_IMG_0001.jpg")).Should().Equal(broken);
            reporter.Of(MessageType.Warning).Should().ContainSingle().Which.Should().StartWith("100CANON_IMG_0001.jpg isn't whole, so it got no hash file: ");
        }

        [Test]
        public void OnlyTheFilesHashTakesGetHashFiles()
        {
            // A video, which FDR can't check, is hashed as it streams from the card; a file Hash leaves alone gets none, as Cleanup
            // would take its hash file for one whose file is gone
            var day = Path.Combine(destinationRoot, "20220406");
            var date = new DateTime(2022, 4, 6, 10, 0, 1);
            files.Add(source1, "MVI_0001.mov", day, "100CANON_MVI_0001.mov", date);
            files.Add(source1, "MVI_0001.xmp", day, "100CANON_MVI_0001.xmp", date);
            files.CreateFiles();

            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(dcim1), NewImportConfig(null), false, token);

            AllNamesIn(day).Should().Equal(".100CANON_MVI_0001.mov.md5", "100CANON_MVI_0001.mov", "100CANON_MVI_0001.xmp");
            ShouldHaveItsHashFile(Path.Combine(day, "100CANON_MVI_0001.mov"), date);
            files.Validate();
        }

        [Test]
        public void EveryCopyKeepsTheCardFilesDatesAndProtection()
        {
            // The import writes every copy itself: from the bytes it read (a photo it checks), as they stream with their hashes (a
            // video), or as they stream without (a file Hash leaves alone). All three are made alike, with the card file's dates
            // and its read-only mark (the camera's protection), as a copy takes them.
            var day = Path.Combine(destinationRoot, "20220406");
            var created = new DateTime(2022, 4, 6, 10, 0, 1);
            var modified = new DateTime(2022, 4, 7, 9, 30, 0);
            foreach (var name in new[] { "IMG_0001.jpg", "MVI_0002.mov", "IMG_0001.xmp" })
                files.Add(source1, name, day, "100CANON_" + name, created, modified, created);
            files.CreateFiles();
            files.ForEach(f => File.SetAttributes(f.GetSourcePath(), FileAttributes.ReadOnly));
            try
            {
                new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(dcim1), NewImportConfig(null), false, token);

                foreach (var copy in files.Select(f => f.GetDestPath()))
                {
                    File.GetLastWriteTimeUtc(copy).Should().Be(modified.ToUniversalTime(), copy);
                    // Linux keeps no creation time to set
                    if (OperatingSystem.IsWindows()) File.GetCreationTimeUtc(copy).Should().Be(created.ToUniversalTime(), copy);
                    File.GetAttributes(copy).HasFlag(FileAttributes.ReadOnly).Should().BeTrue(copy);
                }
                files.Validate();
            }
            finally
            {
                foreach (var path in files.SelectMany(f => new[] { f.GetSourcePath(), f.GetDestPath() }).Where(File.Exists))
                    File.SetAttributes(path, FileAttributes.Normal);
            }
        }

        // A RAW as a camera writes it, with its JPEG images and EXIF (see TestRaws), dated as a card's file
        private static void WriteCardRaw(string folder, string name, DateTime date)
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, name);
            File.WriteAllBytes(path, TestRaws.Cr3(TestRaws.Jpeg(64, 48), TestRaws.Jpeg(32, 24), TestRaws.Jpeg(16, 12)));
            File.SetCreationTime(path, date);
            File.SetLastWriteTime(path, date);
        }

        // The day folder an import made, besides the ones the setup makes
        private string NewDayFolder() => Directory.GetDirectories(destinationRoot).Except([dest1, dest2]).Single();

        [Test]
        public void ConvertMakesEachRawsJpgAsItsCopiedWhichTheActionsPairWithIt()
        {
            // The import holds each RAW in memory anyway, so it makes the JPG from those bytes instead of a conversion reading the
            // RAW back from the NAS: next to the copy, with its name, as a camera writes a RAW and its JPG, so the renames give both
            // one name and the RAW move leaves the JPG; with the RAW's EXIF (CopyExif, always on here) and date, and with Hash its
            // hash file too
            var date = new DateTime(2022, 4, 6, 10, 0, 1);
            WriteCardRaw(source1, "IMG_0001.CR3", date);
            var config = ConfigWithRename();
            config.Actions.Add(new Action() { Type = ActionType.rename, Config = "raw" });
            config.Convert = true;

            new Import(reporter, new ActionRunner(appConfig, reporter)).ImportFiles(new DirectoryInfo(dcim1), config, false, token);

            var day = NewDayFolder();
            var jpg = NamesIn(day).Should().ContainSingle().Which;
            var raw = NamesIn(Path.Combine(day, "RAW")).Should().ContainSingle().Which;
            Path.GetFileNameWithoutExtension(jpg).Should().Be(Path.GetFileNameWithoutExtension(raw)).And.NotStartWith("100CANON_");
            Path.GetExtension(jpg).Should().BeEquivalentTo(".jpg");
            var image = MetadataExtractor.ImageMetadataReader.ReadMetadata(Path.Combine(day, jpg)).OfType<ExifIfd0Directory>().Single();
            image.GetInt32(ExifDirectoryBase.TagOrientation).Should().Be(3);
            image.GetString(ExifDirectoryBase.TagMake).Should().Be(TestRaws.Make);
            ShouldHaveItsHashFile(Path.Combine(day, jpg), date);
            ShouldHaveItsHashFile(Path.Combine(day, "RAW", raw), date);
            reporter.Of(MessageType.Warning).Should().BeEmpty();
            reporter.Of(MessageType.Detail).Should().Contain(line => line.StartsWith("Copied 1 files to ") && line.EndsWith(" and made 1 JPGs"));
        }

        [Test]
        public void ConvertWithoutHashMakesTheJpgsWithoutHashFiles()
        {
            // The RAW is read into memory for the conversion alone
            WriteCardRaw(source1, "IMG_0001.CR3", new DateTime(2022, 4, 6, 10, 0, 1));
            var config = NewImportConfig(null);
            config.Convert = true;
            config.Hash = false;

            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(dcim1), config, false, token);

            AllNamesIn(NewDayFolder()).Should().Equal("100CANON_IMG_0001.CR3", "100CANON_IMG_0001.JPG");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        [Test]
        public void TheImportWritesEachJpgUnderItsNameAtOnce()
        {
            // The JPG is new, as the import's copies are, so it needs no temporary name and rename (Convert's guard against a
            // cut-off JPG that its next run would take for finished): a request less on the NAS for each of thousands of JPGs
            WriteCardRaw(source1, "IMG_0001.CR3", new DateTime(2022, 4, 6, 10, 0, 1));
            var day = Directory.CreateDirectory(Path.Combine(destinationRoot, "20220406")).FullName;
            var config = NewImportConfig(null);
            config.Convert = true;
            var names = new ConcurrentQueue<string>();
            using var watcher = new FileSystemWatcher(day);
            watcher.Created += (_, e) => names.Enqueue(e.Name ?? "");
            watcher.Renamed += (_, e) => names.Enqueue(e.Name ?? "");
            watcher.EnableRaisingEvents = true;

            // Into the day's folder made before, so the watcher sees every file written in it
            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(dcim1), config, true, token);

            NamesIn(day).Should().Equal("100CANON_IMG_0001.CR3", "100CANON_IMG_0001.JPG");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
            // The events come in order, so once a file written after the import is seen, the import's files were seen too
            File.WriteAllText(Path.Combine(day, "last"), "");
            SpinWait.SpinUntil(() => names.Contains("last"), TimeSpan.FromSeconds(10)).Should().BeTrue();
            names.Should().Contain("100CANON_IMG_0001.JPG").And.NotContain(name => name.EndsWith(Conversion.TemporaryEnd));
        }

        [Test]
        public void AJpgNeverTakesThePlaceOfAFile()
        {
            // Written under its name at once, it still never writes over a file of that name: a forced import into a day's folder
            // that has it keeps it, and the RAW gets no JPG, with a warning
            WriteCardRaw(source1, "IMG_0001.CR3", new DateTime(2022, 4, 6, 10, 0, 1));
            var day = Directory.CreateDirectory(Path.Combine(destinationRoot, "20220406")).FullName;
            var other = Path.Combine(day, "100CANON_IMG_0001.JPG");
            File.WriteAllBytes(other, TestRaws.Jpeg(80, 60));
            var config = NewImportConfig(null);
            config.Convert = true;

            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(dcim1), config, true, token);

            File.ReadAllBytes(other).Should().Equal(TestRaws.Jpeg(80, 60));
            NamesIn(day).Should().Equal("100CANON_IMG_0001.CR3", "100CANON_IMG_0001.JPG");
            reporter.Of(MessageType.Warning).Should().ContainSingle().Which.Should().StartWith("100CANON_IMG_0001.CR3 got no JPG: ");
        }

        [Test]
        public void ARawImportedWithItsJpgIsntConverted()
        {
            // A camera's RAW and JPG (or the drone's DNG and JPG): the camera's JPG stays as it is, also with its name in another
            // letter case, as where the letter case doesn't count the two JPGs would take one name
            var date = new DateTime(2022, 4, 6, 10, 0, 1);
            WriteCardRaw(source1, "IMG_0001.CR3", date);
            var cameraJpg = Path.Combine(source1, "img_0001.jpg");
            File.WriteAllBytes(cameraJpg, TestRaws.Jpeg(80, 60));
            File.SetLastWriteTime(cameraJpg, date);
            var config = NewImportConfig(null);
            config.Convert = true;

            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(dcim1), config, false, token);

            var day = NewDayFolder();
            NamesIn(day).Should().Equal("100CANON_IMG_0001.CR3", "100CANON_img_0001.jpg");
            File.ReadAllBytes(Path.Combine(day, "100CANON_img_0001.jpg")).Should().Equal(File.ReadAllBytes(cameraJpg));
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        [Test]
        public void ARawThatCantBeConvertedIsCopiedWithAWarning()
        {
            // Its copy is whole, so it's no failure of the import: Convert can try it again later
            var day = Path.Combine(destinationRoot, "20220406");
            files.Add(source1, "IMG_0001.cr3", day, "100CANON_IMG_0001.cr3", new DateTime(2022, 4, 6, 10, 0, 1));
            files.CreateFiles();
            var config = NewImportConfig(null);
            config.Convert = true;

            new Import(reporter, EmptyRunner).ImportFiles(new DirectoryInfo(dcim1), config, false, token);

            NamesIn(day).Should().Equal("100CANON_IMG_0001.cr3");
            reporter.Of(MessageType.Warning).Should().ContainSingle().Which.Should().StartWith("100CANON_IMG_0001.cr3 got no JPG: ");
            files.Validate();
        }

        // A copy's hash file: as Hash would make it of the copy, hidden, with the photo's date, which the copy keeps
        private static void ShouldHaveItsHashFile(string photo, DateTime date)
        {
            var md5 = Verify.GetMd5FileName(new FileInfo(photo));
            HashFile.Parse(File.ReadAllText(md5)).ToText().Should().Be(HashFile.Compute(new FileInfo(photo)).ToText(), photo);
            File.GetAttributes(md5).HasFlag(FileAttributes.Hidden).Should().BeTrue(photo);
            File.GetLastWriteTimeUtc(md5).Should().Be(date.ToUniversalTime(), photo);
            File.GetLastWriteTimeUtc(photo).Should().Be(date.ToUniversalTime(), photo);
        }

        private Import WizardFindingCards(params string[] cards)
        {
            return new Import(reporter, new ActionRunner(appConfig, reporter)) { SourceDetector = () => cards.Select(c => new DirectoryInfo(c)).ToList() };
        }

        private ImportConfig ConfigWithRename()
        {
            var config = NewImportConfig(null);
            config.Actions.Add(new Action() { Type = ActionType.rename, Config = "rc" });
            return config;
        }

        [Test]
        public void AWizardRunCopiesEveryCardBeforeItRunsTheActionsOnce()
        {
            // Two cards of a trip in one run: once the first is copied, the drives show it and a second DCIM folder (e.g. the
            // phone's photos copied onto a disk), which is chosen. Its photos join the first card's days without -force (a day
            // both hold gets them with "card2_", as their names are taken), and the actions run once, after the last card, on
            // every day of the run, so the counter goes by the shooting time over both cards
            var card2 = Path.Combine(tempFolderPath, "card2", "DCIM");
            var first = Path.Combine(destinationRoot, "20220409");
            var both = Path.Combine(destinationRoot, "20220410");
            var second = Path.Combine(destinationRoot, "20220411");
            files.Add(source1, "IMG_0001.cr3", first, "220409_1.cr3", new DateTime(2022, 4, 9, 10, 0, 0));
            files.Add(source1, "IMG_0002.cr3", both, "220410_1.cr3", new DateTime(2022, 4, 10, 10, 0, 1));
            files.Add(source1, "IMG_0003.cr3", both, "220410_3.cr3", new DateTime(2022, 4, 10, 10, 0, 3));
            files.Add(Path.Combine(card2, "100CANON"), "IMG_0002.cr3", both, "220410_2.cr3", new DateTime(2022, 4, 10, 10, 0, 2));
            files.Add(Path.Combine(card2, "100CANON"), "IMG_0003.cr3", both, "220410_4.cr3", new DateTime(2022, 4, 10, 10, 0, 4));
            files.Add(Path.Combine(card2, "100CANON"), "IMG_0004.cr3", second, "220411_1.cr3", new DateTime(2022, 4, 11, 10, 0, 0));
            files.CreateFiles();
            var configs = new Dictionary<string, ImportConfig>() { { "trip", ConfigWithRename() } };
            foreach (var answer in new[] { 0, 0, 0, 1, 1 })     // the source, the configuration, another card, the second one found, no more cards
                reporter.Answers.Enqueue(answer);

            WizardFindingCards(dcim1, card2).ImportWizard(configs, new DirectoryInfo(dcim1), false, false, false, token).Should().BeTrue();

            files.Validate();
            var messages = reporter.Messages.Select(m => m.Message).ToList();
            messages.Should().ContainInOrder("Card 1 copied, it can be removed. Another card?", "Select the next card:", "Card 2 copied, it can be removed. Another card?");
            var renames = messages.Select((m, i) => (Message: m, Index: i)).Where(m => m.Message.StartsWith("Renaming of ")).ToList();
            renames.Select(m => m.Message.Split(" files in ")[1].Split(" folder succeeded")[0]).Should().Equal(first, both, second);
            renames.Should().OnlyContain(m => m.Index > messages.LastIndexOf("Card 2 copied, it can be removed. Another card?"), "the actions run after the last card");
            reporter.Of(MessageType.Warning).Should().Equal($"The names of the files from {card2} are already taken (e.g. 100CANON_IMG_0002.cr3): they get \"card2_\" in front of their names");
            foreach (var day in new[] { first, both, second })
                File.Exists(Import.GetImportMarker(day)).Should().BeFalse();
        }

        [Test]
        public void ALaterCardOfARunStillNeedsForceForADayImportedBefore()
        {
            // Only the run's own days take a later card's photos: a day imported before the run is skipped, as for the first card
            var card2 = Path.Combine(tempFolderPath, "card2", "DCIM");
            var before = Path.Combine(destinationRoot, "20220412 Trip");
            var day = Path.Combine(destinationRoot, "20220413");
            Directory.CreateDirectory(before);
            File.WriteAllText(Path.Combine(before, "earlier.cr3"), "earlier");
            files.Add(source1, "IMG_0001.cr3", day, "100CANON_IMG_0001.cr3", new DateTime(2022, 4, 13, 10, 0, 0));
            files.Add(Path.Combine(card2, "100CANON"), "IMG_0002.cr3", Path.Combine(destinationRoot, "20220412"), "100CANON_IMG_0002.cr3", new DateTime(2022, 4, 12, 10, 0, 0));
            files.Add(Path.Combine(card2, "100CANON"), "IMG_0003.cr3", day, "100CANON_IMG_0003.cr3", new DateTime(2022, 4, 13, 11, 0, 0));
            files.CreateFiles();
            files[1].Keep = false;
            var configs = new Dictionary<string, ImportConfig>() { { "trip", NewImportConfig(null) } };
            foreach (var answer in new[] { 0, 0, 0, 0, 1 })
                reporter.Answers.Enqueue(answer);

            WizardFindingCards(card2).ImportWizard(configs, new DirectoryInfo(dcim1), false, false, false, token).Should().BeTrue();

            files.ValidateExistance();
            reporter.Of(MessageType.Warning).Should().Equal($"2022-04-12: Destination exists (1 files in {before}), ignoring 1 files");
            Directory.Exists(Path.Combine(destinationRoot, "20220412")).Should().BeFalse();
        }

        [Test]
        public void AbortingTheQuestionForAnotherCardLeavesTheImportWaiting()
        {
            // ESC at "Another card?" stops the run after the copy, without the actions, and nothing of it is lost: the day keeps
            // its marker and the import waits, as with "Continue later", so the next run can finish it
            var day = Path.Combine(destinationRoot, "20220414");
            files.Add(source1, "IMG_0001.cr3", day, "220414_1.cr3", new DateTime(2022, 4, 14, 10, 0, 0));
            files.CreateFiles();
            var configs = new Dictionary<string, ImportConfig>() { { "trip", ConfigWithRename() } };
            Answer(0, 0);       // the source, the configuration, then ESC

            WizardFindingCards().ImportWizard(configs, new DirectoryInfo(dcim1), false, false, false, token).Should().BeFalse();

            NamesIn(day).Should().Equal("100CANON_IMG_0001.cr3");
            File.Exists(Import.GetImportMarker(day)).Should().BeTrue();
            reporter.Of(MessageType.Error).Should().Equal("Import aborted! It waits for another card or its actions: run the import again to continue it.");

            Answer(1);          // no more cards: run the actions
            WizardFindingCards().ImportWizard(configs, null, false, false, false, token).Should().BeTrue();

            files.Validate();
            File.Exists(Import.GetImportMarker(day)).Should().BeFalse();
        }

        private void Answer(params int?[] answers)
        {
            foreach (var answer in answers) reporter.Answers.Enqueue(answer);
        }

        private List<string> MessagesFrom(int first)
        {
            return reporter.Messages.Skip(first).Select(m => m.Message).ToList();
        }

        [Test]
        public void ContinueLaterLeavesTheRunWaitingForTheNextCard()
        {
            // A card copied one evening, then "Continue later": its day waits, unrenamed and marked, and the destination root
            // holds the waiting import. The next run, started with the next card's folder, continues it without asking for the
            // source or the configuration: the card joins the waiting day as the run's second card, and the actions run on both
            // cards' photos, so the counter goes by the shooting time over both
            var card2 = Path.Combine(tempFolderPath, "card2", "DCIM");
            var day = Path.Combine(destinationRoot, "20220416");
            var next = Path.Combine(destinationRoot, "20220417");
            files.Add(source1, "IMG_0001.cr3", day, "220416_1.cr3", new DateTime(2022, 4, 16, 10, 0, 1));
            files.Add(source1, "IMG_0002.cr3", day, "220416_3.cr3", new DateTime(2022, 4, 16, 10, 0, 3));
            files.Add(Path.Combine(card2, "100CANON"), "IMG_0002.cr3", day, "220416_2.cr3", new DateTime(2022, 4, 16, 10, 0, 2));
            files.Add(Path.Combine(card2, "100CANON"), "IMG_0003.cr3", next, "220417_1.cr3", new DateTime(2022, 4, 17, 10, 0, 0));
            files.CreateFiles();
            var configs = new Dictionary<string, ImportConfig>() { { "trip", ConfigWithRename() } };
            Answer(0, 0, 2);    // the source, the configuration, continue later

            WizardFindingCards().ImportWizard(configs, new DirectoryInfo(dcim1), false, false, false, token).Should().BeTrue();

            NamesIn(day).Should().Equal("100CANON_IMG_0001.cr3", "100CANON_IMG_0002.cr3");
            File.Exists(Import.GetImportMarker(day)).Should().BeTrue();
            File.Exists(WaitingImportFile.PathIn(destinationRoot)).Should().BeTrue();
            Verify.IsHelperFile(WaitingImportFile.FileName).Should().BeTrue("it isn't a photo to hash or verify");
            reporter.Of(MessageType.Success).Should().Equal("The import waits for another card or its actions: run the import again to continue it.");

            var first = reporter.Messages.Count;
            Answer(0, 0, 1);    // another card, the given folder, no more cards
            WizardFindingCards().ImportWizard(configs, new DirectoryInfo(card2), false, false, false, token).Should().BeTrue();

            files.Validate();
            var messages = MessagesFrom(first);
            messages.Should().Contain(m => m.StartsWith($"Waiting import in {destinationRoot}, started ") && m.EndsWith(": 1 card(s) copied into 1 day(s) (2022-04-16) with the configuration trip"));
            messages.Should().ContainInOrder("1 card(s) copied, waiting for the actions. Another card?", "Select the next card:", "Card 2 copied, it can be removed. Another card?");
            messages.Should().NotContain("Select source:").And.NotContain("Select configuration:");
            File.Exists(Import.GetImportMarker(day)).Should().BeFalse();
            File.Exists(Import.GetImportMarker(next)).Should().BeFalse();
            File.Exists(WaitingImportFile.PathIn(destinationRoot)).Should().BeFalse();
        }

        [Test]
        public void AWaitingImportsActionsRunWithoutACard()
        {
            // Back home, with no card in the reader: the waiting import's actions run on its days, and it's finished
            var day = Path.Combine(destinationRoot, "20220418");
            files.Add(source1, "IMG_0001.cr3", day, "220418_1.cr3", new DateTime(2022, 4, 18, 10, 0, 0));
            files.CreateFiles();
            var configs = new Dictionary<string, ImportConfig>() { { "trip", ConfigWithRename() } };
            Answer(0, 0, 2);    // the source, the configuration, continue later
            WizardFindingCards().ImportWizard(configs, new DirectoryInfo(dcim1), false, false, false, token).Should().BeTrue();

            Answer(1);          // no more cards: run the actions
            WizardFindingCards().ImportWizard(configs, null, false, false, false, token).Should().BeTrue();

            files.Validate();
            File.Exists(Import.GetImportMarker(day)).Should().BeFalse();
            File.Exists(WaitingImportFile.PathIn(destinationRoot)).Should().BeFalse();
        }

        [Test]
        public void AnAutoImportLeavesAWaitingImportAlone()
        {
            // -auto, which the web sends, imports its card as before, without a question about the waiting import, which goes
            // on waiting
            var card2 = Path.Combine(tempFolderPath, "card2", "DCIM");
            var waitingDay = Path.Combine(destinationRoot, "20220419");
            var autoDay = Path.Combine(destinationRoot, "20220420");
            files.Add(source1, "IMG_0001.cr3", waitingDay, "100CANON_IMG_0001.cr3", new DateTime(2022, 4, 19, 10, 0, 0));
            files.Add(Path.Combine(card2, "100CANON"), "IMG_0002.cr3", autoDay, "220420_1.cr3", new DateTime(2022, 4, 20, 10, 0, 0));
            files.CreateFiles();
            var configs = new Dictionary<string, ImportConfig>() { { "trip", ConfigWithRename() } };
            Answer(0, 0, 2);    // the source, the configuration, continue later
            WizardFindingCards().ImportWizard(configs, new DirectoryInfo(dcim1), false, false, false, token).Should().BeTrue();

            WizardFindingCards().ImportWizard(configs, new DirectoryInfo(card2), true, false, false, token).Should().BeTrue();

            files.Validate();
            File.Exists(Import.GetImportMarker(waitingDay)).Should().BeTrue();
            File.Exists(Import.GetImportMarker(autoDay)).Should().BeFalse();
            File.Exists(WaitingImportFile.PathIn(destinationRoot)).Should().BeTrue();
        }

        [Test]
        public void AnIndependentImportCanWaitBesideTheWaitingOne()
        {
            // An import waits, and the next run is an independent import instead (e.g. a card of another trip): the usual questions
            // for the source and the configuration, and a run of its own, which can wait too, in the same root, beside the first.
            // The run after that asks which one to continue, in the order they were started, and finishes only that one.
            var card2 = Path.Combine(tempFolderPath, "card2", "DCIM");
            var firstDay = Path.Combine(destinationRoot, "20220424");
            var otherDay = Path.Combine(destinationRoot, "20220425");
            files.Add(source1, "IMG_0001.cr3", firstDay, "220424_1.cr3", new DateTime(2022, 4, 24, 10, 0, 0));
            files.Add(Path.Combine(card2, "100CANON"), "IMG_0002.cr3", otherDay, "100CANON_IMG_0002.cr3", new DateTime(2022, 4, 25, 10, 0, 0));
            files.CreateFiles();
            var configs = new Dictionary<string, ImportConfig>() { { "trip", ConfigWithRename() } };
            Answer(0, 0, 2);    // the source, the configuration, continue later
            WizardFindingCards().ImportWizard(configs, new DirectoryInfo(dcim1), false, false, false, token).Should().BeTrue();

            var second = reporter.Messages.Count;
            Answer(3, 0, 0, 2); // an independent import, the source, the configuration, continue later
            WizardFindingCards().ImportWizard(configs, new DirectoryInfo(card2), false, false, false, token).Should().BeTrue();

            MessagesFrom(second).Should().ContainInOrder("1 card(s) copied, waiting for the actions. Another card?", "Select source:", "Select configuration:", "Card 1 copied, it can be removed. Another card?");
            WaitingImportFile.Read(destinationRoot).Select(w => w.Days.Single()).Should().Equal(new DateOnly(2022, 4, 24), new DateOnly(2022, 4, 25));

            var third = reporter.Messages.Count;
            Answer(0, 1);       // the one started first, no more cards: run the actions
            WizardFindingCards().ImportWizard(configs, null, false, false, false, token).Should().BeTrue();

            files.Validate();
            MessagesFrom(third).Should().ContainInOrder("Select the waiting import:", "1 card(s) copied, waiting for the actions. Another card?");
            File.Exists(Import.GetImportMarker(firstDay)).Should().BeFalse();
            File.Exists(Import.GetImportMarker(otherDay)).Should().BeTrue();
            WaitingImportFile.Read(destinationRoot).Select(w => w.Days.Single()).Should().Equal(new DateOnly(2022, 4, 25));
        }

        [Test]
        public void OfImportsWaitingInSeveralRootsTheUserSelectsOne()
        {
            // Imports wait in two destination roots (e.g. the camera's and the phone's): the wizard asks which one to continue, and
            // finishes only that one
            var otherRoot = Path.Combine(tempFolderPath, "ROOT2");
            Directory.CreateDirectory(otherRoot);
            var phone = NewImportConfig(null);
            phone.DestRoot = otherRoot;
            var configs = new Dictionary<string, ImportConfig>() { { "camera", NewImportConfig(null) }, { "phone", phone } };
            WaitingImportFile.Save(destinationRoot, new WaitingImportFile.WaitingImport(new DateTimeOffset(new DateTime(2022, 4, 21, 20, 0, 0)), "camera", 1, [new DateOnly(2022, 4, 21)]));
            WaitingImportFile.Save(otherRoot, new WaitingImportFile.WaitingImport(new DateTimeOffset(new DateTime(2022, 4, 22, 21, 0, 0)), "phone", 2, [new DateOnly(2022, 4, 22)]));
            Answer(1, 1);       // the phone's, no more cards

            WizardFindingCards().ImportWizard(configs, null, false, false, false, token).Should().BeTrue();

            reporter.Messages.Select(m => m.Message).Should().ContainInOrder("Select the waiting import:", "2 card(s) copied, waiting for the actions. Another card?");
            File.Exists(WaitingImportFile.PathIn(otherRoot)).Should().BeFalse();
            WaitingImportFile.Read(destinationRoot).Select(w => w.Config).Should().Equal("camera");
        }

        [Test]
        public void AWaitingImportWhoseConfigurationIsGoneIsReported()
        {
            // It can't be continued, so the wizard warns and goes on as without it
            WaitingImportFile.Save(destinationRoot, new WaitingImportFile.WaitingImport(new DateTimeOffset(new DateTime(2022, 4, 23, 10, 0, 0)), "gone", 1, [new DateOnly(2022, 4, 23)]));
            var configs = new Dictionary<string, ImportConfig>() { { "trip", NewImportConfig(null) } };

            WizardFindingCards().ImportWizard(configs, null, false, false, false, token).Should().BeFalse();

            reporter.Of(MessageType.Warning).Should().Equal($"The import waiting in {destinationRoot}, started 2022-04-23 10:00: 1 card(s) copied into 1 day(s) (2022-04-23) with the configuration gone, can't be continued: gone isn't one of the import configurations any more! Add it back to continue the import, or remove the import from {WaitingImportFile.PathIn(destinationRoot)} to give it up.");
            reporter.Of(MessageType.Error).Should().Equal("No source has been found!");
            WaitingImportFile.Read(destinationRoot).Should().ContainSingle();
        }

        [Test]
        public void AGivenConfigurationOffersOnlyItsWaitingImports()
        {
            // With -config only the imports waiting with that configuration are offered; another one's in the same root waits on,
            // without a warning, as its configuration is there
            var configs = new Dictionary<string, ImportConfig>() { { "camera", NewImportConfig(null) }, { "phone", NewImportConfig(null) } };
            WaitingImportFile.Save(destinationRoot, new WaitingImportFile.WaitingImport(new DateTimeOffset(new DateTime(2022, 4, 21, 20, 0, 0)), "camera", 1, [new DateOnly(2022, 4, 21)]));
            WaitingImportFile.Save(destinationRoot, new WaitingImportFile.WaitingImport(new DateTimeOffset(new DateTime(2022, 4, 22, 21, 0, 0)), "phone", 2, [new DateOnly(2022, 4, 22)]));
            Answer(1);          // the phone's, offered alone: no more cards

            WizardFindingCards().ImportWizard(configs, null, false, false, false, token, "phone").Should().BeTrue();

            reporter.Messages.Select(m => m.Message).Should().Contain("2 card(s) copied, waiting for the actions. Another card?").And.NotContain("Select the waiting import:");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
            WaitingImportFile.Read(destinationRoot).Select(w => w.Config).Should().Equal("camera");
        }

        [Test]
        public void AWaitingImportsFileThatCantBeReadStopsTheWizard()
        {
            var path = WaitingImportFile.PathIn(destinationRoot);
            File.WriteAllText(path, "{ cut short");
            var configs = new Dictionary<string, ImportConfig>() { { "trip", NewImportConfig(null) } };

            System.Action import = () => WizardFindingCards().ImportWizard(configs, null, false, false, false, token);

            import.Should().Throw<InvalidDataException>().WithMessage($"The file of the waiting imports ({path}) can't be read! Delete it to give them up.*");
        }

        [Test]
        public void WithoutAnotherCardOnTheDrivesTheWizardAsksAgain()
        {
            // "Another card", but none is found (not inserted yet): a warning, and the question again; aborting the choice of the
            // card asks again too
            var card2 = Path.Combine(tempFolderPath, "card2", "DCIM");
            var day = Path.Combine(destinationRoot, "20220415");
            files.Add(source1, "IMG_0001.cr3", day, "100CANON_IMG_0001.cr3", new DateTime(2022, 4, 15, 10, 0, 0));
            files.CreateFiles();
            Directory.CreateDirectory(card2);
            var configs = new Dictionary<string, ImportConfig>() { { "trip", NewImportConfig(null) } };
            var found = new Queue<List<DirectoryInfo>>([[], [new DirectoryInfo(card2)]]);
            foreach (int? answer in new int?[] { 0, 0, 0, 0, null, 1 })
                reporter.Answers.Enqueue(answer);
            var import = new Import(reporter, EmptyRunner) { SourceDetector = () => found.Dequeue() };

            import.ImportWizard(configs, new DirectoryInfo(dcim1), false, false, false, token).Should().BeTrue();

            files.Validate();
            reporter.Of(MessageType.Warning).Should().Equal("No card has been found!");
            reporter.Messages.Select(m => m.Message).Where(m => m.EndsWith("Another card?") || m == "Select the next card:").Should().Equal(
                "Card 1 copied, it can be removed. Another card?", "Card 1 copied, it can be removed. Another card?", "Select the next card:", "Card 1 copied, it can be removed. Another card?");
            File.Exists(Import.GetImportMarker(day)).Should().BeFalse();
        }

        // The waiting import's kept photos with other shooting times than their own, so a test can tell the kept ones were used
        private void ChangeKeptTimes(params (string Name, DateTime ShootingTime, TimeSpan Fraction)[] times)
        {
            var waiting = WaitingImportFile.Read(destinationRoot).Single();
            var photos = (waiting.Photos ?? []).Select(p => times.Where(t => p.Path.EndsWith(t.Name)).Select(t => p with { ShootingTime = t.ShootingTime, Fraction = t.Fraction }).FirstOrDefault() ?? p).ToList();
            WaitingImportFile.Save(destinationRoot, waiting with { Photos = photos });
        }

        [Test]
        public void AWaitingImportKeepsItsPhotosShootingTimes()
        {
            // The waiting import keeps each photo's place, size, date and shooting time, so the actions after the last card don't
            // read the earlier cards' EXIF again (about 50 ms a photo on the NAS); a photo whose size or date changed since is read
            // again. Shown by kept times that differ from the photos' own: the first photo is kept in the second's second, half a
            // second after it, and the third, kept as the earliest, was touched since, so its own time counts. The rename numbers
            // them by those times.
            var day = Path.Combine(destinationRoot, "20220426");
            files.Add(source1, "IMG_0001.cr3", day, "220426_2.cr3", new DateTime(2022, 4, 26, 10, 0, 1));
            files.Add(source1, "IMG_0002.cr3", day, "220426_1.cr3", new DateTime(2022, 4, 26, 10, 0, 3));
            files.Add(source1, "IMG_0003.cr3", day, "220426_3.cr3", new DateTime(2022, 4, 26, 10, 0, 5));
            files.CreateFiles();
            var configs = new Dictionary<string, ImportConfig>() { { "trip", ConfigWithRename() } };
            Answer(0, 0, 2);    // the source, the configuration, continue later
            WizardFindingCards().ImportWizard(configs, new DirectoryInfo(dcim1), false, false, false, token).Should().BeTrue();

            var kept = WaitingImportFile.Read(destinationRoot).Single().Photos;
            kept.Should().HaveCount(3);
            kept.Select(p => (p.Path, p.Length, p.ShootingTime)).Should().Equal(
                (Path.Combine("20220426", "100CANON_IMG_0001.cr3"), new FileInfo(files[0].GetSourcePath()).Length, new DateTime(2022, 4, 26, 10, 0, 1)),
                (Path.Combine("20220426", "100CANON_IMG_0002.cr3"), new FileInfo(files[1].GetSourcePath()).Length, new DateTime(2022, 4, 26, 10, 0, 3)),
                (Path.Combine("20220426", "100CANON_IMG_0003.cr3"), new FileInfo(files[2].GetSourcePath()).Length, new DateTime(2022, 4, 26, 10, 0, 5)));
            ChangeKeptTimes(("IMG_0001.cr3", new DateTime(2022, 4, 26, 10, 0, 3), TimeSpan.FromMilliseconds(500)), ("IMG_0003.cr3", new DateTime(2022, 4, 26, 10, 0, 0), TimeSpan.Zero));
            File.SetLastWriteTime(Path.Combine(day, "100CANON_IMG_0003.cr3"), new DateTime(2022, 4, 26, 10, 0, 6));

            Answer(1);          // no more cards: run the actions
            WizardFindingCards().ImportWizard(configs, null, false, false, false, token).Should().BeTrue();

            files.Validate();
            reporter.Of(MessageType.Info).Should().Contain("2 of 3 photos of the earlier cards are as they were: their shooting times aren't read again");
        }

        [Test]
        public void ALaterCardIsCheckedAgainstTheKeptShootingTimes()
        {
            // A later card holding the earlier card's photos (an in-camera backup) is checked against the kept shooting times,
            // without reading the copies' EXIF again. Shown by a kept time that differs from the photo's own, which makes the
            // backup's photo look like another one, so it's copied.
            var backup = Path.Combine(tempFolderPath, "backup", "DCIM");
            var day = Path.Combine(destinationRoot, "20220427");
            files.Add(source1, "IMG_0001.cr3", day, "100CANON_IMG_0001.cr3", new DateTime(2022, 4, 27, 10, 0, 1));
            files.Add(source1, "IMG_0002.cr3", day, "100CANON_IMG_0002.cr3", new DateTime(2022, 4, 27, 10, 0, 2));
            files.CreateFiles();
            Directory.CreateDirectory(Path.Combine(backup, "100CANON"));
            CopyWithDates(files[0].GetSourcePath(), Path.Combine(backup, "100CANON", "IMG_0001.cr3"));
            CopyWithDates(files[1].GetSourcePath(), Path.Combine(backup, "100CANON", "IMG_0002.cr3"));
            var configs = new Dictionary<string, ImportConfig>() { { "trip", NewImportConfig(null) } };
            Answer(0, 0, 2);    // the source, the configuration, continue later
            WizardFindingCards().ImportWizard(configs, new DirectoryInfo(dcim1), false, false, false, token).Should().BeTrue();
            ChangeKeptTimes(("IMG_0002.cr3", new DateTime(2022, 4, 27, 11, 0, 0), TimeSpan.Zero));

            Answer(0, 0, 1);    // another card, the backup, no more cards
            WizardFindingCards().ImportWizard(configs, new DirectoryInfo(backup), false, false, false, token).Should().BeTrue();

            NamesIn(day).Should().Equal("100CANON_IMG_0001.cr3", "100CANON_IMG_0002.cr3", "card2_100CANON_IMG_0002.cr3");
            reporter.Of(MessageType.Info).Should().Contain($"2022-04-27: Importing 1 files to {day}, skipping 1 files imported already");
        }
    }
}
