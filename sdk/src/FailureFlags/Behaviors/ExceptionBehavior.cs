using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FailureFlags
{

    /// <summary>
    /// ExceptionBehavior processes <code>exception</code> properties in experiment effects.
    ///
    /// Behaviors implement specific effects or symptoms of failures that an application will experience in calls to
    /// FailureFlags.invoke(...). When processing multiple experiments, delays should be applied before other failure types
    /// and those failure types that can be processed without changing flow should be applied first. If multiple experiments
    /// result in changing control flow (like exceptions, shutdowns, panics, etc.) then the behavior chain may not realize
    /// some effects.
    /// </summary>
    public class ExceptionBehavior : IAsyncBehavior
    {
        private readonly ILogger _logger;

        public ExceptionBehavior() : this(null)
        {
        }

        public ExceptionBehavior(ILogger? logger)
        {
            _logger = logger ?? NullLogger.Instance;
        }

        public void ApplyBehavior(Experiment[] experiments)
        {
            var exceptions = experiments
                .Where(experiment => experiment.Effect.ContainsKey("exception"))
                .Select(experiment => experiment.Effect["exception"])
                .ToList();

            foreach (var e in exceptions)
            {
                // A string is the message, as in every other SDK, so one catch (FailureFlagException)
                // handles every injected fault.
                if (e is string message)
                {
                    throw Injected(message);
                }

                if (e is Dictionary<string, object> map)
                {
                    if (map.TryGetValue("message", out var exceptionMessage))
                    {
                        throw Injected(exceptionMessage);
                    }
                    _logger.LogWarning(
                        "exception effect has no \"message\" property, throwing nothing; its properties were: {Properties}",
                        string.Join(", ", map.Keys));
                    continue;
                }

                _logger.LogWarning(
                    "exception effect is a {Type}, which is neither a string nor an object; throwing nothing",
                    e?.GetType().Name ?? "null");
            }
        }

        public Task ApplyBehaviorAsync(Experiment[] experiments, CancellationToken cancellationToken = default)
        {
            // Throws nothing synchronously; the injected exception travels in the task, as awaiters expect.
            try
            {
                ApplyBehavior(experiments);
                return Task.CompletedTask;
            }
            catch (System.Exception e)
            {
                return Task.FromException(e);
            }
        }

        private static FailureFlagException Injected(object message)
        {
            return new FailureFlagException($"Exception injected by failure flag: {message}");
        }
    }
}
