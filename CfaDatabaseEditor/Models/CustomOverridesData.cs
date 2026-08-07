namespace CfaDatabaseEditor.Models;

/// <summary>
/// Raw data for a single custom faction entry parsed from Custom Overrides.txt.
/// </summary>
public class CustomFactionData
{
    public int Index { get; set; }            // Array index [100], [101], etc.
    public int ClanId { get; set; }           // 0 = nation, >0 = it's a clan with this ID
    public int NationId { get; set; }         // For nations: the ID used in DCards. For clans: parent nation or -1
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";
}

/// <summary>
/// All custom overrides parsed from Custom Overrides.txt.
/// </summary>
public class CustomOverridesData
{
    public List<CustomFactionData> Factions { get; set; } = new();
    public int MaxCustomFaction { get; set; }
    public int? AllCardOverride { get; set; }
    public int? CustomCardStartId { get; set; }

    /// <summary>
    /// Mirrors global.CustomFactionUTF8 in Custom Overrides.txt.
    /// When true, the custom faction *card* files are encoded in UTF-8.
    /// When false or null (flag absent), they are Windows-1251 — the CFA engine
    /// treats the missing global as 0 because zero_uninitialized_vars=1.
    /// Custom Overrides.txt itself is always UTF-8: TextLoad.gml reads it with
    /// file_read_utf8() unconditionally, so its encoding never follows this flag.
    /// New custom factions default to true.
    /// </summary>
    public bool? CustomFactionUTF8 { get; set; }

    /// <summary>
    /// Lines from Custom Overrides.txt that are NOT faction-related or AllCard,
    /// preserved so we don't lose other user overrides when rewriting.
    /// </summary>
    public List<string> OtherLines { get; set; } = new();
}

/// <summary>
/// Built-in faction entries parsed from NoUse.txt's CustomFaction* array
/// (indices 0-99). The container tracks an in-memory dirty flag so we can
/// avoid rewriting NoUse.txt when nothing changed.
/// </summary>
public class BuiltInFactionsData
{
    public List<CustomFactionData> Factions { get; set; } = new();
    public bool IsModified { get; set; }
}
