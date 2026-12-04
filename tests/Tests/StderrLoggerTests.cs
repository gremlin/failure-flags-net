using Microsoft.Extensions.Logging;
using System;
using System.IO;
using Xunit;

namespace FailureFlags
{
    public class StderrLoggerTests
    {
        private DateTime _now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private readonly StringWriter _out = new();
        private readonly StderrLogger _logger;

        public StderrLoggerTests()
        {
            _logger = new StderrLogger(() => _now, _out);
        }

        private string[] Lines()
        {
            return _out.ToString().Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
        }

        [Fact]
        public void WritesWarningsAndErrors_WithTheirArguments()
        {
            _logger.LogWarning("first {Thing}", "a");
            _logger.LogError("second {Thing}", "b");

            Assert.Equal(new[] { "Warning: FailureFlags: first a", "Error: FailureFlags: second b" }, Lines());
        }

        [Fact]
        public void IgnoresInformationAndBelow()
        {
            _logger.LogInformation("chatty");
            _logger.LogDebug("chattier");

            Assert.Empty(Lines());
        }

        [Fact]
        public void WritesEachTemplateOncePerWindow_WhateverItsArguments()
        {
            // A dead sidecar fails every request; that must not be a line per request.
            for (int i = 0; i < 100; i++)
            {
                _logger.LogError("sidecar at {Endpoint} did not answer", i);
            }
            _logger.LogError("a different failure");

            Assert.Equal(new[] { "Error: FailureFlags: sidecar at 0 did not answer", "Error: FailureFlags: a different failure" }, Lines());
        }

        [Fact]
        public void WritesATemplateAgain_OnceTheWindowHasPassed()
        {
            _logger.LogError("still broken {N}", 1);
            _now += StderrLogger.Window - TimeSpan.FromSeconds(1);
            _logger.LogError("still broken {N}", 2);
            _now += TimeSpan.FromSeconds(1);
            _logger.LogError("still broken {N}", 3);

            Assert.Equal(new[] { "Error: FailureFlags: still broken 1", "Error: FailureFlags: still broken 3" }, Lines());
        }
    
        [Fact]
        public void NeverThrows_WhenStderrIsGone()
        {
            var closed = new StringWriter();
            closed.Dispose();
            var logger = new StderrLogger(() => _now, closed);

            var exception = Record.Exception(() => logger.LogError("sidecar unreachable"));

            Assert.Null(exception);
        }
    }
}
