using System.Net;
using System.Text;
using WingCom.Core;

namespace WingCom.Eth;

/// <summary>수신된 메시지 한 건. 코덱이 잘라낸 프레임(UDP 는 데이터그램 한 개)을 나타냅니다.</summary>
public sealed class EthMessage
{
    public EthMessage(byte[] data, EndPoint? remoteEndPoint, long sessionId)
    {
        Data = data;
        RemoteEndPoint = remoteEndPoint;
        SessionId = sessionId;
        ReceivedAt = DateTimeOffset.Now;
    }

    /// <summary>프레임 페이로드 (구분자/길이 헤더 제외).</summary>
    public byte[] Data { get; }

    /// <summary>보낸 쪽 주소. UDS 에서는 비어 있을 수 있습니다.</summary>
    public EndPoint? RemoteEndPoint { get; }

    /// <summary>서버에서 받은 경우 세션 ID, 그 외에는 0.</summary>
    public long SessionId { get; }

    public DateTimeOffset ReceivedAt { get; }

    public int Length => Data.Length;

    public string GetString(Encoding? encoding = null) => (encoding ?? Encoding.UTF8).GetString(Data);

    /// <summary>"0A 1B FF" 형식의 16진 문자열.</summary>
    public string ToHex() => HexUtil.ToHex(Data);

    public override string ToString() => $"[{RemoteEndPoint}] {Length} bytes";
}
