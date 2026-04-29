using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace InkboardPdfStudio.Editor.Ink;

public static class HandwritingDocumentStateSerializer
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    public static string Serialize(HandwritingDocumentState state)
        => JsonSerializer.Serialize(state, Options);

    public static HandwritingDocumentState Deserialize(string json)
        => JsonSerializer.Deserialize<HandwritingDocumentState>(json, Options)
           ?? new HandwritingDocumentState(string.Empty, Array.Empty<HandwritingPageState>());

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
        };

        options.Converters.Add(new JsonStringEnumConverter());
        options.Converters.Add(new ColorJsonConverter());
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
}
