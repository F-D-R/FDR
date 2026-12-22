using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class TuningFoldersTest : TuningTestBase
    {
        private static TuningSettings SettingsWith(string workFolder, params string[] sampleFolders) => new()
        {
            WorkFolder = workFolder,
            SampleFolders = sampleFolders.Select(folder => new SampleFolder() { Folder = folder }).ToList()
        };

        [Test]
        public void AVariableIsFilledIn()
        {
            var photos = NewFolder("photos", "2024");
            var work = NewFolder("work");
            var configurations = ConfigurationsWith(("library", tempFolderPath));

            TuningFolders.SampleFolderOf(configurations, " <library>/photos/2024/ ").Should().Be(new FolderOnThisComputer(photos, null, null));
            TuningFolders.WorkFolderOf(configurations, "<library>/work").Should().Be(new FolderOnThisComputer(work, null, null));
        }

        [Test]
        public void AVariableWithoutAValueSaysWhereToSetIt()
        {
            var found = TuningFolders.SampleFolderOf(ConfigurationsWith(("library", null)), "<library>/2024");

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
            TuningFolders.SampleFolderOf(ConfigurationsWith(), folder).Error.Should().NotBeNull();
            TuningFolders.WorkFolderOf(ConfigurationsWith(), folder).Error.Should().NotBeNull();
        }

        [Test]
        public void ADriveAloneIsntAFullPath()
        {
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Only Windows has drives.");

            TuningFolders.SampleFolderOf(ConfigurationsWith(("drive", "C:")), "<drive>").Error.Should().Be("C: isn't a full path.");
        }

        [Test]
        public void ASampleFolderHasToBeThere()
        {
            var path = Path.Combine(tempFolderPath, "missing");

            TuningFolders.SampleFolderOf(ConfigurationsWith(), path).Should().Be(new FolderOnThisComputer(path, $"{path} can't be found.", null));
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

            TuningFolders.SampleFolderOf(ConfigurationsWith(), path).Error.Should().Be($"{path} is a file, not a folder.");
            TuningFolders.WorkFolderOf(ConfigurationsWith(), path).Error.Should().Be($"{path} is a file, not a folder.");
        }

        [Test]
        public void GoodSettingsHaveNoErrors()
        {
            var photos = NewFolder("photos");
            var year = NewFolder("photos", "2024");
            var alike = NewFolder("photos 2");

            // A folder below another one is fine, and so is a name that only starts alike
            var (workFolder, sampleFolders) = TuningFolders.ErrorsOf(ConfigurationsWith(), SettingsWith(Path.Combine(tempFolderPath, "photos work"), photos, year, alike));

            workFolder.Should().BeNull();
            sampleFolders.Should().BeEmpty();
        }

        [TestCase("")]
        [TestCase("  ")]
        public void TheWorkFolderHasToBeChosen(string workFolder)
        {
            var (error, sampleFolders) = TuningFolders.ErrorsOf(ConfigurationsWith(), SettingsWith(workFolder, NewFolder("photos")));

            error.Should().StartWith("Choose the folder");
            sampleFolders.Should().BeEmpty();
        }

        [Test]
        public void AFolderTwiceIsAnErrorAtTheSecondOne()
        {
            var photos = NewFolder("photos");
            var configurations = ConfigurationsWith(("library", tempFolderPath));

            var (_, sampleFolders) = TuningFolders.ErrorsOf(configurations, SettingsWith(NewFolder("work"), photos, "<library>/photos/"));

            sampleFolders.Keys.Should().Equal(1);
            sampleFolders[1].Should().Be($"{photos} is in the list already.");
        }

        [Test]
        public void EachFolderHasItsOwnError()
        {
            var (_, sampleFolders) = TuningFolders.ErrorsOf(ConfigurationsWith(), SettingsWith(NewFolder("work"), "", NewFolder("photos"), Path.Combine(tempFolderPath, "missing")));

            sampleFolders.Keys.Should().BeEquivalentTo([0, 2]);
            sampleFolders[0].Should().Be("Choose a folder.");
            sampleFolders[2].Should().Contain("can't be found");
        }

        [TestCase("photos")]
        [TestCase("photos/2024/work")]
        public void TheWorkFolderCantBeInASampleFolder(string workFolder)
        {
            NewFolder("photos", "2024");

            var (_, sampleFolders) = TuningFolders.ErrorsOf(ConfigurationsWith(), SettingsWith(Path.Combine(tempFolderPath, workFolder), Path.Combine(tempFolderPath, "photos")));

            sampleFolders[0].Should().StartWith("The work folder can't be in a sample folder");
        }

        [Test]
        public void ASampleFolderCantBeInTheWorkFolder()
        {
            var (_, sampleFolders) = TuningFolders.ErrorsOf(ConfigurationsWith(), SettingsWith(NewFolder("work"), NewFolder("work", "photos", "2024")));

            sampleFolders[0].Should().StartWith("A sample folder can't be in the work folder");
        }
    }
}
