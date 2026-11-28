using NUnit.Framework;
using System.Diagnostics;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class TestBase
    {
        private ConsoleTraceListener consoleTracer;

        // A new one for each test: what the operations report, for the test to check
        protected RecordingReporter reporter;

        [OneTimeSetUp]
        public virtual void OneTimeSetUp()
        {
            consoleTracer = new ConsoleTraceListener();
            Trace.Listeners.Add(consoleTracer);
        }

        [OneTimeTearDown]
        public virtual void OneTimeTearDown()
        {
            Trace.Flush();
            Trace.Listeners.Remove(consoleTracer);
            consoleTracer?.Close();
            consoleTracer?.Dispose();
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
