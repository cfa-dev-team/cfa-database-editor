using System.Text;

namespace CfaDatabaseEditor.Models;

public class CardFile
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    public string FilePath { get; set; } = string.Empty;
    public string FileName => Path.GetFileName(FilePath);
    public List<Card> Cards { get; set; } = new();
    public List<string> RawLines { get; set; } = new();
    public bool IsModified { get; set; }

    /// <summary>
    /// The encoding used to read/write this file.
    /// Built-in files are always UTF-8 (no BOM). Custom faction files follow the
    /// global.CustomFactionUTF8 flag in Custom Overrides.txt.
    /// </summary>
    public Encoding FileEncoding { get; set; } = Utf8NoBom;
}
