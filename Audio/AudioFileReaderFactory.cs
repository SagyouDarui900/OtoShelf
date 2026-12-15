using System.Runtime.InteropServices;
using NAudio.Wave;

namespace OtoShelf.Audio;

public static class AudioFileReaderFactory
{
    public static WaveStream Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var extension = Path.GetExtension(fullPath);
        if (string.Equals(extension, ".flac", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return new MediaFoundationReader(
                    fullPath,
                    new MediaFoundationReader.MediaFoundationReaderSettings { RequestFloatOutput = true });
            }
            catch (COMException ex)
            {
                throw new NotSupportedException(
                    "このWindows環境ではFLACをデコードできません。Windows Media FoundationのFLAC対応を確認してください。",
                    ex);
            }
        }

        if (string.Equals(extension, ".wav", StringComparison.OrdinalIgnoreCase))
            return new AudioFileReader(fullPath);

        throw new NotSupportedException($"未対応の音声形式です: {extension}");
    }
}
