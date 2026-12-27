using System;
using System.Threading.Tasks;

namespace FDR.Tools.Library
{
    // Looks at a place on the network, given up after a time limit, as one that can't be reached can keep Windows waiting for tens of
    // seconds
    internal static class TimedLook
    {
        // The reason if there's no answer. On a thread of its own, so busy pool threads don't count against the time limit.
        public static (T? Seen, string? Reason) At<T>(Func<T> look, TimeSpan timeLimit)
        {
            try
            {
                var looking = Task.Factory.StartNew(look, TaskCreationOptions.LongRunning);
                return looking.Wait(timeLimit) ? (looking.Result, null) : (default, $"it didn't answer within {timeLimit.TotalSeconds:0.#} s");
            }
            catch (AggregateException error)
            {
                return (default, error.InnerException?.Message ?? error.Message);
            }
        }
    }
}
