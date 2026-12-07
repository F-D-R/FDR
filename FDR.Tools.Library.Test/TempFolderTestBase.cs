using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace FDR.Tools.Library.Test
{
    public class TempFolderTestBase : TestBase
    {
        protected string tempFolderPath = null!;
        protected DirectoryInfo tempFolder = null!;
        protected readonly TestFiles files = new();

        public override void OneTimeSetUp()
        {
            base.OneTimeSetUp();
            tempFolderPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            tempFolder = new DirectoryInfo(tempFolderPath);
            tempFolder.Create();

            try
            {
                Process.Start("fsutil.exe", $"file setCaseSensitiveInfo \"{tempFolderPath}\" enable").WaitForExit(10000);
            }
            catch (Exception) { }
        }

        public override void OneTimeTearDown()
        {
            if (tempFolder.Exists) tempFolder.Delete(true);
            base.OneTimeTearDown();
        }

        public override void SetUp()
        {
            base.SetUp();
            files.Clear();
        }

        public override void TearDown()
        {
            // Delete everything the test created, folders too, so the next test starts with an empty temp folder
            if (tempFolder.Exists)
            {
                tempFolder.GetDirectories().ToList().ForEach(d => d.Delete(true));
                tempFolder.GetFiles().ToList().ForEach(f => f.Delete());
            }
            base.TearDown();
        }
    }
}
