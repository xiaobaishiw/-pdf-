using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InkboardPdfStudio.Services.Documents;

public interface IToolSettingsStore
{
    ToolSettingsSnapshot? Load();
    void Save(ToolSettingsSnapshot snapshot);
}

public sealed class ToolSettingsSnapshot
{
    public string SelectedTool { get; set; } = "Select";
    public bool HoldToShapeEnabled { get; set; }
    public int HoldToShapeDwellMilliseconds { get; set; } = 450;

    public Dictionary<string, ToolSettingsEntry> ToolSettings { get; set; } = new();
    public List<ColorSlotEntry> ColorSlots { get; set; } = new();
    public int PenButtonBindingsVersion { get; set; } = 2;
    public List<PenButtonBindingEntry> PenButtonBindings { get; set; } = new();
    public List<CommentStylePreset> CommentPresets { get; set; } = new();

    /// <summary>Voidlink 双击手势映射到 Windows 的快捷键（如 F13 / Ctrl+Alt+E）。</summary>
    public string? PenDoubleTapShortcut { get; set; }

    /// <summary>Voidlink 轻捏手势映射到 Windows 的快捷键（如 F14 / Ctrl+Alt+S）。</summary>
    public string? PenSqueezeShortcut { get; set; }
}

/// <summary>注释样式预设：一键保存/复用一条注释的全部设定（含避让半径）。</summary>
public sealed class CommentStylePreset
{
    public string Name { get; set; } = string.Empty;

    public byte MarkerRed { get; set; } = 37;
    public byte MarkerGreen { get; set; } = 99;
    public byte MarkerBlue { get; set; } = 235;
    public byte BorderRed { get; set; } = 229;
    public byte BorderGreen { get; set; } = 209;
    public byte BorderBlue { get; set; } = 139;
    public byte FillRed { get; set; } = 255;
    public byte FillGreen { get; set; } = 253;
    public byte FillBlue { get; set; } = 244;
    public byte TextRed { get; set; } = 37;
    public byte TextGreen { get; set; } = 49;
    public byte TextBlue { get; set; } = 66;

    public double BorderThickness { get; set; } = 3;
    public double CardWidth { get; set; } = 390;
    public double CardMinHeight { get; set; } = 150;
    public double CardPadding { get; set; } = 22;
    public double CardCornerRadius { get; set; } = 16;
    public double FontSize { get; set; } = 14;
    public bool ShowHoverPreview { get; set; } = true;
    public double MarkerSize { get; set; } = 28;
    public double MarkerCornerRadius { get; set; } = 6;
    public double MarkerPadding { get; set; } = 3;
    public double BoundaryRadius { get; set; } = 22;
}

/// <summary>
/// 软件内数位笔按键绑定：<see cref="Key"/> 是按键键值（GUID 或归一化名称，或虚拟的鼠标右键/中键键）。
/// 只保存与默认行为不同的绑定。
/// </summary>
public sealed class PenButtonBindingEntry
{
    public string Scope { get; set; } = "global";
    public string DeviceId { get; set; } = "*";
    public string ButtonId { get; set; } = string.Empty;
    public string ActionId { get; set; } = string.Empty;
    public Dictionary<string, string> Parameters { get; set; } = new();

    // Kept for one-way migration and downgrade readability. Runtime code never dispatches from these fields.
    public string Key { get; set; } = string.Empty;
    public string? Name { get; set; }
    [JsonConverter(typeof(LegacyStringJsonConverter))]
    public string Action { get; set; } = "None";
}

public sealed class LegacyStringJsonConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString() ?? string.Empty,
            JsonTokenType.Number when reader.TryGetInt64(out var integer) =>
                integer.ToString(CultureInfo.InvariantCulture),
            JsonTokenType.Number => reader.GetDecimal().ToString(CultureInfo.InvariantCulture),
            JsonTokenType.Null => string.Empty,
            _ => throw new JsonException($"Expected a legacy string or number, got {reader.TokenType}.")
        };

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        => writer.WriteStringValue(value);
}

public sealed class ToolSettingsEntry
{
    public byte Red { get; set; }
    public byte Green { get; set; }
    public byte Blue { get; set; }
    public double Thickness { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double[]? ThicknessPresets { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ActiveThicknessPreset { get; set; }
    public double Opacity { get; set; }
    public bool SmoothLines { get; set; }

    public bool PenTipHighlightEnabled { get; set; }

    /// <summary>笔尖高亮模式："Ring"（光标环）或 "Tip"（笔尖圆点）。</summary>
    public string PenTipHighlightMode { get; set; } = "Ring";

    /// <summary>笔尖圆点的最小显示尺寸（屏幕像素）。</summary>
    public double PenTipMinimumSize { get; set; } = 10;

    public byte? CommentBorderRed { get; set; }
    public byte? CommentBorderGreen { get; set; }
    public byte? CommentBorderBlue { get; set; }
    public byte? CommentFillRed { get; set; }
    public byte? CommentFillGreen { get; set; }
    public byte? CommentFillBlue { get; set; }
    public byte? CommentTextRed { get; set; }
    public byte? CommentTextGreen { get; set; }
    public byte? CommentTextBlue { get; set; }
    public double CommentBorderThickness { get; set; }
    public double? CommentCardWidth { get; set; }
    public double? CommentCardMinHeight { get; set; }
    public double? CommentCardPadding { get; set; }
    public double? CommentCardCornerRadius { get; set; }
    public double? CommentFontSize { get; set; }
    public bool? CommentShowHoverPreview { get; set; }
    public double? CommentMarkerSize { get; set; }
    public double? CommentMarkerCornerRadius { get; set; }
    public double? CommentMarkerPadding { get; set; }
    public double? CommentBoundaryRadius { get; set; }
}

public sealed class ColorSlotEntry
{
    public string Id { get; set; } = string.Empty;
    public byte Red { get; set; }
    public byte Green { get; set; }
    public byte Blue { get; set; }
    public bool IsSelected { get; set; }
}
