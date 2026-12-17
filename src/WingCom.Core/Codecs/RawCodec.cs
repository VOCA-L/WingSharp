namespace WingCom.Core.Codecs;

/// <summary>자르지 않고 소켓에서 읽은 덩어리를 그대로 메시지로 전달합니다.</summary>
public sealed class RawCodec : IFrameCodec
{
    public static RawCodec Instance { get; } = new();

    public bool TryDecode(ReadOnlySpan<byte> buffer, out int payloadStart, out int payloadLength, out int consumed)
    {
        payloadStart = 0;
        payloadLength = consumed = buffer.Length;
        return buffer.Length > 0;
    }

    public byte[] Encode(ReadOnlySpan<byte> payload) => payload.ToArray();
}
