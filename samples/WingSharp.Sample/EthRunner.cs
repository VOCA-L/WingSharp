using System.Net;
using WingCom.Eth;

namespace WingSharp.Sample;

/// <summary>
/// 샘플 화면에서 6가지 조합(TCP/UDP/UDS × 서버/클라이언트)을 같은 방식으로 다루기 위한 얇은 래퍼.
/// 라이브러리를 실제로 어떻게 쓰는지 보여주는 예제 코드이기도 합니다.
/// </summary>
public sealed class EthRunner : IAsyncDisposable
{
    private readonly WingTcpServer? _tcpServer;
    private readonly WingUdsServer? _udsServer;
    private readonly EthStreamClient? _streamClient;
    private readonly WingUdpServer? _udpServer;
    private readonly WingUdpClient? _udpClient;
    private readonly bool _echo;

    public event Action<LogKind, string, byte[]?, string>? Log;
    public event Action? SessionsChanged;

    public long Received, Sent;

    public EthRunner(string protocol, bool server, string host, int port, string udsPath, EthOptions options, bool echo)
    {
        _echo = echo;
        switch (protocol, server)
        {
            case ("TCP", true):
                _tcpServer = new WingTcpServer(IPAddress.Parse(host), port, options);
                Hook(_tcpServer);
                break;
            case ("UDS", true):
                _udsServer = new WingUdsServer(udsPath, options);
                Hook(_udsServer);
                break;
            case ("TCP", false):
                _streamClient = new WingTcpClient(host, port, options);
                break;
            case ("UDS", false):
                _streamClient = new WingUdsClient(udsPath, options);
                break;
            case ("UDP", true):
                _udpServer = new WingUdpServer(IPAddress.Parse(host), port, options);
                _udpServer.MessageHandler = OnMessageAsync;
                _udpServer.Error += (_, e) => OnError(e);
                break;
            default:
                _udpClient = new WingUdpClient(host, port, 0, options);
                _udpClient.MessageHandler = OnMessageAsync;
                _udpClient.Error += (_, e) => OnError(e);
                break;
        }

        if (_streamClient is not null)
        {
            _streamClient.MessageHandler = OnMessageAsync;
            _streamClient.Error += (_, e) => OnError(e);
            _streamClient.StateChanged += (_, e) =>
                Log?.Invoke(e.Error is null ? LogKind.Sys : LogKind.Err, Describe(), null, $"상태: {e.State}{(e.Error is null ? "" : " - " + e.Error.Message)}");
        }
    }

    public bool IsServer => _tcpServer is not null || _udsServer is not null || _udpServer is not null;

    public string Status => _streamClient?.State.ToString() ?? (IsRunning ? "실행 중" : "중지");

    public bool IsRunning => (_tcpServer?.IsRunning ?? false) || (_udsServer?.IsRunning ?? false)
                          || (_udpServer?.IsRunning ?? false) || (_udpClient?.IsRunning ?? false)
                          || (_streamClient?.State is EthConnectionState.Connected or EthConnectionState.Reconnecting or EthConnectionState.Connecting);

    public int Pending => _tcpServer?.PendingMessages ?? _udsServer?.PendingMessages ?? _streamClient?.PendingMessages
                          ?? _udpServer?.PendingMessages ?? _udpClient?.PendingMessages ?? 0;

    public IEnumerable<string> Sessions =>
        (_tcpServer?.Sessions ?? _udsServer?.Sessions ?? [])
            .OrderBy(s => s.Id)
            .Select(s => $"#{s.Id}  {(s.RemoteEndPoint?.ToString() is { Length: > 0 } ep ? ep : "(local)")}");

    public int SessionCount => _tcpServer?.SessionCount ?? _udsServer?.SessionCount ?? (_streamClient?.IsConnected == true ? 1 : 0);

    public string Describe() => _tcpServer is not null ? $"TCP 서버 :{_tcpServer.BoundPort}"
        : _udsServer is not null ? $"UDS 서버 {_udsServer.Path}"
        : _udpServer is not null ? $"UDP 서버 :{_udpServer.BoundPort}"
        : _udpClient is not null ? $"UDP → {_udpClient.Host}:{_udpClient.Port}"
        : $"{(_streamClient is WingUdsClient ? "UDS" : "TCP")} → {_streamClient!.RemoteEndPoint}";

    private void Hook(EthStreamServer server)
    {
        server.MessageHandler = OnMessageAsync;
        server.Error += (_, e) => OnError(e);
        server.ClientConnected += (_, e) => { Log?.Invoke(LogKind.Sys, e.Session.ToString(), null, "접속"); SessionsChanged?.Invoke(); };
        server.ClientDisconnected += (_, e) => { Log?.Invoke(LogKind.Sys, e.Session.ToString(), null, "접속 종료"); SessionsChanged?.Invoke(); };
    }

    // 처리 워커(스레드풀)에서 실행된다. UI 는 MainWindow 가 큐에 모았다가 한꺼번에 갱신한다.
    private async ValueTask OnMessageAsync(MessageReceivedEventArgs e)
    {
        Interlocked.Increment(ref Received);
        var peer = e.Session?.ToString() ?? e.RemoteEndPoint?.ToString() ?? "";
        Log?.Invoke(LogKind.Rx, peer, e.Message.Data, "");
        if (_echo && IsServer)
        {
            await e.ReplyAsync(e.Message.Data);
            Interlocked.Increment(ref Sent);
            Log?.Invoke(LogKind.Tx, peer, e.Message.Data, "");
        }
    }

    private void OnError(EthErrorEventArgs e) => Log?.Invoke(LogKind.Err, e.Context, null, e.Exception.Message);

    public async Task StartAsync()
    {
        if (_tcpServer is not null) await _tcpServer.StartAsync();
        else if (_udsServer is not null) await _udsServer.StartAsync();
        else if (_udpServer is not null) await _udpServer.StartAsync();
        else if (_udpClient is not null) await _udpClient.StartAsync();
        else if (_streamClient is not null)
        {
            if (!await _streamClient.ConnectAsync())
                Log?.Invoke(LogKind.Sys, Describe(), null, "연결 실패, 백그라운드에서 재시도 중");
        }
        Log?.Invoke(LogKind.Sys, Describe(), null, IsServer ? "서버 시작" : "시작");
    }

    /// <summary>서버는 전체 세션(UDP 는 마지막 상대)에게, 클라이언트는 상대에게 보냅니다.</summary>
    public async Task SendAsync(byte[] data)
    {
        if (_tcpServer is not null) await _tcpServer.BroadcastAsync(data);
        else if (_udsServer is not null) await _udsServer.BroadcastAsync(data);
        else if (_streamClient is not null) await _streamClient.SendAsync(data);
        else if (_udpClient is not null) await _udpClient.SendAsync(data);
        else if (_udpServer is not null)
        {
            Log?.Invoke(LogKind.Sys, Describe(), null, "UDP 서버는 받은 메시지에 응답하는 방식으로 보냅니다 (에코 사용).");
            return;
        }
        Interlocked.Increment(ref Sent);
        Log?.Invoke(LogKind.Tx, Describe(), data, "");
    }

    public async ValueTask DisposeAsync()
    {
        if (_tcpServer is not null) await _tcpServer.DisposeAsync();
        if (_udsServer is not null) await _udsServer.DisposeAsync();
        if (_streamClient is not null) await _streamClient.DisposeAsync();
        if (_udpServer is not null) await _udpServer.DisposeAsync();
        if (_udpClient is not null) await _udpClient.DisposeAsync();
    }
}
