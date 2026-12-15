using System;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    // -simulate (point 9 of the import's enhancements): the names worked out and checked as a rename does, nothing renamed,
    // and each file listed with the name it would get
    [TestFixture]
    public class RenameSimulationTest : TempFolderTestBase
    {
        [Test]
        public void ASimulationRenamesNothingAndListsTheNewNames()
        {
            // The paths relative to the folder, so a move into a subfolder shows; the start and end lines say it's a simulation
            files.Add(tempFolderPath, "b.pri", tempFolderPath, "b.pri", new DateTime(2000, 1, 2));
            files.Add(tempFolderPath, "a.pri", tempFolderPath, "a.pri", new DateTime(2000, 1, 1));
            files.CreateFiles();
            var config = new RenameConfig() { FilenamePattern = "sub/{cdate:yyMMdd}_{counter:2}" };

            new Rename(reporter).RenameFilesInFolder(tempFolder, config, null, true);

            files.Validate();
            tempFolder.GetFiles("*", SearchOption.AllDirectories).Select(f => f.Name).Should().BeEquivalentTo("a.pri", "b.pri");
            tempFolder.GetDirectories().Should().BeEmpty("no folder is made, and no plan written");
            reporter.ListedNameChanges.Should().Equal(new NameChange("a.pri", Path.Combine("sub", "000101_01.pri")), new NameChange("b.pri", Path.Combine("sub", "000102_02.pri")));
            reporter.Of(MessageType.Info).Should().Contain($"Simulating the rename of *.* files in {tempFolderPath} to \"sub/{{cdate:yyMMdd}}_{{counter:2}}\" (nothing is renamed)");
            reporter.Of(MessageType.Success).Should().Equal($"Rename simulation of 2 files in {tempFolderPath} finished: 2 files would be renamed, 0 keep their names.");
            reporter.Of(MessageType.Error).Should().BeEmpty();
        }

        [Test]
        public void TheListIsInTheOrderOfTheNewNamesWithTheirNumbersByValue()
        {
            // As the folder shows them after the rename, a number by its value (b9 before b10), not in the order the files were
            // found in; a file that keeps its name isn't listed, only counted, and named with -verbose
            files.Add(tempFolderPath, "b10.PRI", tempFolderPath, "b10.PRI", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "b9.PRI", tempFolderPath, "b9.PRI", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "a.PRI", tempFolderPath, "a.PRI", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "k.pri", tempFolderPath, "k.pri", new DateTime(2000, 1, 1));
            files.CreateFiles();
            var config = new RenameConfig() { FilenamePattern = "{name}", ExtensionCase = CharacterCasing.lower };

            new Rename(reporter).RenameFilesInFolder(tempFolder, config, null, true);

            files.Validate();
            reporter.ListedNameChanges.Should().Equal(new NameChange("a.PRI", "a.pri"), new NameChange("b9.PRI", "b9.pri"), new NameChange("b10.PRI", "b10.pri"));
            reporter.Of(MessageType.Success).Should().Equal($"Rename simulation of 4 files in {tempFolderPath} finished: 3 files would be renamed, 1 keep their names.");
            reporter.Of(MessageType.Verbose).Should().Contain(line => line.EndsWith("k.pri matches the new name..."));
        }

        [Test]
        public void TheListIsInTheOrderOfTheNewNamesWhateverTheirFolder()
        {
            // A recursive rename numbers the JPGs and their RAWs in the RAW folder apart, in the order they were taken: by the
            // names, the list shows why each has every other number
            var raw = Path.Combine(tempFolderPath, "RAW");
            files.Add(tempFolderPath, "IMG_0001.JPG", tempFolderPath, "IMG_0001.JPG", new DateTime(2000, 1, 1, 0, 0, 1));
            files.Add(raw, "IMG_0001.CR3", raw, "IMG_0001.CR3", new DateTime(2000, 1, 1, 0, 0, 2));
            files.Add(tempFolderPath, "IMG_0002.JPG", tempFolderPath, "IMG_0002.JPG", new DateTime(2000, 1, 1, 0, 0, 3));
            files.Add(raw, "IMG_0002.CR3", raw, "IMG_0002.CR3", new DateTime(2000, 1, 1, 0, 0, 4));
            files.CreateFiles();
            var config = new RenameConfig() { FilenamePattern = "{cdate:yyMMdd}_{counter:2}", Recursive = true };

            new Rename(reporter).RenameFilesInFolder(tempFolder, config, null, true);

            files.Validate();
            reporter.ListedNameChanges.Select(change => change.To).Should().Equal("000101_01.jpg", Path.Combine("RAW", "000101_02.cr3"), "000101_03.jpg", Path.Combine("RAW", "000101_04.cr3"));
        }

        [Test]
        public void TheSameNewNameInTwoFoldersIsInTheOrderOfTheFolders()
        {
            // The folders by the value of their numbers too: 9 before 10, which the file system lists the other way round
            var nine = Path.Combine(tempFolderPath, "9");
            var ten = Path.Combine(tempFolderPath, "10");
            files.Add(ten, "a.pri", ten, "a.pri", new DateTime(2000, 1, 1));
            files.Add(nine, "a.pri", nine, "a.pri", new DateTime(2000, 1, 1));
            files.CreateFiles();
            var config = new RenameConfig() { FilenamePattern = "{name}_x", Recursive = true };

            new Rename(reporter).RenameFilesInFolder(tempFolder, config, null, true);

            reporter.ListedNameChanges.Select(change => change.To).Should().Equal(Path.Combine("9", "a_x.pri"), Path.Combine("10", "a_x.pri"));
        }

        [Test]
        public void TheProgramsOwnFilesAreNotListed()
        {
            // A photo's hash and error files would move with it, unlisted; a sidecar of the user's renamed with its photo is listed
            files.Add(tempFolderPath, "a.jpg", tempFolderPath, "a.jpg", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "a.xmp", tempFolderPath, "a.xmp", new DateTime(2000, 1, 1));
            files.CreateFiles();
            File.WriteAllText(Path.Combine(tempFolderPath, ".a.jpg.md5"), "hash");
            File.WriteAllText(Path.Combine(tempFolderPath, "a.jpg.error"), "error");
            var config = new RenameConfig() { FileFilter = "*.jpg", FilenamePattern = "{name}_x" };

            new Rename(reporter).RenameFilesInFolder(tempFolder, config, null, true);

            reporter.ListedNameChanges.Should().Equal(new NameChange("a.jpg", "a_x.jpg"), new NameChange("a.xmp", "a_x.xmp"));
            tempFolder.GetFiles().Select(f => f.Name).Should().BeEquivalentTo("a.jpg", "a.xmp", ".a.jpg.md5", "a.jpg.error");
        }

        [Test]
        public void AClashStopsTheSimulationAsItWouldStopTheRename()
        {
            files.Add(tempFolderPath, "a.pri", tempFolderPath, "a.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "b.pri", tempFolderPath, "b.pri", new DateTime(2000, 1, 2));
            files.CreateFiles();
            var config = new RenameConfig() { FilenamePattern = "same" };

            System.Action simulate = () => new Rename(reporter).RenameFilesInFolder(tempFolder, config, null, true);

            simulate.Should().Throw<IOException>().WithMessage("Would fail to rename ?.pri to same.pri: 2 files would get that name");
            files.Validate();
            reporter.ListedNameChanges.Should().BeEmpty();
        }

        [Test]
        public void WithoutStopOnErrorTheClashesAreErrorsAndTheRestIsListed()
        {
            files.Add(tempFolderPath, "a.pri", tempFolderPath, "a.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "b.pri", tempFolderPath, "b.pri", new DateTime(2000, 1, 2));
            files.Add(tempFolderPath, "c.txt", tempFolderPath, "c.txt", new DateTime(2000, 1, 3));
            files.CreateFiles();
            var config = new RenameConfig() { FilenamePattern = "{cdate:yyMM}", StopOnError = false };

            new Rename(reporter).RenameFilesInFolder(tempFolder, config, null, true);

            files.Validate();
            reporter.ListedNameChanges.Should().Equal(new NameChange("c.txt", "0001.txt"));
            var errors = reporter.Of(MessageType.Error);
            errors.Take(2).Should().BeEquivalentTo("Would fail to rename a.pri to 0001.pri: 2 files would get that name", "Would fail to rename b.pri to 0001.pri: 2 files would get that name");
            errors.Skip(2).Should().Equal($"Rename simulation of 3 files in {tempFolderPath} finished with 2 errors: 1 files would be renamed, 2 keep their names.");
            reporter.Of(MessageType.Success).Should().BeEmpty();
        }

        [Test]
        public void AFileWhoseNameCantBeWorkedOutKeepsItsName()
        {
            // A ":" can't be in a name, so neither file gets one: both are errors, and both would keep their names
            files.Add(tempFolderPath, "a.pri", tempFolderPath, "a.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "b.pri", tempFolderPath, "b.pri", new DateTime(2000, 1, 2));
            files.CreateFiles();
            var config = new RenameConfig() { FilenamePattern = "{cdate:HH:mm}", StopOnError = false };

            new Rename(reporter).RenameFilesInFolder(tempFolder, config, null, true);

            files.Validate();
            reporter.ListedNameChanges.Should().BeEmpty();
            reporter.Of(MessageType.Error).Should().HaveCount(3).And.EndWith($"Rename simulation of 2 files in {tempFolderPath} finished with 2 errors: 0 files would be renamed, 2 keep their names.");
        }

        [Test]
        public void AGroupThatClashesWouldKeepItsNamesToo()
        {
            files.Add(tempFolderPath, "a.jpg", tempFolderPath, "a.jpg", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "a.xmp", tempFolderPath, "a.xmp", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "b.jpg", tempFolderPath, "b.jpg", new DateTime(2000, 1, 2));
            files.CreateFiles();
            var config = new RenameConfig() { FileFilter = "*.jpg", FilenamePattern = "same", StopOnError = false };

            new Rename(reporter).RenameFilesInFolder(tempFolder, config, null, true);

            files.Validate();
            reporter.ListedNameChanges.Should().BeEmpty();
            reporter.Of(MessageType.Error).Should().Contain("a.xmp would keep its name too, with a.jpg of its group");
            reporter.Of(MessageType.Error).Last().Should().EndWith("finished with 3 errors: 0 files would be renamed, 3 keep their names.");
        }

        [Test]
        public void AnUnfinishedRenameIsNotSimulated()
        {
            // A rename finishes it first, which a simulation can't foresee; its plan file stays, even one that can't be read,
            // which a rename would delete
            files.Add(tempFolderPath, "a.pri", tempFolderPath, "a.pri", new DateTime(2000, 1, 1));
            files.CreateFiles();
            var planFile = RenamePlanFile.PathIn(tempFolder);
            File.WriteAllText(planFile, "cut short");
            var config = new RenameConfig() { FilenamePattern = "{name}_x" };

            System.Action simulate = () => new Rename(reporter).RenameFilesInFolder(tempFolder, config, null, true);

            simulate.Should().Throw<IOException>().WithMessage($"An earlier rename of this folder didn't finish ({RenamePlanFile.FileName} is there): a rename would finish it first*");
            File.ReadAllText(planFile).Should().Be("cut short");
            files.Validate();
            reporter.ListedNameChanges.Should().BeEmpty();
        }

        [Test]
        public void ACancelledSimulationSaysNothingWasRenamed()
        {
            files.Add(tempFolderPath, "a.pri", tempFolderPath, "a.pri", new DateTime(2000, 1, 1));
            files.CreateFiles();
            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "Loading EXIF date", 1, MessageType.Detail);
            var config = new RenameConfig() { FilenamePattern = "{cdate:yyMMdd}_{counter:auto}" };

            System.Action simulate = () => new Rename(reporter).RenameFilesInFolder(tempFolder, config, null, true, tokenSource.Token);

            simulate.Should().Throw<OperationCanceledException>().WithMessage("Rename simulation cancelled! Nothing was renamed.");
            files.Validate();
        }
    }
}
