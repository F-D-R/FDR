using System.IO;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class MoveConfigTest
    {
        [Test]
        public void MoveConfigTests()
        {
            var config = new MoveConfig();
            config.Should().NotBeNull();
            config.RelativeFolder = "RAW";
            System.Action validate = () => config.Validate();

            validate.Should().NotThrow();

            config.FileFilter = null;
            config.FileFilter.Should().NotBeNullOrWhiteSpace();

            config.FileFilter = "*.CR3";
            validate.Should().NotThrow();

            // Without a relative folder the files are only renamed, which is allowed
            config.RelativeFolder = null;
            validate.Should().NotThrow();

            config.RelativeFolder = "RAW";
            validate.Should().NotThrow();
        }
   }
}