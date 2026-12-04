using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FailureFlags
{
    /// <summary>
    /// Reads JSON null as 0. One experiment with "rate": null must not fail the whole response.
    /// </summary>
    internal sealed class NullAsZeroConverter : JsonConverter<float>
    {
        public override bool HandleNull => true;

        public override float Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return reader.TokenType == JsonTokenType.Null ? 0f : reader.GetSingle();
        }

        public override void Write(Utf8JsonWriter writer, float value, JsonSerializerOptions options)
        {
            writer.WriteNumberValue(value);
        }
    }
}
