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
        new("SimHei","simhei.ttf","simhei.ttf")
    ];
    public static IReadOnlyList<string> Available { get; } = Families.Where(f => Exists(f.Regular)).Select(f => f.Name).ToArray();
    private readonly Dictionary<string, PdfFont> _fonts = new();
    private readonly Dictionary<(string, bool, bool), Face> _preferred = new();
    internal sealed record Face(PdfFont Font, bool Slant, bool Stroke);
    private static bool Exists(string path) => File.Exists(Path.Combine(DirectoryPath, path));

    internal static PdfTextStyle FromSource(string name, double size, Color color)
    {
        var alias = name.Replace(" ", "").ToLowerInvariant();
        var latin = alias.Contains("times") ? "Times New Roman" :
            alias.Contains("courier") ? "Courier New" : alias.Contains("consolas") ? "Consolas" : "Arial";
        var family = alias.Contains("simsun") || alias.Contains("song") ? "SimSun" :
            alias.Contains("jheng") || alias.Contains("mingliu") ? "Microsoft JhengHei" :
            alias.Contains("yahei") || alias.Contains("heiti") || alias.Contains("cjk") ? "Microsoft YaHei" :
            alias.Contains("simhei") ? "SimHei" : alias.Contains("deng") ? "DengXian" :
            alias.Contains("segoeuisymbol") ?
                "Segoe UI Symbol" : alias.Contains("segoe") ? "Segoe UI" : latin;
        if (!Available.Contains(family)) family = Available.FirstOrDefault() ?? "Arial";
        return new(family, Math.Clamp(Math.Round(size, 2), 1, 512), alias.Contains("bold") || alias.Contains("black"),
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
