using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace FailureFlags
{
    /// <summary>
    /// Latency waits (Thread.Sleep, or Task.Delay when async) for some duration as specified by the "latency" property in an Effect statement for each
    /// experiment in a provided list of experiments. This implementation supports the following statement forms:
    ///
    /// 1. An object form with a required "ms" property and an optional "jitter" property, each in milliseconds.
    /// 2. A string containing a number representing a consistent number of milliseconds to delay.
    /// 3. A number representing a consistent number of milliseconds to delay.
    ///
    /// Anything else is logged and skipped. An effect that cannot be applied must say so somewhere;
    /// an operator watching a green experiment inject nothing has no other way to find out why.
    /// </summary>
    /// <example>
    /// {
    ///  ...
    ///   "latency": {
    ///       "ms": 1000,
    ///       "jitter": 100
    ///   }
    ///  ...
    /// }
    ///
    /// or
    ///
    /// {
    ///  ...
    ///   "latency": 1000
    ///  ...
    /// }
    ///
    /// or
    ///
    /// {
    ///  ...
    ///   "latency": "1000"
    ///  ...
    /// }
    /// </example>
    public class Latency : IAsyncBehavior
    {
        private readonly ILogger _logger;

        public Latency() : this(null)
        {
        }

        public Latency(ILogger? logger)
        {
            _logger = logger ?? NullLogger.Instance;
        }

        public void ApplyBehavior(Experiment[] experiments)
        {
            foreach (int ms in Delays(experiments))
            {
                Timeout(ms);
            }
        }

        public async Task ApplyBehaviorAsync(Experiment[] experiments, CancellationToken cancellationToken = default)
        {
            foreach (int ms in Delays(experiments))
            {
                await DelayAsync(ms, cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Every delay the experiments ask for, validated before any of them is applied.
        /// </summary>
        private List<int> Delays(Experiment[] experiments)
        {
            var delays = new List<int>();
            foreach (var experiment in experiments)
            {
                if (!experiment.Effect.TryGetValue("latency", out var latency))
                {
                    continue;
                }
                if (latency is Dictionary<string, object> latencyMap)
                {
                    if (TryObjectForm(latencyMap, out int ms))
                    {
                        delays.Add(ms);
                    }
                }
                else if (TryScalarMilliseconds(latency, "latency", out int ms))
                {
                    delays.Add(ms);
                }
            }
            return delays;
        }

        private bool TryObjectForm(Dictionary<string, object> latencyMap, out int milliseconds)
        {
            milliseconds = 0;
            if (!latencyMap.TryGetValue("ms", out var ms))
            {
                _logger.LogWarning(
                    "latency effect has no \"ms\" property, injecting nothing; its properties were: {Properties}",
                    string.Join(", ", latencyMap.Keys));
                return false;
            }
            if (!TryScalarMilliseconds(ms, "latency ms", out int latencyToInject))
            {
                return false;
            }

            // Jitter is optional. Requiring it means {"latency": {"ms": 500}} injects nothing at all.
            int jitterMs = 0;
            if (latencyMap.TryGetValue("jitter", out var jitter))
            {
                TryScalarMilliseconds(jitter, "latency jitter", out jitterMs);
            }

            // long, then clamp: ms near Int32.MaxValue plus jitter would otherwise wrap negative.
            long total = latencyToInject + (long)(Rng.NextDouble() * jitterMs);
            milliseconds = (int)Math.Min(total, int.MaxValue);
            return true;
        }

        /// <summary>
        /// Converts a scalar latency value to milliseconds.
        ///
        /// Returns false, having logged, for shapes the SDK does not understand. Throws for a value
        /// that is the right kind of thing but not a number ("invalid", "1e999"), because that is
        /// operator error in an experiment definition and worth surfacing loudly.
        /// </summary>
        private bool TryScalarMilliseconds(object? value, string what, out int milliseconds)
        {
            if (!IsScalar(value))
            {
                milliseconds = 0;
                _logger.LogWarning(
                    "{What} is a {Type}, which is neither a number nor a string; injecting nothing",
                    what,
                    value?.GetType().Name ?? "null");
                return false;
            }
            if (!TryToMilliseconds(value, out milliseconds))
            {
                throw new FailureFlagException("Invalid value for latency passed");
            }
            return true;
        }

        private static bool IsScalar(object? value)
        {
            return value is int || value is long || value is double || value is float || value is string;
        }

        /// <summary>
        /// Pure conversion to whole, non-negative milliseconds.
        ///
        /// Accepts more than <see cref="int"/> deliberately: EffectConverter maps a JSON number to
        /// int only when TryGetInt32 succeeds and to double otherwise, so {"ms": 1000.0} and
        /// anything above Int32.MaxValue arrive here as a double.
        /// </summary>
        internal static bool TryToMilliseconds(object? value, out int milliseconds)
        {
            switch (value)
            {
                case int i:
                    return TryFromDouble(i, out milliseconds);
                case long l:
                    return TryFromDouble(l, out milliseconds);
                case double d:
                    return TryFromDouble(d, out milliseconds);
                case float f:
                    return TryFromDouble(f, out milliseconds);
                case string s:
                    if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedDouble))
                    {
                        return TryFromDouble(parsedDouble, out milliseconds);
                    }
                    milliseconds = 0;
                    return false;
                default:
                    milliseconds = 0;
                    return false;
            }
        }

        private static bool TryFromDouble(double value, out int milliseconds)
        {
            // Negative is rejected, not clamped: -1 is Timeout.Infinite to both Thread.Sleep and
            // Task.Delay, so a typo in an experiment would park the request forever.
            if (double.IsNaN(value) || value < 0 || value > int.MaxValue)
            {
                milliseconds = 0;
                return false;
            }
            milliseconds = (int)value;
            return true;
        }

        /// <summary>
        /// Async counterpart of <see cref="Timeout"/>. Holds no thread while it waits.
        /// </summary>
        protected virtual Task DelayAsync(int ms, CancellationToken cancellationToken)
        {
            return Task.Delay(ms, cancellationToken);
        }

        protected virtual void Timeout(int ms)
        {
            try
            {
                Thread.Sleep(ms);
            }
            catch (ArgumentOutOfRangeException e)
            {
                throw new FailureFlagException($"Invalid value for latency passed {e.Message}");
            }
            catch (ThreadInterruptedException)
            {
                Thread.CurrentThread.Interrupt();
            }
        }
    }
}
