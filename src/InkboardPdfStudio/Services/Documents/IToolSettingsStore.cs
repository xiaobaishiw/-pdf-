namespace InkboardPdfStudio.Services.Documents;

public interface IToolSettingsStore
{
    ToolSettingsSnapshot? Load();
    void Save(ToolSettingsSnapshot snapshot);
}

public sealed class ToolSettingsSnapshot
{
    public string SelectedTool { get; set; } = "Select";
    public Dictionary<string, ToolSettingsEntry> ToolSettings { get; set; } = new();
    public List<ColorSlotEntry> ColorSlots { get; set; } = new();
}

public sealed class ToolSettingsEntry
{
    public byte Red { get; set; }
    public byte Green { get; set; }
    public byte Blue { get; set; }
    public double Thickness { get; set; }
    public double Opacity { get; set; }
    public bool SmoothLines { get; set; }
    public bool LinePredictionEnabled { get; set; }
    public bool PenTipHighlightEnabled { get; set; }
    public bool TemporaryEraserSyncsTipSize { get; set; }
}

public sealed class ColorSlotEntry
{
    public string Id { get; set; } = string.Empty;
    public byte Red { get; set; }
    public byte Green { get; set; }
    public byte Blue { get; set; }
    public bool IsSelected { get; set; }
}
