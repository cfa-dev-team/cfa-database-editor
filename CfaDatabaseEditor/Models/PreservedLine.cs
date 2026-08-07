namespace CfaDatabaseEditor.Models;

/// <summary>
/// A line from a card's source block that the parser did not recognise and that
/// <see cref="Services.GmlWriter.GenerateCardGml"/> therefore cannot reproduce:
/// an unknown global.X[CardStat] key, a malformed or misspelled assignment, or a
/// maintainer // comment. Without this the line would be silently deleted the
/// first time the card is edited and saved.
/// </summary>
public sealed class PreservedLine
{
    /// <summary>
    /// Name of the last recognised property that preceded this line in the source,
    /// or an empty string when nothing preceded it. The writer re-emits the line
    /// directly after that property so comments stay attached to what they annotate.
    /// Lines whose anchor is not emitted fall back to the end of the card block.
    /// </summary>
    public string Anchor { get; set; } = string.Empty;

    /// <summary>
    /// The source text, verbatim. May span several lines when an unrecognised key
    /// carried a multi-line string value.
    /// </summary>
    public string Text { get; set; } = string.Empty;
}
