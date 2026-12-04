using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace FailureFlags
{
    /// <summary>
    /// Represents an active experiment defined by a Gremlin user.
    /// </summary>
    /// <example>
    /// Example of an experiment with a delay effect:
    /// <code>
    /// var experiment = new Experiment
    /// {
    ///     Name = "DelayExperiment",
    ///     Guid = "1234",
    ///     Rate = 1.0f,
    ///     Effect = new Dictionary<string, object>
    ///     {
    ///         { "latency", 1000 }
    ///     }
    /// };
    /// </code>
    /// Example of an experiment with an exception effect:
    /// <code>
    /// var experiment = new Experiment
    /// {
    ///     Name = "ExceptionExperiment",
    ///     Guid = "5678",
    ///     Rate = 1.0f,
    ///     Effect = new Dictionary<string, object></string>
    ///     {
    ///         { "exception", "TestException" }
    ///     }
    /// };
    /// </code>
    /// </example>
    public class Experiment
    {
        /// <summary>
        /// Name of the experiment.
        /// </summary>
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        /// <summary>
        /// GUID of the experiment.
        /// </summary>
        [JsonPropertyName("guid")]
        public string? Guid { get; set; }

        /// <summary>
        /// Impact Probability of the experiment. Informational: the sidecar applies it before
        /// returning the experiment, so the SDK does not roll against it again.
        /// </summary>
        [JsonPropertyName("rate")]
        [JsonConverter(typeof(NullAsZeroConverter))]
        public float Rate { get; set; }

        /// <summary>
        /// Effects of the experiment.
        /// </summary>
        [JsonPropertyName("effect")]
        [JsonConverter(typeof(EffectConverter))]
        public Dictionary<string, object> Effect
        {
            get => _effect;
            // JSON null lands here; behaviors index into this unconditionally.
            set => _effect = value ?? new Dictionary<string, object>();
        }

        private Dictionary<string, object> _effect = new Dictionary<string, object>();
    }
}
