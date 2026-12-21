using System.IO;
using System.Text.Json;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.Services.Input;

// Resolve once, before constructing any WPF ink canvases. A normal startup
// inherits the user's preference. Explicit trials remain isolated.
internal static class RemotePenMode
{
    private static readonly string[] Arguments = Environment.GetCommandLineArgs();
    internal static readonly bool Trial = Arguments.Contains("--pen-test");
    private static readonly bool NativeTrial = Trial && Arguments.Contains("--pen-native");
    internal static readonly bool ExplicitRemote = Arguments.Contains("--remote-pen");
    private static readonly bool UseDefault = !Trial && !ExplicitRemote &&
        !Arguments.Contains("--local-pen") && ReadDefault();
    internal static readonly bool Enabled = !NativeTrial && (Trial || ExplicitRemote || UseDefault);
    internal static readonly bool VoidLinkKeys = UseDefault || ((Trial || Enabled) && Arguments.Contains("--pen-f9-f10"));
    internal static readonly bool PointerTrial = Trial && Enabled && Arguments.Contains("--pen-pointer");
    internal static string Label => PointerTrial ? "指针对照" : Enabled ? "远程笔档位版" : "标准预览";

    private static string PreferencePath =>
        AppContext.GetData("Inkboard.RemotePenPreferencePath") as string ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "InkboardPdfStudio", "remote-pen.json");

    internal static bool ReadDefault()
    {
        try
        {
            var path = PreferencePath;
            return File.Exists(path) && JsonSerializer.Deserialize<bool>(File.ReadAllText(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    internal static void SaveDefault(bool enabled)
        => AtomicFileWriter.WriteAllText(PreferencePath, JsonSerializer.Serialize(enabled));

    internal static void SelectInputStack()
    {
        if (PointerTrial)
            AppContext.SetSwitch("Switch.System.Windows.Input.Stylus.EnablePointerSupport", true);
    }
}
