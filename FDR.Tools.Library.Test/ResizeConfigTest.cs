using System.IO;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class ResizeConfigTest
    {
        [Test]
        public void ResizeConfigTests()
        {
            var config = new ResizeConfig();
            config.Should().NotBeNull();
            System.Action validate = () => config.Validate();

            config.FilenamePattern = "{name}";
            config.ResizeMethod = ResizeMethod.fit_in;
            config.MaxWidth = 100;
            config.MaxHeight = 100;
            config.FileFilter = "*.jpg";

            config.FilenamePattern.Should().NotBeNullOrWhiteSpace();
            validate.Should().NotThrow();

            config.FilenamePattern = null;
            validate.Should().Throw<InvalidDataException>();

            config.FilenamePattern = "{name}";
            validate.Should().NotThrow();

            config.MaxWidth = 0;
            validate.Should().Throw<InvalidDataException>();

            config.MaxWidth = 600;
            validate.Should().NotThrow();

            config.MaxHeight = 0;
            validate.Should().Throw<InvalidDataException>();

            config.MaxHeight = 600;
            validate.Should().NotThrow();

            config.FileFilter = null!;
            config.FileFilter.Should().NotBeNullOrWhiteSpace();

            config.FileFilter = "*.JPG";
            config.FileFilter.Should().Be("*.JPG");
        }

        [TestCase(0f, false)]
        [TestCase(-1f, false)]
        [TestCase(float.NaN, false)]
        [TestCase(0.3f, true)]
        public void TheSharpeningSigmaIsMoreThanZero(float sigma, bool valid)
        {
            var config = new ResizeConfig() { MaxWidth = 100, MaxHeight = 100, SharpeningSigma = sigma };

            System.Action validate = () => config.Validate();

            if (valid)
                validate.Should().NotThrow();
            else
                validate.Should().Throw<InvalidDataException>().WithMessage("Sharpening sigma must be more than 0!");
        }
    }
}