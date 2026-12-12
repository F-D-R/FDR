using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using FDR.Tools.Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // Closing the web while a run doesn't stop in time, e.g. a big file on a slow NAS: the web closes after the host's shutdown
    // time all the same, and says so in its console. A web of its own, which the test closes, with a shutdown time of a moment
    // instead of 30 seconds, and its log kept for the test.
    public class ShutdownTimeTest : WebTestBase
    {
        private readonly WebLog log = new();

        protected override void ChangeTheWeb(WebApplicationBuilder builder)
        {
            builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(1));
            builder.Logging.AddProvider(log);
        }

        [Test]
        public async Task ClosingTheWebWaitsForItsRunsOnlyItsShutdownTime()
        {
            using var released = new ManualResetEventSlim();
            var run = RunsOfTheWeb.Start(Operation.Hash, [NewFolder("photos")], false, (reporter, token) => released.Wait());
            try
            {
                var closing = Stopwatch.StartNew();

                await ShutDownTheWeb();

                closing.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
                run.Task.IsCompleted.Should().BeFalse();
                log.Lines.Should().Contain("Warning: The runs didn't stop within the shutdown time, so the files they were working on may be incomplete.");
            }
            finally
            {
                released.Set();
                await run.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }

        // The lines the console shows, by the web's log levels in appsettings.json
        private sealed class WebLog : ILoggerProvider
        {
            private readonly ConcurrentQueue<string> lines = new();

            public IReadOnlyCollection<string> Lines => lines.ToArray();

            public ILogger CreateLogger(string categoryName) => new Logger(lines);

            public void Dispose()
            {
            }

            private sealed class Logger(ConcurrentQueue<string> lines) : ILogger
            {
                public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

                public bool IsEnabled(LogLevel logLevel) => true;

                public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => lines.Enqueue($"{logLevel}: {formatter(state, exception)}");
            }
        }
    }
}
