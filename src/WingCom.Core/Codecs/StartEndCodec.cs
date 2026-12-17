namespace WingCom.Core.Codecs;

/// <summary>
/// 시작 바이트와 끝 바이트로 감싼 메시지 (예: STX 0x02 ... ETX 0x03). 장비 프로토콜에서 흔한 형식입니다.
/// 시작 바이트 앞의 쓰레기 데이터는 버립니다.
/// </summary>
public sealed class StartEndCodec : IFrameCodec
{
    public StartEndCodec(byte start, byte end, int maxFrameLength = 64 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFrameLength, 1);
        Start = start;
        End = end;
        MaxFrameLength = maxFrameLength;
    }

    /// <summary>STX(0x02) ... ETX(0x03)</summary>
    public static StartEndCodec StxEtx { get; } = new(0x02, 0x03);

    public byte Start { get; }
    public byte End { get; }
    public int MaxFrameLength { get; }

    public bool TryDecode(ReadOnlySpan<byte> buffer, out int payloadStart, out int payloadLength, out int consumed)
    {
        payloadStart = payloadLength = consumed = 0;
        int s = buffer.IndexOf(Start);
        if (s < 0)
        {
            // 시작 바이트가 없으면 전부 쓰레기이므로 버린다.
            consumed = buffer.Length;
            return false;
        }
        int e = buffer[(s + 1)..].IndexOf(End);
        if (e < 0)
        {
            if (buffer.Length - s > MaxFrameLength + 2)
                throw new InvalidDataException($"끝 바이트 없이 {MaxFrameLength} 바이트를 넘었습니다.");
            consumed = s; // 시작 바이트 앞 쓰레기만 버린다.
            return false;
        }
        payloadStart = s + 1;
        payloadLength = e;
        consumed = s + 1 + e + 1;
        return true;
    }

    public byte[] Encode(ReadOnlySpan<byte> payload)
    {
        var frame = new byte[payload.Length + 2];
        frame[0] = Start;
        payload.CopyTo(frame.AsSpan(1));
        frame[^1] = End;
        return frame;
    }
}
