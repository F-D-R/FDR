using System.IO;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class TestFileTest : TempFolderTestBase
    {
        // The test helper makes a JPG image of a .jpg in any letter case (a camera names it .JPG), and checks it as an image, not
        // as a text that names its file, as the other files are
        [TestCase("a.jpg", true)]
        [TestCase("a.JPG", true)]
        [TestCase("a.Jpg", true)]
        [TestCase("a.CR3", false)]
        public void AJpgOfAnyLetterCaseIsAnImage(string name, bool image)
        {
            var file = files.Add(tempFolderPath, name);
            files.CreateFiles();

            File.ReadAllText(file.FullName).Contains(file.FullName).Should().Be(!image, "an image doesn't name its file, the other files do");
            System.Action validate = () => files.Validate();
            validate.Should().NotThrow();
        }
    }
}
