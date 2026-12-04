using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FailureFlags
{
    /// <summary>
    /// Full implementation of FailureFlags that integrates with Gremlin sidecars and API.
    /// </summary>
    public class GremlinFailureFlags : IAsyncFailureFlags
    {
        private static readonly string VERSION = ResolveVersion();
        public static readonly JsonSerializerOptions JSON_OPTIONS = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new EffectConverter() }
        };

        /// <summary>
        /// Name of the environment variable to control whether to enable the SDK.
        /// </summary>
        private const string FAILURE_FLAGS_ENABLED = "FAILURE_FLAGS_ENABLED";

        /// <summary>
        /// Name of the environment variable holding the full sidecar URL. Takes precedence over
        /// <see cref="GREMLIN_SIDECAR_HOST"/> and <see cref="GREMLIN_SIDECAR_PORT"/>.
        /// </summary>
        private const string FAILURE_FLAGS_ENDPOINT = "FAILURE_FLAGS_ENDPOINT";

        /// <summary>
        /// Name of the environment variable holding the fetch timeout, in milliseconds.
        /// </summary>
        private const string FAILURE_FLAGS_TIMEOUT_MS = "FAILURE_FLAGS_TIMEOUT_MS";

        /// <summary>
        /// Name of the environment variable holding the sidecar host, matching the sidecar's own
        /// configuration namespace.
        /// </summary>
        private const string GREMLIN_SIDECAR_HOST = "GREMLIN_SIDECAR_HOST";

        /// <summary>
        /// Name of the environment variable holding the sidecar port.
        /// </summary>
        private const string GREMLIN_SIDECAR_PORT = "GREMLIN_SIDECAR_PORT";

        internal const string DEFAULT_HOST = "localhost";
        internal const int DEFAULT_PORT = 5032;

        /// <summary>
        /// The sidecar is a co-process on loopback. Anything slower than this is not going to
        /// answer, and a Failure Flag must never be the reason a request is slow.
        /// </summary>
        internal const int DEFAULT_TIMEOUT_MS = 50;

        /// <summary>
        /// Deadline floor for the process's first lookup, which pays for connection setup and JIT
        /// (37-45ms untrimmed, 128ms trimmed, against the 50ms default). Only the first attempt,
        /// not the first success, so a missing sidecar costs one slow lookup rather than every one.
        /// </summary>
        internal const int FIRST_FETCH_TIMEOUT_MS = 500;

        /// <summary>
        /// One client for the process. Constructing an HttpClient per call also constructs a
        /// connection pool per call and leaves the socket in TIME_WAIT on dispose, which exhausts
        /// ephemeral ports on any hot path.
        ///
        /// Its own timeout is infinite on purpose: timeouts are per request, via the
        /// CancellationTokenSource in <see cref="Fetch"/>, because the deadline is per instance and
        /// this client is shared by all of them.
        /// </summary>
        private static readonly HttpClient _http = new() { Timeout = System.Threading.Timeout.InfiniteTimeSpan };

        /// <summary>
        /// 0 until the process's first lookup starts. Static because what it pays for, the
        /// connection in <see cref="_http"/> and the JIT, is per process. Per instance, a client
        /// constructed per call would take the long deadline on every lookup against a hung sidecar.
        /// </summary>
        private static int _fetchedOnce;

        /// <summary>
        /// Default behavior to apply to experiments if no behavior is specified.
        /// </summary>
        private readonly IBehavior _defaultBehavior;

        /// <summary>
        /// Logger instance used for logging messages. <see cref="StderrLogger"/> when none is passed.
        /// </summary>
        private readonly ILogger _logger;

        /// <summary>
        /// Overrides the environment variable FAILURE_FLAGS_ENABLED to enable or disable the SDK for testing purposes.
        /// If set to true, regardless of whether the FAILURE_FLAGS_ENABLED environment variable is set, the SDK will be enabled.
        /// </summary>
        private readonly bool _enabled;

        /// <summary>
        /// Resolved sidecar URL. See <see cref="ResolveEndpoint"/> for the precedence rules.
        /// </summary>
        private readonly string _endpoint;

        /// <summary>
        /// Resolved per-request deadline. See <see cref="ResolveTimeout"/>.
        /// </summary>
        private readonly TimeSpan _timeout;


        /// <summary>
        /// Constructs a new FailureFlags instance.
        /// </summary>
        /// <param name="defaultBehavior">The default behavior to apply to experiments if no behavior is specified.</param>
        /// <param name="logger">
        /// Where failures are reported. When null, warnings and errors go to stderr, rate limited.
        /// Pass NullLogger to silence the SDK entirely.
        /// </param>
        /// <param name="enabled">Enables the SDK regardless of the FAILURE_FLAGS_ENABLED environment variable.</param>
        /// <param name="endpoint">Sidecar URL. Overrides every environment variable when set.</param>
        /// <param name="timeoutMs">Per-request deadline in milliseconds. Overrides FAILURE_FLAGS_TIMEOUT_MS when set.</param>
        /// <returns>An instance of GremlinFailureFlags</returns>
        public GremlinFailureFlags(
            IBehavior? defaultBehavior = null,
            ILogger<GremlinFailureFlags>? logger = null,
            bool enabled = false,
            string? endpoint = null,
            int? timeoutMs = null)
        {
            _logger = (ILogger?)logger ?? StderrLogger.Instance;
            _defaultBehavior = defaultBehavior ?? new DelayedException(_logger);
            _enabled = enabled;
            _endpoint = ResolveEndpoint(
                endpoint,
                Environment.GetEnvironmentVariable(FAILURE_FLAGS_ENDPOINT),
                Environment.GetEnvironmentVariable(GREMLIN_SIDECAR_HOST),
                Environment.GetEnvironmentVariable(GREMLIN_SIDECAR_PORT),
                out string? endpointWarning);
            if (endpointWarning != null)
            {
                _logger.LogWarning("{Warning}", endpointWarning);
            }
            _timeout = ResolveTimeout(timeoutMs, Environment.GetEnvironmentVariable(FAILURE_FLAGS_TIMEOUT_MS));
            _logger.LogDebug("failure flags will fetch from {Endpoint} with a {TimeoutMs}ms deadline", _endpoint, _timeout.TotalMilliseconds);
        }

        /// <summary>
        /// Returns the default behavior for this Failure Flags instance.
        /// </summary>
        /// <returns>Default behaviour</returns>
        public IBehavior GetDefaultBehavior()
        {
            return _defaultBehavior;
        }

        /// <summary>
        /// Parses the value of FAILURE_FLAGS_ENABLED. Absent, empty, or anything other than the
        /// documented "true", "yes", or "1" means disabled.
        ///
        /// Testing for the presence of the key rather than its value would mean
        /// FAILURE_FLAGS_ENABLED=false enables fault injection, which is the wrong direction for a
        /// kill switch and bites every config system that renders booleans rather than omitting
        /// keys.
        /// </summary>
        internal static bool ParseEnabled(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }
            string value = raw!.Trim();
            return value.Equals("true", StringComparison.OrdinalIgnoreCase)
                || value.Equals("yes", StringComparison.OrdinalIgnoreCase)
                || value.Equals("1", StringComparison.Ordinal);
        }

        /// <summary>
        /// Resolves the sidecar URL, most specific source first: the constructor argument, then
        /// FAILURE_FLAGS_ENDPOINT, then GREMLIN_SIDECAR_HOST and GREMLIN_SIDECAR_PORT (either may
        /// be set alone), then http://localhost:5032/experiment.
        ///
        /// GREMLIN_SIDECAR_PORT is the sidecar's own listen address, so it is read in the sidecar's
        /// host:port form as well as a bare port:
        ///
        ///   5099 | :5099 | 0.0.0.0:5099  ->  localhost:5099   (listen-any is not a dial target)
        ///   sidecar:5099 | [::1]:5099    ->  that host, unless GREMLIN_SIDECAR_HOST is set
        ///
        /// Anything else falls back to the default port with a warning rather than throwing. This is a
        /// fail-safe library; bad configuration must not take the application with it.
        /// </summary>
        internal static string ResolveEndpoint(string? explicitEndpoint, string? endpointVariable, string? hostVariable, string? portVariable, out string? warning)
        {
            warning = null;
            if (!string.IsNullOrWhiteSpace(explicitEndpoint))
            {
                return explicitEndpoint!.Trim();
            }
            if (!string.IsNullOrWhiteSpace(endpointVariable))
            {
                return endpointVariable!.Trim();
            }

            string? hostFromPort = null;
            int port = DEFAULT_PORT;
            if (!string.IsNullOrWhiteSpace(portVariable))
            {
                if (TryParseAddress(portVariable!.Trim(), out hostFromPort, out int parsedPort))
                {
                    port = parsedPort;
                }
                else
                {
                    warning = $"{GREMLIN_SIDECAR_PORT}=\"{portVariable}\" is neither a port nor host:port; using {DEFAULT_PORT}";
                }
            }

            string host = !string.IsNullOrWhiteSpace(hostVariable) ? hostVariable!.Trim()
                : !string.IsNullOrEmpty(hostFromPort) ? hostFromPort!
                : DEFAULT_HOST;
            return $"http://{host}:{port}/experiment";
        }

        /// <summary>
        /// Parses "port" or "[host]:port". A listen-any host comes back as null.
        /// </summary>
        private static bool TryParseAddress(string value, out string? host, out int port)
        {
            int colon = value.LastIndexOf(':');
            host = colon < 0 ? null : value.Substring(0, colon);
            string portPart = colon < 0 ? value : value.Substring(colon + 1);

            // An unbracketed IPv6 host ("::1:5099") has no unambiguous port.
            bool hostOk = host == null || host.IndexOf(':') < 0 || (host.StartsWith("[") && host.EndsWith("]"));
            if (!hostOk
                || !int.TryParse(portPart, NumberStyles.None, CultureInfo.InvariantCulture, out port)
                || port < 1
                || port > 65535)
            {
                host = null;
                port = 0;
                return false;
            }
            if (host == "" || host == "0.0.0.0" || host == "[::]")
            {
                host = null;
            }
            return true;
        }

        /// <summary>
        /// Resolves the per-request deadline: the constructor argument, then FAILURE_FLAGS_TIMEOUT_MS,
        /// then <see cref="DEFAULT_TIMEOUT_MS"/>. Non-positive and unparsable values fall back.
        /// </summary>
        internal static TimeSpan ResolveTimeout(int? explicitTimeoutMs, string? timeoutVariable)
        {
            if (explicitTimeoutMs.HasValue && explicitTimeoutMs.Value > 0)
            {
                return TimeSpan.FromMilliseconds(explicitTimeoutMs.Value);
            }
            if (!string.IsNullOrWhiteSpace(timeoutVariable)
                && int.TryParse(timeoutVariable!.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedTimeout)
                && parsedTimeout > 0)
            {
                return TimeSpan.FromMilliseconds(parsedTimeout);
            }
            return TimeSpan.FromMilliseconds(DEFAULT_TIMEOUT_MS);
        }

        /// <summary>
        /// The deadline for one lookup: the configured one, raised to
        /// <see cref="FIRST_FETCH_TIMEOUT_MS"/> for the first lookup in the process.
        /// </summary>
        internal static TimeSpan ResolveDeadline(bool firstInProcess, TimeSpan configured)
        {
            TimeSpan floor = TimeSpan.FromMilliseconds(FIRST_FETCH_TIMEOUT_MS);
            return firstInProcess && configured < floor ? floor : configured;
        }

        /// <summary>
        /// Reads the version the SDK reports about itself in labels. AssemblyVersion is always four
        /// parts, so it cannot represent the three-part version in the VERSION file; the
        /// informational version can.
        /// </summary>
        private static string ResolveVersion()
        {
            Assembly assembly = typeof(GremlinFailureFlags).Assembly;
            string? informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (string.IsNullOrEmpty(informational))
            {
                return assembly.GetName().Version?.ToString() ?? "unknown";
            }
            // Strip any "+<source revision>" build metadata.
            int metadata = informational!.IndexOf('+');
            return metadata < 0 ? informational : informational.Substring(0, metadata);
        }

        private bool IsEnabled()
        {
            return _enabled || ParseEnabled(Environment.GetEnvironmentVariable(FAILURE_FLAGS_ENABLED));
        }

        /// <inheritdoc />
        public Experiment[] Invoke(FailureFlag flag)
        {
            return Invoke(flag, null);
        }

        /// <summary>
        /// Fetches and applies experiments synchronously. This blocks the calling thread for the
        /// lookup and for any injected latency; on a shared thread pool prefer <see cref="InvokeAsync"/>.
        /// </summary>
        /// <inheritdoc />
        public Experiment[] Invoke(FailureFlag flag, IBehavior? behavior)
        {
            Experiment[] experiments = Fetch(flag);
            if (experiments.Length > 0)
            {
                // No probability roll here. The sidecar already applies Impact Probability per
                // lookup, so rolling again delivers rate². Whatever the sidecar returns, we apply.
                (behavior ?? _defaultBehavior).ApplyBehavior(experiments);
            }
            return experiments;
        }

        /// <inheritdoc />
        public async Task<Experiment[]> InvokeAsync(FailureFlag flag, IBehavior? behavior = null, CancellationToken cancellationToken = default)
        {
            Experiment[] experiments = await FetchAsync(flag, cancellationToken).ConfigureAwait(false);
            if (experiments.Length > 0)
            {
                IBehavior chosen = behavior ?? _defaultBehavior;
                if (chosen is IAsyncBehavior asyncBehavior)
                {
                    await asyncBehavior.ApplyBehaviorAsync(experiments, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    chosen.ApplyBehavior(experiments);
                }
            }
            return experiments;
        }

        /// <inheritdoc />
        public Experiment[] Fetch(FailureFlag flag)
        {
            // Sync over async is safe here: every await below and inside HttpClient uses
            // ConfigureAwait(false), so nothing is posted back to a captured context. See ARCHITECTURE.md.
            return FetchAsync(flag, CancellationToken.None).GetAwaiter().GetResult();
        }

        /// <inheritdoc />
        public async Task<Experiment[]> FetchAsync(FailureFlag flag, CancellationToken cancellationToken = default)
        {
            if (!IsEnabled() || flag == null)
            {
                return Array.Empty<Experiment>();
            }
            if (string.IsNullOrEmpty(flag.Name))
            {
                _logger.LogWarning("Failure flag has no name; skipping the lookup");
                return Array.Empty<Experiment>();
            }

            TimeSpan deadline = ResolveDeadline(Interlocked.Exchange(ref _fetchedOnce, 1) == 0, _timeout);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(deadline);

            Experiment[] experiments;
            try
            {
                // Send a copy. Callers reasonably hold a FailureFlag as a reusable template, and a
                // method called Fetch has no business rewriting its argument. The version label is
                // the SDK's, so it overwrites a caller's rather than colliding with it.
                var labels = new Dictionary<string, string>(flag.Labels ?? new Dictionary<string, string>());
                labels["failure-flags-sdk-version"] = "failure-flags-net-v" + VERSION;
                FailureFlag payload = new() { Name = flag.Name, Debug = flag.Debug, Labels = labels };

                if (flag.Debug)
                {
                    _logger.LogInformation("fetching experiments for: name: {Name}, labels: {Labels}", payload.Name, payload.Labels);
                }

                using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
                {
                    Content = new StringContent(JsonSerializer.Serialize(payload, FailureFlagsJsonContext.Default.FailureFlag), Encoding.UTF8, "application/json")
                };
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                using HttpResponseMessage response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NoContent)
                {
                    experiments = Array.Empty<Experiment>();
                }
                else if (response.IsSuccessStatusCode)
                {
                    experiments = await response.Content.ReadFromJsonAsync(FailureFlagsJsonContext.Default.ExperimentArray, timeout.Token).ConfigureAwait(false)
                        ?? Array.Empty<Experiment>();
                }
                else
                {
                    _logger.LogError("Failure Flags sidecar at {Endpoint} answered {StatusCode}; no experiments applied", _endpoint, (int)response.StatusCode);
                    return Array.Empty<Experiment>();
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                _logger.LogError("Failure Flags sidecar at {Endpoint} did not answer within {TimeoutMs}ms; no experiments applied", _endpoint, deadline.TotalMilliseconds);
                return Array.Empty<Experiment>();
            }
            catch (JsonException e)
            {
                _logger.LogError("Failure Flags sidecar at {Endpoint} sent a response that could not be read; no experiments applied: {Error}", _endpoint, e.Message);
                return Array.Empty<Experiment>();
            }
            catch (System.Exception e)
            {
                _logger.LogError("Failure Flags sidecar at {Endpoint} could not be reached; no experiments applied: {Error}", _endpoint, e.Message);
                return Array.Empty<Experiment>();
            }

            if (flag.Debug)
            {
                _logger.LogInformation("{Count} fetched experiments", experiments.Length);
            }
            return experiments;
        }
    }
}
