using System.Threading;
using System.Threading.Tasks;

namespace FailureFlags
{
    /// <summary>
    /// A behavior that can apply its effects without blocking a thread, used by
    /// <see cref="IAsyncFailureFlags.InvokeAsync"/>.
    /// </summary>
    public interface IAsyncBehavior : IBehavior
    {
        /// <summary>
        /// Applies any behavior described by the effect statements in each experiment in the provided array.
        /// </summary>
        /// <param name="experiments">An ordered array of active experiments to apply</param>
        /// <param name="cancellationToken">Cancels injected latency early</param>
        Task ApplyBehaviorAsync(Experiment[] experiments, CancellationToken cancellationToken = default);
    }
}
