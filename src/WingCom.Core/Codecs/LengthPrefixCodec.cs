using System.Buffers.Binary;

namespace WingCom.Core.Codecs;

/// <summary>앞에 길이 헤더(1/2/4 바이트)가 붙는 메시지.</summary>
public sealed class LengthPrefixCodec : IFrameCodec
{
    /// <param name="prefixSize">길이 헤더 크기: 1, 2, 4.</param>
    /// <param name="bigEndian">길이 헤더 바이트 순서. 네트워크 표준은 big-endian.</param>
    /// <param name="lengthIncludesPrefix">길이 값에 헤더 자신의 크기가 포함되는지.</param>
    public LengthPrefixCodec(int prefixSize = 4, bool bigEndian = true, bool lengthIncludesPrefix = false, int maxFrameLength = 16 * 1024 * 1024)
    {
        if (prefixSize is not (1 or 2 or 4)) throw new ArgumentOutOfRangeException(nameof(prefixSize), "1, 2, 4 중 하나여야 합니다.");
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFrameLength, 1);
        PrefixSize = prefixSize;
        BigEndian = bigEndian;
        LengthIncludesPrefix = lengthIncludesPrefix;
        MaxFrameLength = maxFrameLength;
    }

    public int PrefixSize { get; }
    public bool BigEndian { get; }
    public bool LengthIncludesPrefix { get; }
    public int MaxFrameLength { get; }

    public bool TryDecode(ReadOnlySpan<byte> buffer, out int payloadStart, out int payloadLength, out int consumed)
    {
        payloadStart = PrefixSize;
        payloadLength = consumed = 0;
        if (buffer.Length < PrefixSize) return false;

        long length = PrefixSize switch
        {
            1 => buffer[0],
            2 => BigEndian ? BinaryPrimitives.ReadUInt16BigEndian(buffer) : BinaryPrimitives.ReadUInt16LittleEndian(buffer),
            _ => BigEndian ? BinaryPrimitives.ReadUInt32BigEndian(buffer) : BinaryPrimitives.ReadUInt32LittleEndian(buffer),
        };
        if (LengthIncludesPrefix) length -= PrefixSize;
        if (length < 0 || length > MaxFrameLength)
            throw new InvalidDataException($"잘못된 길이 헤더 값 {length}.");

        if (buffer.Length < PrefixSize + length) return false;
        payloadLength = (int)length;
        consumed = PrefixSize + payloadLength;
        return true;
    }

    public byte[] Encode(ReadOnlySpan<byte> payload)
    {
        long length = payload.Length + (LengthIncludesPrefix ? PrefixSize : 0);
        long max = PrefixSize switch { 1 => byte.MaxValue, 2 => ushort.MaxValue, _ => uint.MaxValue };
        if (length > max) throw new ArgumentException($"페이로드가 {PrefixSize} 바이트 길이 헤더로 표현할 수 있는 크기를 넘습니다.", nameof(payload));

        var frame = new byte[PrefixSize + payload.Length];
        var head = frame.AsSpan(0, PrefixSize);
        switch (PrefixSize)
        {
            case 1: head[0] = (byte)length; break;
            case 2:
                if (BigEndian) BinaryPrimitives.WriteUInt16BigEndian(head, (ushort)length);
                else BinaryPrimitives.WriteUInt16LittleEndian(head, (ushort)length);
                break;
            default:
                if (BigEndian) BinaryPrimitives.WriteUInt32BigEndian(head, (uint)length);
                else BinaryPrimitives.WriteUInt32LittleEndian(head, (uint)length);
                break;
        }
        payload.CopyTo(frame.AsSpan(PrefixSize));
        return frame;
    }
}
