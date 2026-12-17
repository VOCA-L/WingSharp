using System.IO.Ports;
using WingCom.Core.Codecs;

namespace WingCom.Serial;

/// <summary>시리얼 포트 설정. 통신 설정(보레이트 등)과 큐·워커 설정을 함께 담습니다.</summary>
public sealed class SerialOptions
{
    /// <summary>포트 이름 (예: "COM3").</summary>
    public string PortName { get; set; } = "COM1";

    public int BaudRate { get; set; } = 9600;
    public Parity Parity { get; set; } = Parity.None;
    public int DataBits { get; set; } = 8;
    public StopBits StopBits { get; set; } = StopBits.One;
    public Handshake Handshake { get; set; } = Handshake.None;
    public bool DtrEnable { get; set; }
    public bool RtsEnable { get; set; }

    /// <summary>바이트 흐름을 메시지 단위로 자르는 코덱. 기본은 받은 덩어리 그대로 전달하는 <see cref="RawCodec"/>.</summary>
    public IFrameCodec Codec { get; set; } = RawCodec.Instance;

    /// <summary>
    /// <see cref="RawCodec"/> 처럼 경계가 없는 코덱에서, 마지막 수신 후 이 시간 동안 데이터가 더 오지 않으면 한 메시지로 묶습니다.
    /// 0 이면 읽힌 덩어리를 그대로 전달합니다. 다른 코덱에서는 쓰지 않습니다.
    /// </summary>
    public TimeSpan RawIdleTimeout { get; set; } = TimeSpan.FromMilliseconds(20);

    /// <summary>한 번 읽기에 쓰는 버퍼 크기(바이트).</summary>
    public int ReceiveBufferSize { get; set; } = 4 * 1024;

    /// <summary>보낼 데이터를 쌓아두는 송신 큐 크기. 가득 차면 SendAsync 가 기다립니다.</summary>
    public int SendQueueCapacity { get; set; } = 1024;

    /// <summary>수신 메시지를 처리 워커에게 넘기는 큐 크기.</summary>
    public int ReceiveQueueCapacity { get; set; } = 4096;

    /// <summary>수신 큐를 동시에 처리하는 워커 수. 1 이면 받은 순서대로 처리합니다.</summary>
    public int WorkerCount { get; set; } = 1;

    /// <summary>포트가 사라지거나(USB 분리 등) 오류로 닫히면 자동으로 다시 엽니다.</summary>
    public bool AutoReopen { get; set; }

    /// <summary>다시 열기 시도 간격.</summary>
    public TimeSpan ReopenDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>한 번 쓰기 제한 시간. 하드웨어 흐름 제어로 막혔을 때 무한히 기다리지 않게 합니다.</summary>
    public TimeSpan WriteTimeout { get; set; } = TimeSpan.FromSeconds(3);

    internal SerialOptions Validate()
    {
        ArgumentNullException.ThrowIfNull(Codec);
        ArgumentException.ThrowIfNullOrWhiteSpace(PortName);
        ArgumentOutOfRangeException.ThrowIfLessThan(BaudRate, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(DataBits, 5);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(DataBits, 8);
        ArgumentOutOfRangeException.ThrowIfLessThan(ReceiveBufferSize, 64);
        ArgumentOutOfRangeException.ThrowIfLessThan(SendQueueCapacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(ReceiveQueueCapacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(WorkerCount, 1);
        return this;
    }

    /// <summary>"COM3 · 115200 8N1" 형식 요약.</summary>
    public override string ToString()
    {
        char p = Parity switch { Parity.Even => 'E', Parity.Odd => 'O', Parity.Mark => 'M', Parity.Space => 'S', _ => 'N' };
        string s = StopBits switch { StopBits.OnePointFive => "1.5", StopBits.Two => "2", _ => "1" };
        return $"{PortName} · {BaudRate} {DataBits}{p}{s}";
    }
}
