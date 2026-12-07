using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class TestBase
    {
        // A new one for each test: what the operations report, for the test to check (it shows it on the console too)
        protected RecordingReporter reporter = null!;

        [OneTimeSetUp]
        public virtual void OneTimeSetUp()
        {
        }

        [OneTimeTearDown]
        public virtual void OneTimeTearDown()
        {
        }

        [SetUp]
        public virtual void SetUp()
        {
            reporter = new RecordingReporter();
        }

        [TearDown]
        public virtual void TearDown()
        {
        }
    }
}
