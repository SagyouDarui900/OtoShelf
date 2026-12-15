using System.Buffers.Binary;
using System.Text;

namespace OtoShelf.Audio;

public sealed record FlacMetadata(int SampleRate, short Channels, short BitsPerSample, ulong TotalSamples)
{
    public static FlacMetadata Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
        if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "fLaC")
            throw new InvalidDataException("FLACファイルではありません。");

        var metadataHeader = reader.ReadBytes(4);
        if (metadataHeader.Length != 4)
            throw new InvalidDataException("FLACのメタデータヘッダーが不足しています。");
        var blockType = metadataHeader[0] & 0x7f;
        var blockSize = (metadataHeader[1] << 16) | (metadataHeader[2] << 8) | metadataHeader[3];
        if (blockType != 0 || blockSize != 34)
            throw new InvalidDataException("FLACの先頭メタデータがSTREAMINFOではありません。");

        var streamInfo = reader.ReadBytes(blockSize);
        if (streamInfo.Length != blockSize)
            throw new InvalidDataException("FLACのSTREAMINFOが途中で終わっています。");

        var packedStreamInfo = BinaryPrimitives.ReadUInt64BigEndian(streamInfo.AsSpan(10, sizeof(ulong)));
        var sampleRate = (int)(packedStreamInfo >> 44);
        var channels = (short)(((packedStreamInfo >> 41) & 0x7) + 1);
        var bitsPerSample = (short)(((packedStreamInfo >> 36) & 0x1f) + 1);
        var totalSamples = packedStreamInfo & 0x0f_ffff_ffff;
        if (sampleRate <= 0 || channels is < 1 or > 8 || bitsPerSample is < 4 or > 32)
            throw new InvalidDataException("FLACのSTREAMINFOに不正な音声形式が記録されています。");

        return new FlacMetadata(sampleRate, channels, bitsPerSample, totalSamples);
    }
}
