using Microsoft.Extensions.Logging;
using Moq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;
using Xunit;

namespace FailureFlags
{
    public class GremlinFailureFlagsIntegTests : IDisposable
    {
        private static readonly JsonSerializerOptions jsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new EffectConverter() }
        };

        private readonly Mock<ILogger<GremlinFailureFlags>> _loggerMock;
        private readonly GremlinFailureFlags _gremlinFailureFlags;
        private readonly WireMockServer _wireMockServer;

        public GremlinFailureFlagsIntegTests()
        {
            _loggerMock = new Mock<ILogger<GremlinFailureFlags>>();
            // An ephemeral port, not the production 5032. xunit constructs this class once per test
            // and Stop() does not guarantee the socket is released by the time the next test binds,
            // so a fixed port lets a draining server from the previous test answer this one's
            // request with the previous one's stub. That surfaces as an unrelated test failing with
            // whatever effect its neighbour happened to configure.
            _wireMockServer = WireMockServer.Start();

            // The 50ms production default is deliberately too short for WireMock startup plus a
            // cold loopback connection. A timeout here is swallowed into an empty result, so it
            // would show up as "the experiment didn't fire" rather than as a failure. The timeout
            // path has its own test below.
            _gremlinFailureFlags = new GremlinFailureFlags(
                null,
                _loggerMock.Object,
                true,
                endpoint: $"{_wireMockServer.Urls[0]}/experiment",
                timeoutMs: 5000);
        }

        public void Dispose()
        {
            _wireMockServer.Stop();
        }

        [Fact]
        public void Invoke_DoesNothing_WhenNoExperimentReturned()
        {
            _wireMockServer
                .Given(
                    Request.Create()
                        .WithPath("/experiment")
                        .UsingPost())
                .RespondWith(
                    Response.Create()
                        .WithStatusCode(200)
                        .WithHeader("Content-Type", "application/json"));

            var failureFlag = new FailureFlag
            {
                Name = "test-1",
                Labels = new Dictionary<string, string>(),
                Debug = true
            };

            Experiment[] experiments = _gremlinFailureFlags.Invoke(failureFlag);
            Assert.Empty(experiments);
        }

        [Fact]
        public void Invoke_IntroducesLatency_WhenExperimentReturnedAndLatencyInEffect()
        {
            var effect = new Dictionary<string, object> { { "latency", 500 } };
            var experiment = new Experiment { Effect = effect, Rate = 1.0f };
            _wireMockServer
                .Given(
                    Request.Create()
                        .WithPath("/experiment")
                        .UsingPost())
                .RespondWith(
                    Response.Create()
                        .WithStatusCode(200)
                        .WithHeader("Content-Type", "application/json")
                        .WithBody(JsonSerializer.Serialize(new Experiment[] { experiment }, jsonOptions)));
            var labels = new Dictionary<string, string> { { "key", "value" } };
            var failureFlag = new FailureFlag
            {
                Name = "test-1",
                Labels = labels,
                Debug = true
            };
            var stopwatch = new Stopwatch();
            stopwatch.Start();
            _gremlinFailureFlags.Invoke(failureFlag);
            stopwatch.Stop();
            Assert.True(stopwatch.ElapsedMilliseconds < 700);
        }

        [Fact]
        public void Invoke_BehaviorCalled_WhenExperiment100PercentProbable()
        {
            var effect = new Dictionary<string, object> { { "latency", 500 } };
            var behaviorMock = new Mock<IBehavior>();
            var experiment = new Experiment { Effect = effect, Rate = 1.0f };
            _wireMockServer
                .Given(
                    Request.Create()
                        .WithPath("/experiment")
                        .UsingPost())
                .RespondWith(
                    Response.Create()
                        .WithStatusCode(200)
                        .WithHeader("Content-Type", "application/json")
                        .WithBody(JsonSerializer.Serialize(new Experiment[] { experiment }, jsonOptions)));
            var failureFlag = new FailureFlag
            {
                Name = "test-1",
                Labels = new Dictionary<string, string>(),
                Debug = true
            };
            _gremlinFailureFlags.Invoke(failureFlag, behaviorMock.Object);
            behaviorMock.Verify(l => l.ApplyBehavior(It.IsAny<Experiment[]>()), Times.Once);
        }

        [Fact]
        public void Invoke_BehaviorNotCalledWhenDisabled()
        {
            var effect = new Dictionary<string, object> { { "latency", 500 } };
            var experiment = new Experiment { Effect = effect, Rate = 1.0f };
            _wireMockServer
                .Given(
                    Request.Create()
                        .WithPath("/experiment")
                        .UsingPost())
                .RespondWith(
                    Response.Create()
                        .WithStatusCode(200)
                        .WithHeader("Content-Type", "application/json")
                        .WithBody(JsonSerializer.Serialize(new Experiment[] { experiment }, jsonOptions)));
            var behaviorMock = new Mock<IBehavior>();
            var failureFlag = new FailureFlag
            {
                Name = "test-1",
                Labels = new Dictionary<string, string>(),
                Debug = true
            };
            var gremlinFailureFlags = new GremlinFailureFlags(null, _loggerMock.Object, false);
            gremlinFailureFlags.Invoke(failureFlag, behaviorMock.Object);
            behaviorMock.Verify(l => l.ApplyBehavior(It.IsAny<Experiment[]>()), Times.Never);
        }

        [Fact]
        public void Invoke_IntroducesLatency_WhenExperimentReturnedAndLatencyInEffectAndLatencyBehaviorPassed()
        {
            var effect = new Dictionary<string, object> { { "latency", 500 } };
            var experiment = new Experiment { Effect = effect, Rate = 1.0f };
            _wireMockServer
                .Given(
                    Request.Create()
                        .WithPath("/experiment")
                        .UsingPost())
                .RespondWith(
                    Response.Create()
                        .WithStatusCode(200)
                        .WithHeader("Content-Type", "application/json")
                        .WithBody(JsonSerializer.Serialize(new Experiment[] { experiment }, jsonOptions)));
            var labels = new Dictionary<string, string> { { "key", "value" } };
            var failureFlag = new FailureFlag
            {
                Name = "test-1",
                Labels = labels,
                Debug = true
            };
            Stopwatch stopwatch = new Stopwatch();
            stopwatch.Start();
            _gremlinFailureFlags.Invoke(failureFlag, new Latency());
            stopwatch.Stop();
            Assert.True(stopwatch.ElapsedMilliseconds < 700);
        }

        [Fact]
        public void Invoke_IntroducesTwoLatency_WhenTwoExperimentsReturnedAndLatencyInEffectAndLatencyBehaviorPassed()
        {
            var effect = new Dictionary<string, object> { { "latency", 500 } };
            var exp1 = new Experiment { Effect = effect, Rate = 1.0f };
            var exp2 = new Experiment { Effect = effect, Rate = 1.0f };
            var experiments = new List<Experiment> { exp1, exp2 };
            _wireMockServer
                .Given(
                    Request.Create()
                        .WithPath("/experiment")
                        .UsingPost())
                .RespondWith(
                    Response.Create()
                        .WithStatusCode(200)
                        .WithHeader("Content-Type", "application/json")
                        .WithBody(JsonSerializer.Serialize(experiments, jsonOptions)));
            var labels = new Dictionary<string, string> { { "key", "value" } };
            var failureFlag = new FailureFlag
            {
                Name = "test-1",
                Labels = labels,
                Debug = true
            };
            var stopwatch = new Stopwatch();
            stopwatch.Start();
            _gremlinFailureFlags.Invoke(failureFlag, new Latency());
            stopwatch.Stop();
            Assert.True(stopwatch.ElapsedMilliseconds > 900);
        }

        [Fact]
        public void Invoke_IntroducesLatency_WhenExperimentReturnedAndLatencyInEffectInObject()
        {
            var latencyEffect = new Dictionary<string, object> { { "ms", 500 }, { "jitter", 100 } };
            var effect = new Dictionary<string, object> { { "latency", latencyEffect } };
            var experiment = new Experiment { Effect = effect, Rate = 1.0f };
            _wireMockServer
                .Given(
                    Request.Create()
                        .WithPath("/experiment")
                        .UsingPost())
                .RespondWith(
                    Response.Create()
                        .WithStatusCode(200)
                        .WithHeader("Content-Type", "application/json")
                        .WithBody(JsonSerializer.Serialize(new Experiment[] { experiment }, jsonOptions)));
            var labels = new Dictionary<string, string> { { "key", "value" } };
            var failureFlag = new FailureFlag
            {
                Name = "test-1",
                Labels = labels,
                Debug = true
            };
            var stopwatch = new Stopwatch();
            stopwatch.Start();
            _gremlinFailureFlags.Invoke(failureFlag);
            stopwatch.Stop();
            Assert.True(stopwatch.ElapsedMilliseconds > 500 && stopwatch.ElapsedMilliseconds < 800);
        }

        [Fact]
        public void Invoke_IntroducesLatency_WhenExperimentReturnedAndLatencyAndExceptionInEffectInObject()
        {
            var latencyEffect = new Dictionary<string, object> { { "ms", 500 }, { "jitter", 100 } };
            var effect = new Dictionary<string, object> { { "latency", latencyEffect }, { "exception", new Dictionary<string, object> { { "message", "TestException" } } } };
            var experiment = new Experiment { Effect = effect, Rate = 1.0f };
            _wireMockServer
                .Given(
                    Request.Create()
                        .WithPath("/experiment")
                        .UsingPost())
                .RespondWith(
                    Response.Create()
                        .WithStatusCode(200)
                        .WithHeader("Content-Type", "application/json")
                        .WithBody(JsonSerializer.Serialize(new Experiment[] { experiment }, jsonOptions)));
            var labels = new Dictionary<string, string> { { "key", "value" } };
            var failureFlag = new FailureFlag
            {
                Name = "test-1",
                Labels = labels,
                Debug = true
            };
            var stopwatch = new Stopwatch();
            stopwatch.Start();
            var exception = Assert.Throws<FailureFlagException>(() => _gremlinFailureFlags.Invoke(failureFlag));
            stopwatch.Stop();
            var actualMessage = exception.Message;
            var expectedMessage = "Exception injected by failure flag: TestException";
            Assert.Equal(expectedMessage, actualMessage);
            Assert.True(stopwatch.ElapsedMilliseconds > 500 && stopwatch.ElapsedMilliseconds < 800);
        }

        [Fact]
        public void Invoke_IntroducesLatency_WhenExperimentReturnedAndLatencyAndExceptionInEffectInObjectAndBehaviorPassed()
        {
            var latencyEffect = new Dictionary<string, object> { { "ms", 500 }, { "jitter", 100 } };
            var effect = new Dictionary<string, object> { { "latency", latencyEffect }, { "exception", new Dictionary<string, object> { { "message", "TestException" } } } };
            var experiment = new Experiment { Effect = effect, Rate = 1.0f };
            _wireMockServer
                .Given(
                    Request.Create()
                        .WithPath("/experiment")
                        .UsingPost())
                .RespondWith(
                    Response.Create()
                        .WithStatusCode(200)
                        .WithHeader("Content-Type", "application/json")
                        .WithBody(JsonSerializer.Serialize(new Experiment[] { experiment }, jsonOptions)));
            var labels = new Dictionary<string, string> { { "key", "value" } };
            var failureFlag = new FailureFlag
            {
                Name = "test-1",
                Labels = labels,
                Debug = true
            };
            var stopwatch = new Stopwatch();
            stopwatch.Start();
            var exception = Assert.Throws<FailureFlagException>(() => _gremlinFailureFlags.Invoke(failureFlag, new DelayedException()));
            stopwatch.Stop();
            var actualMessage = exception.Message;
            var expectedMessage = "Exception injected by failure flag: TestException";
            Assert.Equal(expectedMessage, actualMessage);
            Assert.True(stopwatch.ElapsedMilliseconds > 500 && stopwatch.ElapsedMilliseconds < 800);
        }

        [Fact]
        public void Fetch_HoldsTheDeadline_ForEveryClientAfterTheProcesssFirstLookup()
        {
            // Without an explicit timeout HttpClient's 100 second default governs, and the measured
            // cost of the fail-safe path was 4.3 seconds even when the OS refused the connection
            // outright. Assert on elapsed time, not on "it returned empty" -- it returns empty
            // whether it worked perfectly or failed completely.
            StubSidecar(@"[{""name"":""slow"",""rate"":1,""effect"":{}}]", TimeSpan.FromSeconds(2));

            // Spend the process's first-lookup allowance, if no other test has yet.
            new GremlinFailureFlags(null, new ListLogger(), true, endpoint: $"{_wireMockServer.Urls[0]}/experiment", timeoutMs: 50)
                .Fetch(Flag());

            // A fresh client per call is the pattern the docs invite. It must not get the
            // allowance again; per instance, it took ~500ms on every lookup against a hung sidecar.
            for (int i = 0; i < 2; i++)
            {
                var log = new ListLogger();
                var perCall = new GremlinFailureFlags(null, log, true, endpoint: $"{_wireMockServer.Urls[0]}/experiment", timeoutMs: 50);

                var stopwatch = Stopwatch.StartNew();
                Assert.Empty(perCall.Fetch(Flag()));
                stopwatch.Stop();

                // A band, not an upper bound. Empty-and-fast is also what "never got off the ground"
                // looks like, so the lower bound proves the request was issued and then abandoned at
                // the deadline rather than failing instantly.
                Assert.True(
                    stopwatch.ElapsedMilliseconds >= 40 && stopwatch.ElapsedMilliseconds < 300,
                    $"expected the fetch to be abandoned at its ~50ms deadline, took {stopwatch.ElapsedMilliseconds}ms");
                Assert.Contains(log.Errors, m => m.Contains("did not answer within 50ms"));
            }
        }

        [Fact]
        public void Fetch_UsesTheConfiguredEndpoint_WhenOneIsPassed()
        {
            using var elsewhere = WireMockServer.Start();
            elsewhere
                .Given(
                    Request.Create()
                        .WithPath("/experiment")
                        .UsingPost())
                .RespondWith(
                    Response.Create()
                        .WithStatusCode(200)
                        .WithHeader("Content-Type", "application/json")
                        .WithBody(JsonSerializer.Serialize(
                            new[] { new Experiment { Name = "from-elsewhere", Effect = new Dictionary<string, object>(), Rate = 1.0f } },
                            jsonOptions)));

            var redirected = new GremlinFailureFlags(
                null,
                _loggerMock.Object,
                true,
                endpoint: $"{elsewhere.Urls[0]}/experiment",
                timeoutMs: 5000);

            Experiment[] experiments = redirected.Fetch(new FailureFlag
            {
                Name = "test-1",
                Labels = new Dictionary<string, string>(),
                Debug = true
            });

            Assert.NotEmpty(elsewhere.LogEntries);
            Assert.Equal("from-elsewhere", Assert.Single(experiments).Name);
        }

        [Fact]
        public void Fetch_DoesNotMutateTheFlagItWasGiven()
        {
            _wireMockServer
                .Given(
                    Request.Create()
                        .WithPath("/experiment")
                        .UsingPost())
                .RespondWith(
                    Response.Create()
                        .WithStatusCode(204));

            // The kind of thing a caller would hold as a reusable template.
            var labels = new Dictionary<string, string> { { "method", "GET" } };
            var failureFlag = new FailureFlag { Name = "test-1", Labels = labels };

            _gremlinFailureFlags.Fetch(failureFlag);

            Assert.Same(labels, failureFlag.Labels);
            Assert.DoesNotContain("failure-flags-sdk-version", failureFlag.Labels.Keys);
        }

        [Fact]
        public void Fetch_LabelsTheRequestWithAThreePartSdkVersion()
        {
            _wireMockServer
                .Given(
                    Request.Create()
                        .WithPath("/experiment")
                        .UsingPost())
                .RespondWith(
                    Response.Create()
                        .WithStatusCode(204));

            _gremlinFailureFlags.Fetch(new FailureFlag { Name = "test-1", Labels = new Dictionary<string, string>() });

            var body = Assert.Single(_wireMockServer.LogEntries).RequestMessage.Body;

            // Asserting the shape, not the number, so this survives every version bump. Three parts
            // rules out AssemblyVersion, which is always four and cannot express the VERSION file's
            // "2.0.0"; the anchored quote rules out a "+<sha>" source revision suffix.
            Assert.Matches(@"""failure-flags-sdk-version"":""failure-flags-net-v\d+\.\d+\.\d+""", body);
        }

        [Theory]
        [InlineData(@"""rate"":0,")]
        [InlineData(@"""rate"":0.25,")]
        [InlineData(@"""rate"":1.5,")]
        [InlineData("")]
        public void Invoke_AppliesEveryExperimentTheSidecarReturns_WhateverItsRate(string rate)
        {
            // The sidecar owns Impact Probability. A second roll here delivered rate² in 2.0.0.
            StubSidecar(@"[{""name"":""served""," + rate + @"""effect"":{}}]");
            var behaviorMock = new Mock<IBehavior>();

            for (int i = 0; i < 20; i++)
            {
                Experiment[] experiments = _gremlinFailureFlags.Invoke(Flag(), behaviorMock.Object);
                Assert.Equal("served", Assert.Single(experiments).Name);
            }
            behaviorMock.Verify(l => l.ApplyBehavior(It.IsAny<Experiment[]>()), Times.Exactly(20));
        }

        [Fact]
        public void Invoke_AppliesTheRestOfAnEffect_WhenOneOfItsValuesIsNull()
        {
            StubSidecar(@"[{""name"":""half-null"",""rate"":1,""effect"":{""latency"":300,""exception"":null}}]");

            var stopwatch = Stopwatch.StartNew();
            Experiment[] experiments = _gremlinFailureFlags.Invoke(Flag());
            stopwatch.Stop();

            Assert.Equal("half-null", Assert.Single(experiments).Name);
            Assert.True(stopwatch.ElapsedMilliseconds >= 300, $"latency not applied, took {stopwatch.ElapsedMilliseconds}ms");
        }

        [Fact]
        public void Invoke_KeepsWellFormedExperiments_WhenAnotherHasNullFields()
        {
            StubSidecar(@"[{""name"":null,""guid"":null,""rate"":null,""effect"":null},{""name"":""good"",""rate"":1,""effect"":{""latency"":300}}]");

            var stopwatch = Stopwatch.StartNew();
            Experiment[] experiments = _gremlinFailureFlags.Invoke(Flag());
            stopwatch.Stop();

            Assert.Equal(2, experiments.Length);
            Assert.True(stopwatch.ElapsedMilliseconds >= 300, $"latency not applied, took {stopwatch.ElapsedMilliseconds}ms");
        }

        [Fact]
        public void Invoke_ThrowsTheStringEffectAsAFailureFlagExceptionMessage()
        {
            StubSidecar(@"[{""name"":""boom"",""rate"":1,""effect"":{""exception"":""timeout, retry later""}}]");

            var exception = Assert.Throws<FailureFlagException>(() => _gremlinFailureFlags.Invoke(Flag()));
            Assert.Equal("Exception injected by failure flag: timeout, retry later", exception.Message);
        }

        [Fact]
        public void Invoke_SendsTheSdksOwnVersionLabel_WhenTheCallerAlreadySetOne()
        {
            StubSidecar(@"[{""name"":""served"",""rate"":1,""effect"":{}}]");
            var flag = new FailureFlag
            {
                Name = "test-1",
                Labels = new Dictionary<string, string> { { "failure-flags-sdk-version", "spoofed" } }
            };

            Experiment[] experiments = _gremlinFailureFlags.Invoke(flag, new Mock<IBehavior>().Object);

            Assert.Equal("served", Assert.Single(experiments).Name);
            var body = Assert.Single(_wireMockServer.LogEntries).RequestMessage.Body;
            Assert.Matches(@"""failure-flags-sdk-version"":""failure-flags-net-v\d+\.\d+\.\d+""", body);
            Assert.Equal("spoofed", flag.Labels["failure-flags-sdk-version"]);
        }

        private static FailureFlag Flag()
        {
            return new FailureFlag { Name = "test-1", Labels = new Dictionary<string, string>() };
        }

        [Fact]
        public async Task InvokeAsync_InjectsLatencyWithoutHoldingPoolThreads()
        {
            // The sync Invoke parks a pool thread per impacted request, which slowed unflagged
            // routes by seconds under load. 200 concurrent 1s delays must leave the pool free.
            StubSidecar(@"[{""name"":""slow"",""rate"":1,""effect"":{""latency"":1000}}]");

            var all = Stopwatch.StartNew();
            Task<Experiment[]>[] impacted = Enumerable.Range(0, 200)
                .Select(_ => _gremlinFailureFlags.InvokeAsync(Flag()))
                .ToArray();

            await Task.Delay(300);
            var bystander = Stopwatch.StartNew();
            await Task.Run(() => { });
            bystander.Stop();

            await Task.WhenAll(impacted);
            all.Stop();

            Assert.All(impacted, t => Assert.Single(t.Result));
            Assert.True(bystander.ElapsedMilliseconds < 200, $"an unrelated work item waited {bystander.ElapsedMilliseconds}ms for a pool thread");
            Assert.True(all.ElapsedMilliseconds >= 1000, $"latency not applied, took {all.ElapsedMilliseconds}ms");
        }

        [Fact]
        public async Task InvokeAsync_DelaysThenThrows_ForTheDefaultBehavior()
        {
            StubSidecar(@"[{""name"":""both"",""rate"":1,""effect"":{""latency"":300,""exception"":{""message"":""TestException""}}}]");

            var stopwatch = Stopwatch.StartNew();
            var exception = await Assert.ThrowsAsync<FailureFlagException>(() => _gremlinFailureFlags.InvokeAsync(Flag()));
            stopwatch.Stop();

            Assert.Equal("Exception injected by failure flag: TestException", exception.Message);
            Assert.True(stopwatch.ElapsedMilliseconds >= 300, $"latency not applied before the throw, took {stopwatch.ElapsedMilliseconds}ms");
        }

        [Fact]
        public async Task InvokeAsync_RunsASyncOnlyBehaviorSynchronously()
        {
            StubSidecar(@"[{""name"":""custom"",""rate"":1,""effect"":{}}]");
            var behaviorMock = new Mock<IBehavior>();

            await _gremlinFailureFlags.InvokeAsync(Flag(), behaviorMock.Object);

            behaviorMock.Verify(l => l.ApplyBehavior(It.IsAny<Experiment[]>()), Times.Once);
        }

        [Fact]
        public async Task InvokeAsync_StopsInjectedLatency_WhenTheCallerCancels()
        {
            StubSidecar(@"[{""name"":""long"",""rate"":1,""effect"":{""latency"":10000}}]");
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

            var stopwatch = Stopwatch.StartNew();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _gremlinFailureFlags.InvokeAsync(Flag(), null, cancellation.Token));
            stopwatch.Stop();

            Assert.True(stopwatch.ElapsedMilliseconds < 2000, $"cancellation ignored, took {stopwatch.ElapsedMilliseconds}ms");
        }

        [Theory]
        [InlineData(500, "", "answered 500")]
        [InlineData(200, "<html>not json</html>", "could not be read")]
        public void Fetch_LogsWhyItReturnedNothing(int status, string body, string expected)
        {
            _wireMockServer
                .Given(Request.Create().WithPath("/experiment").UsingPost())
                .RespondWith(Response.Create().WithStatusCode(status).WithBody(body));
            var log = new ListLogger();
            var flags = new GremlinFailureFlags(null, log, true, endpoint: $"{_wireMockServer.Urls[0]}/experiment", timeoutMs: 5000);

            Assert.Empty(flags.Fetch(Flag()));

            Assert.Contains(log.Errors, m => m.Contains(expected));
        }

        private void StubSidecar(string body, TimeSpan? delay = null)
        {
            var response = Response.Create()
                .WithStatusCode(200)
                .WithHeader("Content-Type", "application/json")
                .WithBody(body);
            if (delay.HasValue)
            {
                response = response.WithDelay(delay.Value);
            }
            _wireMockServer
                .Given(Request.Create().WithPath("/experiment").UsingPost())
                .RespondWith(response);
        }

        private sealed class ListLogger : ILogger<GremlinFailureFlags>
        {
            public List<string> Errors { get; } = new();

            public IDisposable BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, System.Exception exception, Func<TState, System.Exception, string> formatter)
            {
                if (logLevel >= LogLevel.Error)
                {
                    lock (Errors)
                    {
                        Errors.Add(formatter(state, exception));
                    }
                }
            }
        }
    }
}