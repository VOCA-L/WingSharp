using System.Text;
using WingCom.Core;

namespace WingCom.Serial;

public enum SerialPortState
{
    Closed,
    Opening,
    Open,
    /// <summary>오류로 닫힌 뒤 다시 여는 중 (<see cref="SerialOptions.AutoReopen"/>).</summary>
    Reopening,
}

/// <summary>수신 메시지 한 건 (코덱이 잘라낸 프레임).</summary>
public sealed class SerialMessage(byte[] data, string portName)
{
    public byte[] Data { get; } = data;
    public string PortName { get; } = portName;
    public DateTimeOffset ReceivedAt { get; } = DateTimeOffset.Now;
    public int Length => Data.Length;

    public string GetString(Encoding? encoding = null) => (encoding ?? Encoding.UTF8).GetString(Data);

    /// <summary>"0A 1B FF" 형식의 16진 문자열.</summary>
    public string ToHex() => HexUtil.ToHex(Data);

    public override string ToString() => $"[{PortName}] {Length} bytes";
}

/// <summary>메시지 수신 이벤트. 처리 워커 스레드에서 호출되므로 UI 갱신은 Dispatcher 를 거쳐야 합니다.</summary>
public sealed class SerialMessageReceivedEventArgs : EventArgs
{
    private readonly WingSerialPort _port;

    internal SerialMessageReceivedEventArgs(SerialMessage message, WingSerialPort port)
    {
        Message = message;
        _port = port;
    }

    public SerialMessage Message { get; }

    /// <summary>같은 포트로 응답합니다.</summary>
    public ValueTask ReplyAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) => _port.SendAsync(data, cancellationToken);
}

public sealed class SerialStateChangedEventArgs(SerialPortState state, Exception? error = null) : EventArgs
{
    public SerialPortState State { get; } = state;
    public Exception? Error { get; } = error;
}

public sealed class SerialErrorEventArgs(Exception exception, string context) : EventArgs
{
    public Exception Exception { get; } = exception;

    /// <summary>오류가 난 위치 (예: "open", "read", "write", "handler").</summary>
    public string Context { get; } = context;
}
