using System;
using Xunit;

namespace FailureFlags
{
    /// <summary>
    /// Covers the pure configuration functions. These are deliberately static and side effect free
    /// so the whole precedence table can be asserted without mutating process environment, which
    /// xunit runs test classes in parallel against.
    /// </summary>
    public class ConfigurationTests
    {
        [Theory]
        [InlineData("true", true)]
        [InlineData("TRUE", true)]
        [InlineData("True", true)]
        [InlineData("yes", true)]
        [InlineData("YES", true)]
        [InlineData("1", true)]
        [InlineData(" true ", true)]
        [InlineData("false", false)]
        [InlineData("FALSE", false)]
        [InlineData("no", false)]
        [InlineData("0", false)]
        [InlineData("", false)]
        [InlineData("   ", false)]
        [InlineData("banana", false)]
        [InlineData(null, false)]
        public void ParseEnabled_OnlyAcceptsDocumentedValues(string raw, bool expected)
        {
            Assert.Equal(expected, GremlinFailureFlags.ParseEnabled(raw));
        }

        [Fact]
        public void ResolveEndpoint_DefaultsToLocalhost5032()
        {
            Assert.Equal("http://localhost:5032/experiment", GremlinFailureFlags.ResolveEndpoint(null, null, null, null, out _));
        }

        [Fact]
        public void ResolveEndpoint_PrefersTheExplicitArgumentOverEverything()
        {
            var endpoint = GremlinFailureFlags.ResolveEndpoint(
                "http://explicit:1/experiment",
                "http://from-endpoint-var:2/experiment",
                "from-host-var",
                "3", out _);

            Assert.Equal("http://explicit:1/experiment", endpoint);
        }

        [Fact]
        public void ResolveEndpoint_PrefersTheEndpointVariableOverHostAndPort()
        {
            var endpoint = GremlinFailureFlags.ResolveEndpoint(
                null,
                "http://from-endpoint-var:2/experiment",
                "from-host-var",
                "3", out _);

            Assert.Equal("http://from-endpoint-var:2/experiment", endpoint);
        }

        [Fact]
        public void ResolveEndpoint_AcceptsHostAlone()
        {
            Assert.Equal("http://sidecar:5032/experiment", GremlinFailureFlags.ResolveEndpoint(null, null, "sidecar", null, out _));
        }

        [Fact]
        public void ResolveEndpoint_AcceptsPortAlone()
        {
            Assert.Equal("http://localhost:9999/experiment", GremlinFailureFlags.ResolveEndpoint(null, null, null, "9999", out _));
        }

        [Theory]
        [InlineData("not-a-number")]
        [InlineData("0")]
        [InlineData("-1")]
        [InlineData("65536")]
        [InlineData("host:")]
        [InlineData("host:port")]
        [InlineData("::1:5099")]
        public void ResolveEndpoint_FallsBackToTheDefaultPortWithAWarning_WhenPortIsUnusable(string port)
        {
            Assert.Equal("http://localhost:5032/experiment", GremlinFailureFlags.ResolveEndpoint(null, null, null, port, out string warning));
            Assert.Contains(port, warning);
        }

        [Fact]
        public void ResolveEndpoint_TreatsAnEmptyPortAsUnset()
        {
            Assert.Equal("http://localhost:5032/experiment", GremlinFailureFlags.ResolveEndpoint(null, null, null, " ", out string warning));
            Assert.Null(warning);
        }

        // GREMLIN_SIDECAR_PORT is the sidecar's listen address, documented as host:port. One value set
        // on both containers must link them.
        [Theory]
        [InlineData("5099", "http://localhost:5099/experiment")]
        [InlineData(":5099", "http://localhost:5099/experiment")]
        [InlineData("localhost:5099", "http://localhost:5099/experiment")]
        [InlineData("0.0.0.0:5099", "http://localhost:5099/experiment")]
        [InlineData("[::]:5099", "http://localhost:5099/experiment")]
        [InlineData("sidecar:5099", "http://sidecar:5099/experiment")]
        [InlineData("[::1]:5099", "http://[::1]:5099/experiment")]
        public void ResolveEndpoint_AcceptsTheSidecarsOwnPortFormats(string port, string expected)
        {
            Assert.Equal(expected, GremlinFailureFlags.ResolveEndpoint(null, null, null, port, out string warning));
            Assert.Null(warning);
        }

        [Fact]
        public void ResolveEndpoint_PrefersTheHostVariableOverAHostInThePortVariable()
        {
            Assert.Equal("http://explicit:5099/experiment", GremlinFailureFlags.ResolveEndpoint(null, null, "explicit", "sidecar:5099", out _));
        }

        [Theory]
        [InlineData(true, 50, 500)]   // the process's first lookup pays for connection setup and JIT
        [InlineData(false, 50, 50)]   // every later one, on any client, gets what was configured
        [InlineData(true, 2000, 2000)] // a floor, never a cut
        public void ResolveDeadline_RaisesOnlyTheProcesssFirstLookupToTheFloor(bool first, int configuredMs, int expectedMs)
        {
            Assert.Equal(
                TimeSpan.FromMilliseconds(expectedMs),
                GremlinFailureFlags.ResolveDeadline(first, TimeSpan.FromMilliseconds(configuredMs)));
        }

        [Fact]
        public void ResolveTimeout_DefaultsTo50Milliseconds()
        {
            Assert.Equal(TimeSpan.FromMilliseconds(50), GremlinFailureFlags.ResolveTimeout(null, null));
        }

        [Fact]
        public void ResolveTimeout_PrefersTheExplicitArgument()
        {
            Assert.Equal(TimeSpan.FromMilliseconds(1234), GremlinFailureFlags.ResolveTimeout(1234, "999"));
        }

        [Fact]
        public void ResolveTimeout_ReadsTheEnvironmentVariable()
        {
            Assert.Equal(TimeSpan.FromMilliseconds(999), GremlinFailureFlags.ResolveTimeout(null, "999"));
        }

        [Theory]
        [InlineData("not-a-number")]
        [InlineData("0")]
        [InlineData("-5")]
        [InlineData("")]
        public void ResolveTimeout_FallsBackToTheDefault_WhenValueIsUnusable(string timeout)
        {
            Assert.Equal(TimeSpan.FromMilliseconds(50), GremlinFailureFlags.ResolveTimeout(null, timeout));
        }
    }
}
