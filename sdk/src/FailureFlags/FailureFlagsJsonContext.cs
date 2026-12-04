using System.Text.Json.Serialization;

namespace FailureFlags
{
    /// <summary>
    /// Compile-time serialization metadata. Reflection-based System.Text.Json is disabled under
    /// trimming and Native AOT, and there the SDK would otherwise silently never reach the sidecar.
    /// </summary>
    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
    [JsonSerializable(typeof(FailureFlag))]
    [JsonSerializable(typeof(Experiment[]))]
    internal partial class FailureFlagsJsonContext : JsonSerializerContext
    {
    }
}
