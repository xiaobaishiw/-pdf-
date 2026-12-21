using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public sealed class WhiteboardDocumentService : IWhiteboardDocumentService
{
    public const string FileExtension = ".inkboard";
    private static readonly JsonSerializerOptions Options = CreateOptions();

    public WhiteboardDocument Create(string path, WhiteboardCreationOptions? options = null)
    {
        var fullPath = NormalizePath(path);
        var title = Path.GetFileNameWithoutExtension(fullPath);
        var width = WhiteboardDocument.DefaultCanvasWidth;
        var height = WhiteboardDocument.DefaultCanvasHeight;
        var state = new HandwritingDocumentState(
            fullPath,
            [new HandwritingPageState(1, Array.Empty<HandwritingStroke>(), width, height)]);
        var document = new WhiteboardDocument(
            WhiteboardDocument.CurrentFormatVersion,
            string.IsNullOrWhiteSpace(title) ? "未命名白板" : title,
            width,
            height,
            new WhiteboardViewportSnapshot(
                1,
                width / 2,
                height / 2,
                WhiteboardViewportSnapshot.CurrentCoordinateSpaceVersion),
            state,
            Appearance: new WhiteboardAppearance(
                options?.BackgroundColor ?? WhiteboardAppearance.Default.BackgroundColor,
                options?.Pattern ?? WhiteboardAppearance.Default.Pattern),
            InitialViewportPending: true);
        Save(fullPath, document);
        return document;
    }

    public WhiteboardDocument Load(string path)
    {
        var fullPath = NormalizePath(path);
        var json = File.ReadAllBytes(fullPath);
        // Files from this app are UTF-8 without a BOM. Retain StreamReader's legacy BOM detection.
        var document = json.Length > 0 && json[0] is 0xff or 0xfe or 0xef or 0x00
            ? JsonSerializer.Deserialize<WhiteboardDocument>(File.ReadAllText(fullPath), Options)
            : JsonSerializer.Deserialize<WhiteboardDocument>(json, Options);
        return Validate(document, fullPath);
    }

    private static WhiteboardDocument Validate(WhiteboardDocument? document, string fullPath)
    {
        if (document is null) throw new InvalidDataException("白板文件为空或格式无效。");

        if (document.FormatVersion < 1 || document.FormatVersion > WhiteboardDocument.CurrentFormatVersion)
        {
            throw new InvalidDataException($"不支持的白板文件版本：{document.FormatVersion}。");
        }

        if (document.CanvasWidth <= 0 || document.CanvasHeight <= 0)
        {
            throw new InvalidDataException("白板画布尺寸无效。");
        }

        return document with
        {
            Title = string.IsNullOrWhiteSpace(document.Title) ? Path.GetFileNameWithoutExtension(fullPath) : document.Title,
            Content = document.Content with { SourcePath = fullPath },
            ExpansionRestrictions = document.ExpansionRestrictions ?? WhiteboardExpansionRestrictions.None,
        };
    }

    public void Save(string path, WhiteboardDocument document) => SaveVerified(path, document);

    internal WhiteboardDocument SaveVerified(string path, WhiteboardDocument document,
        Action<WhiteboardDocument, WhiteboardDocument>? verify = null)
    {
        var fullPath = NormalizePath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var normalized = NormalizeDocument(document, fullPath);
        var json = JsonSerializer.SerializeToUtf8Bytes(normalized, Options);
        if (File.Exists(fullPath) && FileContent.Matches(fullPath, json))
            return normalized;

        var temporaryPath = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");

        try
        {
            using (var stream = new FileStream(
                       temporaryPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       bufferSize: 64 * 1024,
                       FileOptions.SequentialScan))
            {
                stream.Write(json);
                stream.Flush(flushToDisk: true);
            }
            // Check the complete byte stream (including ISF and embedded resources) and
            // run the editor's round-trip validation before replacing the user's last good file.
            if (!FileContent.Matches(temporaryPath, json))
                throw new IOException("白板写入不完整，已保留原文件。");
            var verified = normalized;
            if (verify is not null)
            {
                verified = Validate(JsonSerializer.Deserialize<WhiteboardDocument>(json, Options), fullPath);
                verify(document, verified);
            }
            File.Move(temporaryPath, fullPath, true);
            return verified;
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    internal static void ExportCopy(string source, string destination, WhiteboardDocument document,
        Action<WhiteboardDocument, WhiteboardDocument> verify, CancellationToken token)
    {
        ExportFile.Write(source, destination, FileExtension, () =>
        {
            var copy = NormalizeDocument(document, destination);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(copy, Options);
            token.ThrowIfCancellationRequested();
            var restored = Validate(JsonSerializer.Deserialize<WhiteboardDocument>(bytes, Options), destination);
            verify(copy, restored);
            return bytes;
        }, token);
    }

    private static WhiteboardDocument NormalizeDocument(WhiteboardDocument document, string fullPath) =>
        document with
        {
            FormatVersion = WhiteboardDocument.CurrentFormatVersion,
            Content = document.Content with { SourcePath = fullPath },
            ExpansionRestrictions = document.ExpansionRestrictions ?? WhiteboardExpansionRestrictions.None,
        };

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("白板文件路径不能为空。", nameof(path));
        }

        var fullPath = Path.GetFullPath(path);
        return string.Equals(Path.GetExtension(fullPath), FileExtension, StringComparison.OrdinalIgnoreCase)
            ? fullPath
            : fullPath + FileExtension;
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = false,
            PropertyNameCaseInsensitive = true,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        options.Converters.Add(new ColorJsonConverter());
        options.Converters.Add(new HandwritingPointJsonConverter());
        return options;
    }

    private sealed class ColorJsonConverter : JsonConverter<System.Windows.Media.Color>
    {
        public override System.Windows.Media.Color Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var argb = reader.GetUInt32();
            return System.Windows.Media.Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        }

        public override void Write(Utf8JsonWriter writer, System.Windows.Media.Color value, JsonSerializerOptions options)
            => writer.WriteNumberValue(((uint)value.A << 24) | ((uint)value.R << 16) | ((uint)value.G << 8) | value.B);
    }

    private sealed class HandwritingPointJsonConverter : JsonConverter<HandwritingPoint>
    {
        public override HandwritingPoint Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("无效的笔迹点。");
            reader.Read(); var x = reader.GetDouble();
            reader.Read(); var y = reader.GetDouble();
            reader.Read(); var pressure = reader.GetDouble();
            var timestampMs = 0.0;
            if (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                timestampMs = reader.GetDouble();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) { }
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
