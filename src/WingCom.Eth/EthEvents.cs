using System.Net;

namespace WingCom.Eth;

public enum EthConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Reconnecting,
}

/// <summary>메시지 수신 이벤트. 처리 워커 스레드에서 호출되므로 UI 갱신은 Dispatcher 를 거쳐야 합니다.</summary>
public sealed class MessageReceivedEventArgs : EventArgs
{
    private readonly Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> _reply;

    internal MessageReceivedEventArgs(EthMessage message, EthSession? session, Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> reply)
    {
        Message = message;
        Session = session;
        _reply = reply;
    }

    public EthMessage Message { get; }

    /// <summary>TCP/UDS 연결에서 받은 경우 그 세션. UDP 는 null.</summary>
    public EthSession? Session { get; }

    public EndPoint? RemoteEndPoint => Message.RemoteEndPoint;

    /// <summary>보낸 쪽으로 바로 응답합니다 (TCP/UDS 는 같은 연결, UDP 는 보낸 주소).</summary>
    public ValueTask ReplyAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) => _reply(data, cancellationToken);
}

public sealed class SessionEventArgs(EthSession session, Exception? error = null) : EventArgs
{
    public EthSession Session { get; } = session;

    /// <summary>오류로 끊긴 경우 그 예외.</summary>
    public Exception? Error { get; } = error;
}

public sealed class ConnectionStateChangedEventArgs(EthConnectionState state, Exception? error = null) : EventArgs
{
    public EthConnectionState State { get; } = state;
    public Exception? Error { get; } = error;
}

public sealed class EthErrorEventArgs(Exception exception, string context) : EventArgs
{
    public Exception Exception { get; } = exception;

    /// <summary>오류가 난 위치 (예: "accept", "handler", "connect").</summary>
    public string Context { get; } = context;
}
