# TODO

## 3.0.0 (next major)

- **Remove the `[Obsolete] FailureFlags.Exception` shim.** It exists only so 1.0.x source keeps
  compiling, and while it exists it keeps the `CS0104` ambiguity against `System.Exception` that the
  rename was meant to fix. Held out of 2.1.0 because removing a public type is breaking.
- **Fold `IAsyncFailureFlags` into `IFailureFlags`, and `IAsyncBehavior` into `IBehavior`.** They are
  separate in 2.1.0 only because adding members to a published interface breaks implementers.
- **Remove or internalize `GremlinFailureFlags.JSON_OPTIONS`.** Unused since 2.1.0 moved to the
  source-generated `FailureFlagsJsonContext`; public, so removing it is breaking.

## Outside this repo

- **Sidecar:** `GREMLIN_SIDECAR_PORT=5099` (bare port) leaves it running and listening nowhere. It
  should refuse to start or accept a bare port.
- **Control plane:** accepts `{"latency": -1}` at experiment creation. Rejecting negative latency
  there protects every SDK, not just this one.
- **Node, Python, Java SDKs:** still roll against `rate` on top of the sidecar (`rate²`). The
  probability owner should be decided once, across all SDKs.

## Smaller items

- **First-lookup grace is a guess.** `FIRST_FETCH_TIMEOUT_MS` is 500ms based on 37-45ms untrimmed and
  128ms trimmed, measured on an idle 10-CPU container. Measure a cold, CPU-limited pod and tune it.
- **Consider `netstandard2.0` in place of `net48`** for wider reach. Untested. The `Reflection.Emit`
  blocker is gone as of 2.1.0.
- **CI does not exist.** `FailureFlags.sln` lists a `.circleci/config.yml` in its solution items that
  is not in the repository. The sibling SDKs (`failure-flags-go`, `failure-flags-python`) use
  CircleCI with a `Makefile`; this repo has neither. Whatever gets built needs a Windows job if the
  `net48` leg is going to be *executed* rather than merely compiled.
