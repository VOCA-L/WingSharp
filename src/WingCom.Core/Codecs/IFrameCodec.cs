namespace WingCom.Core.Codecs;

/// <summary>
/// 바이트 스트림(시리얼·TCP·UDS)을 메시지(프레임) 단위로 자르고, 보낼 때 프레임을 만드는 규칙.
/// 구현은 상태를 갖지 않아야 하며 여러 연결이 같은 인스턴스를 동시에 써도 안전해야 합니다.
/// </summary>
public interface IFrameCodec
{
    /// <summary>
    /// 버퍼 앞부분에서 프레임 하나를 찾습니다.
    /// </summary>
    /// <param name="buffer">아직 처리하지 않은 수신 데이터.</param>
    /// <param name="payloadStart">버퍼 안에서 페이로드가 시작하는 위치.</param>
    /// <param name="payloadLength">페이로드 길이.</param>
    /// <param name="consumed">
    /// 버퍼 앞에서 버릴 바이트 수. true 일 때는 프레임 전체 크기(1 이상)이고,
    /// false 일 때도 앞쪽 쓰레기 데이터를 버리려면 0 보다 큰 값을 돌려줄 수 있습니다.
    /// </param>
    /// <returns>완성된 프레임이 있으면 true. 데이터가 더 필요하면 false.</returns>
    bool TryDecode(ReadOnlySpan<byte> buffer, out int payloadStart, out int payloadLength, out int consumed);

    /// <summary>페이로드를 전송할 프레임 바이트로 만듭니다.</summary>
    byte[] Encode(ReadOnlySpan<byte> payload);
}
