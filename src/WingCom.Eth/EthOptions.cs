using WingCom.Core.Codecs;

namespace WingCom.Eth;

/// <summary>서버·클라이언트 공통 설정.</summary>
public sealed class EthOptions
{
    /// <summary>스트림(TCP/UDS)을 메시지 단위로 자르는 코덱. 기본은 받은 그대로 전달하는 <see cref="RawCodec"/>. UDP 는 데이터그램 단위라 사용하지 않습니다.</summary>
    public IFrameCodec Codec { get; set; } = RawCodec.Instance;

    /// <summary>소켓 한 번 읽기에 쓰는 버퍼 크기(바이트).</summary>
    public int ReceiveBufferSize { get; set; } = 8 * 1024;

    /// <summary>연결마다 보낼 데이터를 쌓아두는 송신 큐 크기. 가득 차면 SendAsync 가 자리가 날 때까지 기다립니다.</summary>
    public int SendQueueCapacity { get; set; } = 1024;

    /// <summary>수신 메시지를 처리 워커에게 넘기는 큐 크기. 가득 차면 수신 루프가 잠시 멈춰 자연스럽게 흐름 제어가 됩니다.</summary>
    public int ReceiveQueueCapacity { get; set; } = 4096;

    /// <summary>
    /// 수신 큐를 동시에 처리하는 워커(스레드풀 작업) 수.
    /// 1 이면 받은 순서대로 처리하고, 2 이상이면 병렬 처리하는 대신 순서를 보장하지 않습니다.
    /// </summary>
    public int WorkerCount { get; set; } = 1;

    /// <summary>TCP Nagle 알고리즘 끄기 (작은 패킷 지연 최소화).</summary>
    public bool NoDelay { get; set; } = true;

    /// <summary>TCP Keep-Alive 사용.</summary>
    public bool KeepAlive { get; set; } = true;

    /// <summary>클라이언트 연결 시도 제한 시간.</summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>클라이언트 연결이 끊기면 자동으로 다시 연결합니다.</summary>
    public bool AutoReconnect { get; set; }

    /// <summary>재연결 시도 간격.</summary>
    public TimeSpan ReconnectDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>서버 최대 동시 접속 수. 0 이면 제한 없음.</summary>
    public int MaxConnections { get; set; }

    /// <summary>서버 Listen 대기열 길이.</summary>
    public int Backlog { get; set; } = 128;

    /// <summary>UDP 브로드캐스트 송신 허용.</summary>
    public bool EnableBroadcast { get; set; }

    internal EthOptions Validate()
    {
        ArgumentNullException.ThrowIfNull(Codec);
        ArgumentOutOfRangeException.ThrowIfLessThan(ReceiveBufferSize, 256);
        ArgumentOutOfRangeException.ThrowIfLessThan(SendQueueCapacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(ReceiveQueueCapacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(WorkerCount, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(MaxConnections);
        return this;
    }
}
