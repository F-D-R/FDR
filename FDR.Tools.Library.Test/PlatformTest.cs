using System;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // Only the paths are asked of the system, nothing is read or written there
    [TestFixture]
    public class PlatformTest
    {
        [Test]
        public void ThisComputerIsAsTheSystemSays()
        {
            Platform.ThisComputer.IsWindows.Should().Be(OperatingSystem.IsWindows());
            Platform.ThisComputer.ApplicationDataFolderPath.Should().Be(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            Platform.ThisComputer.LocalApplicationDataFolderPath.Should().Be(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        }

        // A system without such a place gives it empty
        [Test]
        public void APlaceCantBeNone()
        {
            var withoutApplicationData = () => new Platform(true, null!, "local");
            var withoutLocalApplicationData = () => new Platform(true, "settings", null!);

            withoutApplicationData.Should().Throw<ArgumentNullException>();
            withoutLocalApplicationData.Should().Throw<ArgumentNullException>();
            new Platform(false, "", "").ApplicationDataFolderPath.Should().BeEmpty();
        }

        [Test]
        public void TheConfigurationsAndMeasureCantBeWithoutAPlatform()
        {
            var configurations = () => new ConfigService(null!, ".", null);
            var measure = () => new Measure(new RecordingReporter(), null!, new JpgAndRawFolders("", "RAW"), new RateSettings());

            configurations.Should().Throw<ArgumentNullException>();
            measure.Should().Throw<ArgumentNullException>();
        }
    }
}
