using System.IO;
using System.Text;
using System.Windows.Media;
using iText.IO.Font;
using iText.Kernel.Font;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

/// <summary>Resolve a fixed list of local faces. Never interpret a font family from a PDF as a pathname.</summary>
public sealed class PdfEditFonts
{
    private sealed record Family(string Name, string Regular, string Bold, string? Italic = null, string? BoldItalic = null);
    private static readonly string DirectoryPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
    private static readonly Family[] Families =
    [
        new("Microsoft YaHei","msyh.ttc","msyhbd.ttc"),
        new("Microsoft JhengHei","msjh.ttc","msjhbd.ttc"),
        new("DengXian","Deng.ttf","Dengb.ttf"),
        new("Arial","arial.ttf","arialbd.ttf","ariali.ttf","arialbi.ttf"),
        new("Times New Roman","times.ttf","timesbd.ttf","timesi.ttf","timesbi.ttf"),
        new("Consolas","consola.ttf","consolab.ttf","consolai.ttf","consolaz.ttf"),
        new("Courier New","cour.ttf","courbd.ttf","couri.ttf","courbi.ttf"),
        new("Segoe UI Symbol","seguisym.ttf","seguisym.ttf"),
        new("Segoe UI","segoeui.ttf","segoeuib.ttf","segoeuii.ttf","segoeuiz.ttf"),
        new("SimSun","simsun.ttc","simsun.ttc"),
        new("SimHei","simhei.ttf","simhei.ttf"),
        new("KaiTi","simkai.ttf","simkai.ttf"),
        new("FangSong","simfang.ttf","simfang.ttf"),
        new("Calibri","calibri.ttf","calibrib.ttf","calibrii.ttf","calibriz.ttf"),
        new("Cambria","cambria.ttc","cambriab.ttf","cambriai.ttf","cambriaz.ttf"),
        new("Georgia","georgia.ttf","georgiab.ttf","georgiai.ttf","georgiaz.ttf"),
        new("Tahoma","tahoma.ttf","tahomabd.ttf"),
        new("Verdana","verdana.ttf","verdanab.ttf","verdanai.ttf","verdanaz.ttf"),
        new("Arial Narrow","arialn.ttf","arialnb.ttf","arialni.ttf","arialnbi.ttf"),
        new("Arial Black","ariblk.ttf","ariblk.ttf"),
        new("Impact","impact.ttf","impact.ttf"),
        new("Trebuchet MS","trebuc.ttf","trebucbd.ttf","trebucit.ttf","trebucbi.ttf"),
        new("Segoe UI Light","segoeuil.ttf","segoeuib.ttf","seguili.ttf","segoeuiz.ttf"),
        new("Segoe UI Semibold","seguisb.ttf","segoeuib.ttf","seguisbi.ttf","segoeuiz.ttf"),
        new("Calibri Light","calibril.ttf","calibrib.ttf","calibrili.ttf","calibriz.ttf"),
        new("Microsoft YaHei Light","msyhl.ttc","msyhbd.ttc")
    ];
    public static IReadOnlyList<string> Available { get; } = Families.Where(f => Exists(f.Regular)).Select(f => f.Name).ToArray();
    private readonly Dictionary<string, PdfFont> _fonts = new();
    private readonly Dictionary<(string, bool, bool), Face> _preferred = new();
    internal sealed record Face(PdfFont Font, bool Slant, bool Stroke);
    private static bool Exists(string path) => File.Exists(Path.Combine(DirectoryPath, path));

    // Match weight-specific files by the same allowlist as PDF embedding.
    // A family in a PDF is always a display name, never a path.
    internal static bool IsSpecialFace(string name) => name is "Arial Black" or "Impact" or "Trebuchet MS" or
        "Segoe UI Light" or "Segoe UI Semibold" or "Calibri Light" or "Microsoft YaHei Light";
    internal static string? LocalFaceFile(string name, bool bold, bool italic)
    {
        var family = Families.FirstOrDefault(f => f.Name == name);
        if (family == null) return null;
        var file = italic ? (bold ? family.BoldItalic : family.Italic) : (bold ? family.Bold : family.Regular);
        return file != null && Exists(file) ? Path.Combine(DirectoryPath,file) : null;
    }

    internal static PdfTextStyle FromSource(string name, double size, Color color)
    {
        var alias = name.Split('+').Last().Replace(" ", "").Replace("-", "").ToLowerInvariant();
        var latin = alias.Contains("times") ? "Times New Roman" :
            alias.Contains("calibri") ? "Calibri" : alias.Contains("cambria") ? "Cambria" :
            alias.Contains("georgia") ? "Georgia" : alias.Contains("tahoma") ? "Tahoma" :
            alias.Contains("verdana") ? "Verdana" : alias.Contains("arialnarrow") ? "Arial Narrow" :
            alias.Contains("courier") ? "Courier New" : alias.Contains("consolas") ? "Consolas" : "Arial";
        var family = alias.Contains("fangsong") || alias.Contains("仿宋") ? "FangSong" :
            alias.Contains("kaiti") || alias.Contains("楷体") ? "KaiTi" :
            alias.Contains("simsun") || alias.Contains("song") || alias.Contains("宋体") ? "SimSun" :
            alias.Contains("jheng") || alias.Contains("mingliu") ? "Microsoft JhengHei" :
            alias.Contains("yahei") || alias.Contains("heiti") || alias.Contains("cjk") || alias.Contains("微软雅黑") ? "Microsoft YaHei" :
            alias.Contains("simhei") || alias == "黑体" ? "SimHei" :
            alias.Contains("deng") || alias.Contains("等线") ? "DengXian" :
            alias.Contains("segoeuisymbol") ?
                "Segoe UI Symbol" : alias.Contains("segoe") ? "Segoe UI" : latin;
        var special = alias.Contains("arialblack") ? "Arial Black" :
            alias.StartsWith("impact") ? "Impact" : alias.Contains("trebuchet") ? "Trebuchet MS" :
            alias.Contains("segoeuilight") ? "Segoe UI Light" :
            alias.Contains("segoeuisemibold") ? "Segoe UI Semibold" :
            alias.Contains("calibrilight") ? "Calibri Light" :
            alias.Contains("yaheilight") || alias.Contains("微软雅黑light") ? "Microsoft YaHei Light" : null;
        if (special != null && Available.Contains(special)) family = special;
        if (!Available.Contains(family)) family = Available.Contains("Arial") && family == latin ? "Arial" :
            Available.FirstOrDefault() ?? "Arial";
        return new(family, Math.Clamp(Math.Round(size, 2), 1, 512), (alias.Contains("bold") || alias.Contains("black")) &&
            family is not ("Arial Black" or "Segoe UI Semibold"),
            alias.Contains("italic") || alias.Contains("oblique"), color, Colors.Transparent);
    }

    internal Face Resolve(PdfTextStyle style, string text)
    {
        if (!double.IsFinite(style.Size) || style.Size is < 1 or > 512) throw new InvalidDataException("字号应在 1 到 512 之间。");
        var face = Load(style.Family, style.Bold, style.Italic);
        if (Contains(face.Font, text)) return face;
        foreach (var name in Available)
        {
            if (name == style.Family) continue;
            var fallback = Load(name, style.Bold, style.Italic);
            if (Contains(fallback.Font, text)) return fallback;
        }
        throw new InvalidDataException($"本机缺少能显示“{text}”的字体。已保留原版，请换用支持该字符的字体。");
    }

    private static bool Contains(PdfFont font, string text)
    {
        foreach (var c in text.EnumerateRunes())
            if (Rune.IsControl(c) || !font.ContainsGlyph(c.Value)) return false;
        return true;
    }

    private Face Load(string name, bool bold, bool italic)
    {
        if (_preferred.TryGetValue((name, bold, italic), out var existing)) return existing;
        var family = Families.FirstOrDefault(f => f.Name == name);
        if (family is null || !Exists(family.Regular))
            throw new InvalidDataException("当前字体不可用，请在编辑栏选择其他本机字体。");
        var file = bold ? family.Bold : family.Regular;
        if (!Exists(file)) file = family.Regular;
        var slant = italic;
        if (italic && (bold ? family.BoldItalic : family.Italic) is { } variant && Exists(variant))
        {
            file = variant;
            slant = false;
        }
        if (!_fonts.TryGetValue(file, out var font))
        {
            var path = Path.Combine(DirectoryPath, file);
            const PdfFontFactory.EmbeddingStrategy embed = PdfFontFactory.EmbeddingStrategy.FORCE_EMBEDDED;
            font = file.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase)
                ? PdfFontFactory.CreateTtcFont(path, 0, PdfEncodings.IDENTITY_H, embed, true)
                : PdfFontFactory.CreateFont(path, PdfEncodings.IDENTITY_H, embed, true);
            _fonts.Add(file, font);
        }
        return _preferred[(name, bold, italic)] = new(font, slant, bold && (file == family.Regular || family.Bold == family.Regular));
    }
}
