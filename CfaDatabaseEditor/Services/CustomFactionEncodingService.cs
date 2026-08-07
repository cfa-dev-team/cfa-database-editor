using System.Text;
using CfaDatabaseEditor.Models;

namespace CfaDatabaseEditor.Services;

/// <summary>
/// A single file that failed an encoding scan, with a sample of the offending content.
/// </summary>
public class EncodingOffender
{
    public string FileName { get; init; } = "";
    public string Detail { get; init; } = "";

    public override string ToString() =>
        string.IsNullOrEmpty(Detail) ? FileName : $"{FileName} — {Detail}";
}

/// <summary>
/// Outcome of scanning the custom faction files for encoding compatibility.
/// </summary>
public class EncodingScanResult
{
    public List<string> ScannedFiles { get; } = new();
    public List<string> MissingFiles { get; } = new();
    public List<EncodingOffender> Offenders { get; } = new();

    public bool IsClean => Offenders.Count == 0;

    /// <summary>Human-readable list of offenders, one per line, capped for dialog display.</summary>
    public string DescribeOffenders(int maxFiles = 6)
    {
        var shown = Offenders.Take(maxFiles).Select(o => "  • " + o);
        var text = string.Join("\n", shown);
        if (Offenders.Count > maxFiles)
            text += $"\n  … and {Offenders.Count - maxFiles} more file(s)";
        return text;
    }
}

/// <summary>
/// Scans and converts the encoding of user custom faction card files.
///
/// The CFA engine decides how to read them from global.CustomFactionUTF8 in
/// Custom Overrides.txt (see factions_custom_load.gml): UTF-8 when the flag is
/// truthy, Windows-1251 otherwise. An absent flag reads as 0, so Windows-1251 is
/// the default. Custom Overrides.txt itself is never re-encoded — TextLoad.gml
/// reads it with file_read_utf8() unconditionally — but it is still scanned,
/// because the in-game font only renders the Windows-1251 repertoire.
/// </summary>
public static class CustomFactionEncodingService
{
    public const string OverridesFileName = "Custom Overrides.txt";

    /// <summary>
    /// Absolute paths of the custom faction card files that exist on disk, plus the
    /// names of any declared-but-missing ones. Two factions may share a file
    /// (a clan and its parent nation), so results are de-duplicated.
    /// </summary>
    public static (List<string> Existing, List<string> Missing) ResolveFactionFiles(
        string textPath, CustomOverridesData? overrides)
    {
        var existing = new List<string>();
        var missing = new List<string>();
        if (overrides == null) return (existing, missing);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var faction in overrides.Factions)
        {
            if (string.IsNullOrWhiteSpace(faction.FileName)) continue;

            var fullPath = Path.Combine(textPath, faction.FileName);
            if (!seen.Add(Path.GetFullPath(fullPath))) continue;

            if (File.Exists(fullPath)) existing.Add(fullPath);
            else missing.Add(faction.FileName);
        }

        return (existing, missing);
    }

    /// <summary>
    /// Flags custom faction files whose bytes are not valid UTF-8 — i.e. legacy
    /// Windows-1251 files that must be converted before the UTF-8 flag can be set.
    /// Pure-ASCII files pass, and are correctly left alone.
    /// </summary>
    public static EncodingScanResult ScanUtf8Validity(string textPath, CustomOverridesData? overrides)
    {
        var result = new EncodingScanResult();
        var (existing, missing) = ResolveFactionFiles(textPath, overrides);
        result.MissingFiles.AddRange(missing);

        foreach (var path in existing)
        {
            var name = Path.GetFileName(path);
            result.ScannedFiles.Add(name);

            if (GmlParser.IsValidUtf8(File.ReadAllBytes(path))) continue;

            result.Offenders.Add(new EncodingOffender
            {
                FileName = name,
                Detail = "not valid UTF-8 (looks like Windows-1251)"
            });
        }

        return result;
    }

    /// <summary>
    /// Flags files containing characters that Windows-1251 cannot represent.
    /// Covers the custom faction files and Custom Overrides.txt.
    /// </summary>
    public static EncodingScanResult ScanWin1251Compatibility(string textPath, CustomOverridesData? overrides)
    {
        var result = new EncodingScanResult();
        var (existing, missing) = ResolveFactionFiles(textPath, overrides);
        result.MissingFiles.AddRange(missing);

        var paths = new List<string>(existing);
        var overridesPath = Path.Combine(textPath, OverridesFileName);
        if (File.Exists(overridesPath)) paths.Add(overridesPath);

        foreach (var path in paths)
        {
            var name = Path.GetFileName(path);
            result.ScannedFiles.Add(name);

            var text = GmlParser.DecodeAuto(File.ReadAllBytes(path));
            var detail = DescribeUnrepresentableCharacters(text);
            if (detail == null) continue;

            result.Offenders.Add(new EncodingOffender { FileName = name, Detail = detail });
        }

        return result;
    }

    /// <summary>
    /// Converts custom faction files from Windows-1251 to UTF-8 (no BOM).
    /// Files that already decode as valid UTF-8 are left untouched; the rest are
    /// transcoded with their line endings normalized to CRLF.
    /// Returns the number of files rewritten.
    /// </summary>
    public static int ConvertToUtf8(string textPath, CustomOverridesData? overrides)
    {
        var win1251 = GmlParser.GetWin1251Encoding();
        var utf8 = GmlParser.GetBuiltInEncoding();
        var (existing, _) = ResolveFactionFiles(textPath, overrides);

        int converted = 0;
        foreach (var path in existing)
        {
            var bytes = File.ReadAllBytes(path);
            if (GmlParser.IsValidUtf8(bytes)) continue;

            var text = GmlParser.ToCrlf(win1251.GetString(bytes));
            File.WriteAllBytes(path, utf8.GetBytes(text));
            converted++;
        }

        return converted;
    }

    /// <summary>
    /// Converts custom faction files from UTF-8 to Windows-1251. Files that are not
    /// valid UTF-8 are already Windows-1251 and are left untouched. Custom
    /// Overrides.txt is deliberately excluded — the engine always reads it as UTF-8.
    /// Call <see cref="ScanWin1251Compatibility"/> first; this method assumes the
    /// content is representable and will substitute '?' for anything that is not.
    /// Returns the number of files rewritten.
    /// </summary>
    public static int ConvertToWin1251(string textPath, CustomOverridesData? overrides)
    {
        var win1251 = GmlParser.GetWin1251Encoding();
        var (existing, _) = ResolveFactionFiles(textPath, overrides);

        int converted = 0;
        foreach (var path in existing)
        {
            var bytes = File.ReadAllBytes(path);
            if (!GmlParser.IsValidUtf8(bytes)) continue;

            var text = GmlParser.ToCrlf(GmlParser.DecodeAuto(bytes));
            var reencoded = win1251.GetBytes(text);

            // Byte-identical means the file was already Windows-1251-clean with CRLF
            // endings — typically pure ASCII. Nothing to rewrite.
            if (reencoded.AsSpan().SequenceEqual(bytes)) continue;

            File.WriteAllBytes(path, reencoded);
            converted++;
        }

        return converted;
    }

    /// <summary>
    /// Returns a description of the characters in <paramref name="text"/> that
    /// Windows-1251 cannot round-trip, or null when everything is representable.
    /// </summary>
    private static string? DescribeUnrepresentableCharacters(string text, int maxSamples = 5)
    {
        var win1251 = GmlParser.GetWin1251Encoding();
        var samples = new List<string>();
        var seen = new HashSet<char>();
        int line = 1;
        int total = 0;

        foreach (var c in text)
        {
            if (c == '\n') { line++; continue; }
            if (c == '\r' || c == '\t') continue;

            // A character survives Windows-1251 only if it round-trips unchanged.
            if (win1251.GetString(win1251.GetBytes(new[] { c })) == c.ToString()) continue;

            total++;
            if (seen.Add(c) && samples.Count < maxSamples)
                samples.Add($"line {line}: '{c}' (U+{(int)c:X4})");
        }

        if (total == 0) return null;

        var detail = string.Join(", ", samples);
        if (total > samples.Count)
            detail += $", +{total - samples.Count} more";
        return detail;
    }
}
