using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace InkboardPdfStudio.Editor.Ink;

public static class HandwritingDocumentStateSerializer
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    public static string Serialize(HandwritingDocumentState state)
        => JsonSerializer.Serialize(state, Options);

    internal static byte[] SerializeUtf8(HandwritingDocumentState state)
        => JsonSerializer.SerializeToUtf8Bytes(state, Options);

    internal static HandwritingDocumentState Deserialize(ReadOnlySpan<byte> json)
        => JsonSerializer.Deserialize<HandwritingDocumentState>(json, Options)
           ?? throw new JsonException("批注数据为空。");

    public static HandwritingDocumentState Deserialize(string json)
        => JsonSerializer.Deserialize<HandwritingDocumentState>(json, Options)
           ?? new HandwritingDocumentState(string.Empty, Array.Empty<HandwritingPageState>());

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = false,
        };

        options.Converters.Add(new JsonStringEnumConverter());
        options.Converters.Add(new ColorJsonConverter());
        options.Converters.Add(new HandwritingPointJsonConverter());
        return options;
    }

    private sealed class ColorJsonConverter : JsonConverter<Color>
    {
        public override Color Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var argb = reader.GetUInt32();
            return Color.FromArgb(
                (byte)(argb >> 24),
                (byte)(argb >> 16),
                (byte)(argb >> 8),
                (byte)argb);
        }

        public override void Write(Utf8JsonWriter writer, Color value, JsonSerializerOptions options)
        {
            var argb = ((uint)value.A << 24)
                       | ((uint)value.R << 16)
                       | ((uint)value.G << 8)
                       | value.B;
            writer.WriteNumberValue(argb);
        }
    }

    private sealed class HandwritingPointJsonConverter : JsonConverter<HandwritingPoint>
    {
        public override HandwritingPoint Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw new JsonException("HandwritingPoint must be encoded as an array.");
            }

            reader.Read();
            var x = reader.GetDouble();
            reader.Read();
            var y = reader.GetDouble();
            reader.Read();
            var pressure = reader.GetDouble();

            var timestampMs = 0d;
            reader.Read();
            if (reader.TokenType == JsonTokenType.Number)
            {
                timestampMs = reader.GetDouble();
                reader.Read();
            }

            if (reader.TokenType != JsonTokenType.EndArray)
            {
                throw new JsonException("Unexpected handwriting point payload.");
            }

            return new HandwritingPoint(x, y, pressure, timestampMs);
        }

        public override void Write(Utf8JsonWriter writer, HandwritingPoint value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(value.X);
            writer.WriteNumberValue(value.Y);
            writer.WriteNumberValue(value.Pressure);
            writer.WriteNumberValue(value.TimestampMs);
            writer.WriteEndArray();
        }
    }
}
