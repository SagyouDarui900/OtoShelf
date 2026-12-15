namespace OtoShelf.Audio;

public static class AudioFileFormats
{
    public static bool IsSupportedExtension(string? extension) =>
        string.Equals(extension, ".wav", StringComparison.OrdinalIgnoreCase)
        || string.Equals(extension, ".flac", StringComparison.OrdinalIgnoreCase);
}
