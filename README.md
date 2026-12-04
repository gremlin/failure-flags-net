# Gremlin Failure Flags for .NET

Failure Flags is a .NET SDK for building application-level chaos experiments and reliability tests using the Gremlin Fault Injection platform. This library works in concert with Gremlin-Lambda, a Lambda Extension; or Gremlin-Sidecar, a container sidecar agent. This architecture minimizes the impact to your application code, simplifies configuration, and makes adoption painless.

Just like feature flags, Failure Flags are safe to add to and leave in your application. Failure Flags will always fail safe if it cannot communicate with its sidecar or its sidecar is misconfigured.

Take three steps to run an application-level experiment with Failure Flags:

1. Instrument your code with this SDK
2. Configure and deploy your code alongside one of the Failure Flag sidecars
3. Run an Experiment with the console, API, or command line

The SDK is available on nuget.org as [Gremlin.FailureFlags](https://www.nuget.org/packages/Gremlin.FailureFlags/).

## Getting Started with the Demo App

### To deploy the demo application to a minikube cluster:

#### Build the solution
```
$ dotnet build
```

#### Build the docker image with the BasicExample demo app
```
$ docker build -t basicexample:dev .
```

#### Start a minikube cluster
```
$ minikube -p <profile> start
```

#### Load the docker image into minikube
```
$ minikube -p <profile> image load basicexample:dev
```

#### Create a pod spec
Update  [examples/BasicExample/k8s-deployment.yaml](examples/BasicExample/k8s-deployment.yaml) with your credentials.
For more information, see [Gremlin Failure Flags Kubernetes Documentation](https://www.gremlin.com/docs/failure-flags-kubernetes).

#### Add the deployment to the cluster
```
$ kubectl --context <profile> apply -f examples/BasicExample/k8s-deployment.yaml
```

### Inject latency by running a Failure Flags Experiment

Create a new [experiment](https://app.gremlin.com/failure-flags/new) with the following settings:
- Experiment Name: `my-failure-flag-experiment` (or a descriptive name for your experiment)
- Failure Flag Selector: `http-ingress`
- Service Selector: `dot-net-application`
- Effects: latency with attributes 'ms' = `10000` (10 seconds or the latency you'd like to inject) and 'jitter' = `0` (or a different value to introduce variability in latency)
- Impact Probability: `1%` (or a different percentage to control the likelihood of the fault occuring)
- Experiment Duration: `1 min` (or a duration that fits your testing needs)

Trigger the experiment by selecting `Save and Run`.

Verify the impact by checking the logs of the the demo app container:
```
kubectl logs deployment/sidecar-demo -c basicexample -f
```

The logs will indicate that invoke took ~ 10s.

```
info: FailureFlags.GremlinFailureFlags[0]
      fetching experiments for: name: http-ingress, labels: [method, GET], [path, /api/v1/health], [failure-flags-sdk-version, failure-flags-net-v2.0.0]
info: FailureFlags.GremlinFailureFlags[0]
      1 fetched experiments
Invoke took 10020 ms.
```

### Inject an exception by running a Failure Flags Experiment

Create a new [experiment](https://app.gremlin.com/failure-flags/new) with the following settings:
- Experiment Name: `my-failure-flag-experiment` (or a descriptive name for your experiment)
- Failure Flag Selector: `test-exception`
- Service Selector: `dot-net-application`
- Effects: `exception` with attribute 'message' = `TextException` (or a custom exception message)
- Impact Probability: `1%` (or a different percentage to control the likelihood of the fault occuring)
- Experiment Duration: `1 min` (or a duration that fits your testing needs)

Trigger the experiment by selecting `Save and Run`.

The logs will indicate that an exception was thrown.
```
Unhandled exception. FailureFlags.FailureFlagException: Exception injected by failure flag: TestException
   at FailureFlags.ExceptionBehavior.ApplyBehavior(Experiment[] experiments) in /sdk/src/FailureFlags/Behaviors/ExceptionBehavior.cs:line 51
   at FailureFlags.GremlinFailureFlags.Invoke(FailureFlag flag, IBehavior behavior) in /sdk/src/FailureFlags/GremlinFailureFlags.cs:line 283
   at BasicExample.Program.Main() in /examples/BasicExample/Program.cs:line 44
```


## Configuration

Everything is configured by environment variable. The endpoint and timeout can also be passed to the
`GremlinFailureFlags` constructor, which takes precedence over the environment.

| Variable | Default | Meaning |
|---|---|---|
| `FAILURE_FLAGS_ENABLED` | unset (disabled) | Enables the SDK. Must be `true`, `yes`, or `1`, case insensitively. Any other value, including `false` and the empty string, leaves the SDK disabled. |
| `FAILURE_FLAGS_ENDPOINT` | `http://localhost:5032/experiment` | Full sidecar URL. Takes precedence over `GREMLIN_SIDECAR_HOST` and `GREMLIN_SIDECAR_PORT`. |
| `GREMLIN_SIDECAR_HOST` | `localhost` | Sidecar host. Either this or the port may be set alone. |
| `GREMLIN_SIDECAR_PORT` | `5032` | Sidecar port, as a bare port (`5099`) or in the sidecar's own `host:port` form (`localhost:5099`, `:5099`, `0.0.0.0:5099`), so the same value can be set on the app and the sidecar. A host in this variable is used only when `GREMLIN_SIDECAR_HOST` is unset and it is not a listen-any address. Anything else falls back to `5032` with a warning. |
| `FAILURE_FLAGS_TIMEOUT_MS` | `50` | How long the SDK will wait for the sidecar before giving up and returning no experiments. |

The timeout matters more than it looks. The sidecar is a co-process on loopback, so anything slower
than a few tens of milliseconds is not going to answer, and a Failure Flag must never be the reason
one of your requests is slow. If your sidecar runs somewhere with a real network in between, raise
it deliberately rather than leaving it to chance.

## Instrumenting Your Code

You'll need to enable the SDK by setting the `FAILURE_FLAGS_ENABLED` environent variable when you run the application where you add the SDK.

You can get started by adding the [Gremlin.FailureFlags package](https://www.nuget.org/packages/Gremlin.FailureFlags) to your project dependencies. Run the following command in your project directory:
```
dotnet add package Gremlin.FailureFlags
```
‍
Then bring in the library and instrument the part of your application where you want to inject faults.
```
using System.Collections.Generic;
using FailureFlags;

...
var gremlin = new GremlinFailureFlags();

await gremlin.InvokeAsync(new FailureFlag()
{
    Name = "http-ingress",
    Labels = new Dictionary<string, string>()
    {
        { "method", "GET" },
        { "path", "/api/v1/health" }
    }
});
...
```

Prefer `InvokeAsync` anywhere requests share a thread pool, which includes all of ASP.NET Core. The
synchronous `Invoke` is still there and behaves the same, but it holds a pool thread for the lookup
and for the whole of any injected latency; under load that starves the pool and slows routes that
have no Failure Flag at all. `InvokeAsync` waits with `Task.Delay` and holds nothing. Code written
against the `IFailureFlags` interface can switch to `IAsyncFailureFlags`, which both
`GremlinFailureFlags` and `NoopFailureFlags` implement.

Every injected exception is a `FailureFlagException`, whether the experiment's `exception` effect is
a string (`"exception": "timeout, retry later"`) or an object with a `message`. Catch that one type
to map injected faults to your own error handling.

If a file has both `using FailureFlags;` and a bare `Exception` (implicit usings import `System`),
the build fails with `CS0104`. This is the obsolete `FailureFlags.Exception` shim, kept so 1.0.x code
still compiles until the next major release. Write `System.Exception` in that file, or use
`ExceptionBehavior` if you meant the behavior.

### Logging

When nothing injects, the SDK tells you why. With no logger passed to the constructor, warnings and
errors (sidecar unreachable, a non-2xx answer, a missed deadline, an effect that cannot be applied,
an unparsable `GREMLIN_SIDECAR_PORT`) go to stderr, each kind at most once a minute. Pass an
`ILogger<GremlinFailureFlags>` to route them into your own logging instead, or
`NullLogger<GremlinFailureFlags>.Instance` to silence them.

### Trimming and Native AOT

The package is annotated trimmable and AOT compatible on `net8.0` and later, and serializes with
source-generated `System.Text.Json` metadata, so `PublishTrimmed` and `PublishAot` work without
extra configuration.

## Building and Testing the SDK


### To build the SDK
```
$ dotnet build --configuration [Debug|Release]
```

### To run the tests
```
$ dotnet test
```

## Release notes

### 2.1.0

The public API only grows in this release, but three fixes change what experiments do at runtime.
Read these before upgrading.

**Impact Probability is applied once.** The sidecar already returns an experiment on roughly `rate`
of lookups, and every earlier release rolled again in the SDK, so delivered impact was about `rate²`:
at 25% you got about 6%. The SDK no longer rolls. `Invoke` returns and applies everything the sidecar
returns, matching the Go SDK. **If you tuned rates up to compensate, turn them back down**, or
expect up to 4x more impact at 25% and 10x more at 10%.

**A string `exception` effect is now the message of a `FailureFlagException`.** It used to name a
new type created at runtime, which no `catch` could match by type and which `catch
(FailureFlagException)` missed, so the documented `{"exception": "Failure Flag error triggered"}`
surfaced as an unhandled 500. A comma in the string silently switched it to a `FailureFlagException`.
Now it is always `FailureFlagException("Exception injected by failure flag: <string>")`, the same as
the object form and the other SDKs.

**Negative latency throws instead of sleeping.** `{"latency": -1}` is `Timeout.Infinite` to
`Thread.Sleep`, so it parked every impacted request forever, past the end of the experiment. Any
negative `latency`, `ms`, or `jitter` now throws `FailureFlagException`, as an unparsable value
already did.

Also in this release:

- `InvokeAsync` and `FetchAsync` (new `IAsyncFailureFlags` interface), and `IAsyncBehavior`,
  implemented by `Latency`, `ExceptionBehavior`, and `DelayedException`.
- Failures are logged to stderr, rate limited, when no logger is passed. Non-2xx answers from the
  sidecar and missed deadlines are now logged as such.
- `GREMLIN_SIDECAR_PORT` accepts the sidecar's `host:port` form. Previously only a bare port worked
  in the SDK, and a bare port is the one form that leaves the sidecar listening nowhere, so setting
  one value on both containers always disconnected them.
- Trimmed and Native AOT publishes work. Previously they silently never reached the sidecar.
- A JSON `null` in an experiment (an effect value, `rate`, `effect` itself) no longer discards every
  experiment in the response.
- The first lookup in the process gets a 500ms deadline instead of 50ms, to cover connection setup and
  JIT, which measured at 37-45ms on an idle machine and 128ms in a trimmed publish. Every later
  lookup, on any client, gets the configured deadline.


### 2.0.0

**`net5.0` is gone.** The package now targets `net48;net8.0;net9.0;net10.0`. `net5.0` was the only
target of the published 1.0.0 and has been out of support since May 2022, so if you are still on it
this release is a wall, not a bump. In exchange the package is consumable from .NET Framework 4.8 for
the first time; 1.0.0 failed `restore` outright with `NU1202` there.

Dependencies moved to current versions, off the out-of-support 5.0.x line and clear of the advisories
flagged against the old builds: `Microsoft.Extensions.Logging.Abstractions` 5.0.0 to 10.0.11, and on the `net48` leg
`System.Text.Json` and `System.Net.Http.Json` at 10.0.11. The example app's
`Microsoft.Extensions.Logging{,.Console}` and the test project's `WireMock.Net` (1.7.3 to 2.14.0)
moved with them. The `Dockerfile` builds on `mcr.microsoft.com/dotnet/sdk:10.0` against an
`aspnet:8.0` runtime.

**`Experiment.Name`, `Experiment.Guid`, and `FailureFlag.Name` are now `string?`.** They are optional
on the wire and were lying about it, emitting `CS8618` on every build. Consumers with nullable
reference types enabled will now see warnings where they dereference these without a check, which is
the point.

If you are coming from 1.0.0 rather than 1.1.0, the behavior changes below apply to you too.

### 1.1.0

Three changes alter observable behavior. Read these before upgrading.

**`FAILURE_FLAGS_ENABLED` is now parsed, not just tested for presence.** Previously any value at all
enabled the SDK, so `FAILURE_FLAGS_ENABLED=false` *enabled* fault injection. It now requires `true`,
`yes`, or `1`. If you deploy through anything that renders booleans rather than omitting keys (Helm,
ECS task definitions, Kubernetes ConfigMaps, Terraform) and you were setting it to `false`, injection
was on and this release turns it off.

**`Invoke` returns the experiments it applied, not everything it fetched.** Callers inspecting the
return value to find out what actually fired now get that, rather than the unfiltered set. Relatedly,
each experiment now gets its own probability roll; a single roll shared across every experiment made
supposedly independent experiments perfectly correlated.

**`FailureFlags.Exception` is now `FailureFlags.ExceptionBehavior`.** The old name is an ambiguous
reference against `System.Exception` for any consumer with `using FailureFlags;`, which breaks every
bare `catch (Exception e)` with CS0104. `FailureFlags.Exception` survives as an `[Obsolete]` subclass
so existing source keeps compiling, but it keeps the ambiguity alive and will be removed in the next
release.

Also in this release: a 50ms default timeout on the sidecar fetch (there was none, so `HttpClient`'s
100 second default governed); a configurable endpoint; `Latency` treats `jitter` as optional and
accepts non-`Int32` numbers instead of silently injecting nothing; effects the SDK cannot apply are
logged rather than dropped in silence; `Fetch` no longer rewrites the `FailureFlag` you hand it; and
one shared `HttpClient` instead of one per call.

