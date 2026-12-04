using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;

namespace FailureFlags
{
    /// <summary>
    /// What the SDK logs to when the caller passes no logger. Without it, every failure (sidecar
    /// down, bad response, missed deadline, unappliable effect) is indistinguishable from "no
    /// experiment running".
    ///
    /// Warnings and above only, and each message template at most once per <see cref="Window"/>:
    /// these fire per request, and a dead sidecar under load must not become a log flood.
    /// Pass NullLogger to the constructor to silence it entirely.
    /// </summary>
    internal sealed class StderrLogger : ILogger
    {
        internal static readonly StderrLogger Instance = new(() => DateTime.UtcNow, Console.Error);

        internal static readonly TimeSpan Window = TimeSpan.FromSeconds(60);

        private readonly Func<DateTime> _now;
        private readonly TextWriter _out;

        // Keyed by template, a small fixed set defined in this assembly, so this stays bounded.
        private readonly ConcurrentDictionary<string, DateTime> _lastWritten = new();

        internal StderrLogger(Func<DateTime> now, TextWriter output)
        {
            _now = now;
            _out = output;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, System.Exception? exception, Func<TState, System.Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            string message = formatter(state, exception);
            string key = Template(state) ?? message;
            DateTime now = _now();
            bool due = true;
            _lastWritten.AddOrUpdate(
                key,
                now,
                (_, last) =>
                {
                    due = now - last >= Window;
                    return due ? now : last;
                });
            if (!due)
            {
                return;
            }
            // Best effort. This logs from inside FetchAsync's catch blocks, so a throw here would
            // turn "sidecar unreachable" into an exception in the caller's request.
            try
            {
                _out.WriteLine($"{logLevel}: FailureFlags: {message}");
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private static string? Template<TState>(TState state)
        {
            if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
            {
                foreach (var pair in pairs)
                {
                    if (pair.Key == "{OriginalFormat}")
                    {
                        return pair.Value as string;
                    }
                }
            }
            return null;
        }
    }
}
