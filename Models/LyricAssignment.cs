namespace OtoShelf.Models;

public sealed class LyricAssignment
{
    public Guid PhonemeEntryId { get; set; }
    public int Position { get; set; }
    public string AudioSourcePath { get; set; } = string.Empty;
}
