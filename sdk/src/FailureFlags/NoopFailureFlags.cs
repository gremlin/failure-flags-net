using System;
using System.Threading;
using System.Threading.Tasks;

namespace FailureFlags
{
    /// <summary>
    /// Stub implementation of FailureFlags.
    /// </summary>
    public class NoopFailureFlags : IAsyncFailureFlags
    {
        private static readonly Task<Experiment[]> None = Task.FromResult(Array.Empty<Experiment>());

        /// <inheritdoc />
        public Experiment[] Fetch(FailureFlag flag)
        {
            return Array.Empty<Experiment>();
        }

        /// <inheritdoc />
        public Experiment[] Invoke(FailureFlag flag)
        {
            return Array.Empty<Experiment>();
        }

        /// <inheritdoc />
        public Experiment[] Invoke(FailureFlag flag, IBehavior? behavior)
        {
            return Array.Empty<Experiment>();
        }

        /// <inheritdoc />
        public Task<Experiment[]> FetchAsync(FailureFlag flag, CancellationToken cancellationToken = default)
        {
            return None;
        }

        /// <inheritdoc />
        public Task<Experiment[]> InvokeAsync(FailureFlag flag, IBehavior? behavior = null, CancellationToken cancellationToken = default)
        {
            return None;
        }
    }
}
