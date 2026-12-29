using System;
using System.IO;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class TuningFoldersTest : TuningTestBase
    {
        private static string? ErrorOf(AppConfig configurations, string workFolder, params string[] libraryFolders) => TuningFolders.ErrorOf(configurations, workFolder, libraryFolders);

        [Test]
        public void AVariableIsFilledIn()
        {
            var work = NewFolder("work");
            var configurations = ConfigurationsWith(("library", tempFolderPath));

            TuningFolders.WorkFolderOf(configurations, " <library>/work/ ").Should().Be(new FolderOnThisComputer(work, null, null));
        }

        [Test]
        public void AVariableWithoutAValueSaysWhereToSetIt()
        {
            var found = TuningFolders.WorkFolderOf(ConfigurationsWith(("library", null)), "<library>/2024");

            found.Path.Should().BeNull();
            found.Error.Should().Contain("<library>/2024").And.Contain("in the web");
        }

        [TestCase("<other>/2024", "other")]
        [TestCase("<library/2024", "<variable>")]
        public void AWrongVariableIsAnError(string folder, string expected)
        {
            var found = TuningFolders.WorkFolderOf(ConfigurationsWith(("library", tempFolderPath)), folder);

            found.Path.Should().BeNull();
            found.Error.Should().Contain(expected);
        }

        [TestCase("")]
        [TestCase("  ")]
        [TestCase("photos/2024")]
        public void AFolderHasToBeAFullPath(string folder)
        {
            TuningFolders.WorkFolderOf(ConfigurationsWith(), folder).Error.Should().NotBeNull();
        }

        [Test]
        public void ADriveAloneIsntAFullPath()
        {
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Only Windows has drives.");

            TuningFolders.WorkFolderOf(ConfigurationsWith(("drive", "C:")), "<drive>").Error.Should().Be("C: isn't a full path.");
        }

        // It's made when it's needed, but a mistyped name above it is an error
        [Test]
        public void AWorkFolderCanBeANewOneInAFolderThatsThere()
        {
            var path = Path.Combine(tempFolderPath, "work");
            var found = TuningFolders.WorkFolderOf(ConfigurationsWith(), path);
            found.Path.Should().Be(path);
            found.Error.Should().BeNull();
            found.Note.Should().NotBeNull();
            Directory.Exists(path).Should().BeFalse("asking shouldn't make it");

            TuningFolders.WorkFolderOf(ConfigurationsWith(), Path.Combine(path, "below")).Error.Should().Contain($"{path} can't be found");
        }

        [Test]
        public void AFileIsntAFolder()
        {
            var path = Path.Combine(tempFolderPath, "photo.jpg");
            File.WriteAllText(path, "");

            TuningFolders.WorkFolderOf(ConfigurationsWith(), path).Error.Should().Be($"{path} is a file, not a folder.");
        }

        [Test]
        public void AFolderBesideTheLibrarysIsFine()
        {
            NewFolder("photos");
            var configurations = ConfigurationsWith(("library", tempFolderPath), ("other", null));

            // A name that only starts alike, a folder without a value here, and no library yet
            ErrorOf(configurations, "<library>/photos work", "<library>/photos", "<library>/photos w", "<other>/photos").Should().BeNull();
            ErrorOf(configurations, "<library>/work").Should().BeNull();
        }

        [TestCase("")]
        [TestCase("  ")]
        public void TheWorkFolderHasToBeChosen(string workFolder)
        {
            ErrorOf(ConfigurationsWith(), workFolder, NewFolder("photos")).Should().StartWith("Choose the folder");
        }

        [Test]
        public void AWorkFolderThatCantBeUsedIsAnError()
        {
            ErrorOf(ConfigurationsWith(), Path.Combine(tempFolderPath, "missing", "work")).Should().Contain("can't be found");
        }

        [TestCase("photos")]
        [TestCase("photos/2024/work")]
        public void TheWorkFolderCantBeInAFolderOfTheLibrary(string workFolder)
        {
            NewFolder("photos", "2024");

            ErrorOf(ConfigurationsWith(("library", tempFolderPath)), $"<library>/{workFolder}", "<library>/other", "<library>/photos").Should().StartWith("The work folder can't be in a folder of the photo library");
        }

        [Test]
        public void AFolderOfTheLibraryCantBeInTheWorkFolder()
        {
            ErrorOf(ConfigurationsWith(), NewFolder("work"), NewFolder("work", "photos", "2024")).Should().StartWith("A folder of the photo library can't be in the work folder");
        }
    }
}
