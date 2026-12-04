using System.Threading;
using System.Threading.Tasks;

namespace FailureFlags
{
    /// <summary>
    /// Async counterpart of <see cref="IFailureFlags"/>. Prefer it anywhere requests share a thread
    /// pool (ASP.NET Core): the sync <see cref="IFailureFlags.Invoke(FailureFlag)"/> holds a pool
    /// thread for the whole lookup and any injected latency, which slows routes that have no flag.
    /// </summary>
    public interface IAsyncFailureFlags : IFailureFlags
    {
        /// <summary>
        /// Retrieves active experiments targeting the provided Failure Flag.
        /// </summary>
        /// <returns>Active experiments; empty, never null, when there are none or the sidecar cannot be reached.</returns>
        Task<Experiment[]> FetchAsync(FailureFlag flag, CancellationToken cancellationToken = default);

        /// <summary>
        /// Fetches and applies the provided behavior, or the default one, for any experiments
        /// targeting the provided Failure Flag. Behaviors implementing <see cref="IAsyncBehavior"/>
        /// are awaited; others run synchronously.
        /// </summary>
        /// <returns>The experiments applied; empty, never null, when there are none.</returns>
        Task<Experiment[]> InvokeAsync(FailureFlag flag, IBehavior? behavior = null, CancellationToken cancellationToken = default);
    }
}
