using System.Text;

namespace WingCom.Core.Codecs;

/// <summary>구분자(예: CR LF)로 끝나는 메시지. 보낼 때 구분자를 붙이고, 받을 때 구분자를 떼어냅니다.</summary>
public sealed class DelimiterCodec : IFrameCodec
{
    private readonly byte[] _delimiter;

    public DelimiterCodec(ReadOnlySpan<byte> delimiter, int maxFrameLength = 1024 * 1024)
    {
        if (delimiter.IsEmpty) throw new ArgumentException("구분자가 비어 있습니다.", nameof(delimiter));
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFrameLength, 1);
        _delimiter = delimiter.ToArray();
        MaxFrameLength = maxFrameLength;
    }

    public DelimiterCodec(string delimiter, int maxFrameLength = 1024 * 1024)
        : this(Encoding.ASCII.GetBytes(delimiter), maxFrameLength) { }

    /// <summary>"\r\n"</summary>
    public static DelimiterCodec CrLf { get; } = new("\r\n");

    /// <summary>"\n"</summary>
    public static DelimiterCodec Lf { get; } = new("\n");

    public ReadOnlySpan<byte> Delimiter => _delimiter;

    public int MaxFrameLength { get; }

    public bool TryDecode(ReadOnlySpan<byte> buffer, out int payloadStart, out int payloadLength, out int consumed)
    {
        payloadStart = 0;
        int index = buffer.IndexOf(_delimiter);
        if (index < 0)
        {
            if (buffer.Length > MaxFrameLength + _delimiter.Length)
                throw new InvalidDataException($"구분자 없이 {MaxFrameLength} 바이트를 넘었습니다.");
            payloadLength = consumed = 0;
            return false;
        }
        payloadLength = index;
        consumed = index + _delimiter.Length;
        return true;
    }

    public byte[] Encode(ReadOnlySpan<byte> payload)
    {
        var frame = new byte[payload.Length + _delimiter.Length];
        payload.CopyTo(frame);
        _delimiter.CopyTo(frame.AsSpan(payload.Length));
        return frame;
    }
}
