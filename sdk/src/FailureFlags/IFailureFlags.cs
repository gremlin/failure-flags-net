namespace FailureFlags
{
    /// <summary>
    /// Interface exposing the core functionality of the FailureFlags system.
    /// GremlinFailureFlags.cs is the default implementation.
    /// </summary>
    public interface IFailureFlags
    {
        /// <summary>
        /// Retrieves active experiments targeting the provided Failure Flag.
        /// </summary>
        /// <param name="flag">Failure Flag to invoke</param>
        /// <returns>Array of active experiments; empty, never null, when there are none.</returns>
        Experiment[] Fetch(FailureFlag flag);

        /// <summary>
        /// Fetches and applies default behaviors for any experiments targeting the provided Failure Flag.
        /// </summary>
        /// <param name="flag">Failure Flag to invoke</param>
        /// <returns>Array of active experiments; empty, never null, when there are none.</returns>
        Experiment[] Invoke(FailureFlag flag);

        /// <summary>
        /// Fetches and applies the provided behavior for any experiments targeting the provided Failure Flag.
        /// </summary>
        /// <param name="flag">Failure Flag to invoke</param>
        /// <param name="behavior">Behavior to use for any active experiments; null for the default</param>
        /// <returns>Array of active experiments; empty, never null, when there are none.</returns>
        Experiment[] Invoke(FailureFlag flag, IBehavior? behavior);
    }
}
