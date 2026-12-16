using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace WingCom.Eth;

/// <summary>
/// 스트림 서버(TCP/UDS) 공통 구현.
/// <para>구조: Accept 루프 1개 → 연결마다 수신/송신 루프 → 모든 연결이 공유하는 수신 큐 → 처리 워커 N개.</para>
/// </summary>
public abstract class EthStreamServer : IAsyncDisposable
{
    private readonly ConcurrentDictionary<long, EthSession> _sessions = new();
    private readonly object _gate = new();
    private Socket? _listener;
    private CancellationTokenSource? _cts;
    private Task _acceptTask = Task.CompletedTask;
    private MessageDispatcher? _dispatcher;

    protected EthStreamServer(EthOptions? options)
    {
        Options = (options ?? new EthOptions()).Validate();
    }

    public EthOptions Options { get; }

    public bool IsRunning { get; private set; }

    /// <summary>실제로 바인딩된 주소 (포트 0 으로 열었을 때 배정된 포트 확인용).</summary>
    public EndPoint? LocalEndPoint { get; private set; }

    public IReadOnlyList<EthSession> Sessions => _sessions.Values.ToArray();

    public int SessionCount => _sessions.Count;

    /// <summary>처리 대기 중인 수신 메시지 수.</summary>
    public int PendingMessages => _dispatcher?.Pending ?? 0;

    public event EventHandler<SessionEventArgs>? ClientConnected;
    public event EventHandler<SessionEventArgs>? ClientDisconnected;

    /// <summary>메시지 수신. 처리 워커 스레드에서 호출됩니다.</summary>
    public event EventHandler<MessageReceivedEventArgs>? MessageReceived;

    public event EventHandler<EthErrorEventArgs>? Error;

    /// <summary>비동기 처리가 필요할 때 쓰는 핸들러. 이벤트 다음에 호출되며, 워커는 이 작업이 끝날 때까지 기다립니다.</summary>
    public Func<MessageReceivedEventArgs, ValueTask>? MessageHandler { get; set; }

    /// <summary>바인딩하고 Listen 상태가 된 소켓을 만듭니다.</summary>
    protected abstract Socket CreateListener();

    /// <summary>Accept 된 소켓에 옵션을 적용합니다.</summary>
    protected virtual void ConfigureAccepted(Socket socket) { }

    /// <summary>서버가 멈춘 뒤 정리 작업 (예: UDS 파일 삭제).</summary>
    protected virtual void OnStopped() { }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (IsRunning) throw new InvalidOperationException("이미 실행 중입니다.");
            cancellationToken.ThrowIfCancellationRequested();
            _listener = CreateListener();
            LocalEndPoint = _listener.LocalEndPoint;
            _cts = new CancellationTokenSource();
            _dispatcher = new MessageDispatcher(Options.WorkerCount, Options.ReceiveQueueCapacity, DispatchAsync, ex => RaiseError(ex, "handler"));
            IsRunning = true;
            _acceptTask = Task.Run(() => AcceptLoopAsync(_listener, _cts.Token));
        }
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        Socket? listener;
        CancellationTokenSource? cts;
        MessageDispatcher? dispatcher;
        lock (_gate)
        {
            if (!IsRunning) return;
            IsRunning = false;
            (listener, cts, dispatcher) = (_listener, _cts, _dispatcher);
            _listener = null;
        }

        cts?.Cancel();
        listener?.Dispose();
        try { await _acceptTask.ConfigureAwait(false); } catch { }

        var sessions = _sessions.Values.ToArray();
        await Task.WhenAll(sessions.Select(s => s.DisposeAsync().AsTask())).ConfigureAwait(false);
        _sessions.Clear();

        if (dispatcher is not null) await dispatcher.CompleteAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        cts?.Dispose();
        OnStopped();
    }

    /// <summary>특정 세션으로 보냅니다.</summary>
    public ValueTask SendAsync(long sessionId, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        if (!_sessions.TryGetValue(sessionId, out var session))
            throw new KeyNotFoundException($"세션 #{sessionId} 이 없습니다.");
        return session.SendAsync(payload, cancellationToken);
    }

    /// <summary>접속한 모든 세션으로 보냅니다. 끊어지는 중인 세션은 건너뜁니다.</summary>
    public async Task BroadcastAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        foreach (var session in _sessions.Values)
        {
            if (!session.IsConnected) continue;
            try { await session.SendAsync(payload, cancellationToken).ConfigureAwait(false); }
            catch (InvalidOperationException) { }
        }
    }

    public bool TryGetSession(long sessionId, out EthSession session)
        => _sessions.TryGetValue(sessionId, out session!);

    private async Task AcceptLoopAsync(Socket listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            Socket socket;
            try
            {
                socket = await listener.AcceptAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException ex) when (token.IsCancellationRequested || ex.SocketErrorCode == SocketError.OperationAborted) { break; }
            catch (Exception ex)
            {
                RaiseError(ex, "accept");
                continue;
            }

            if (Options.MaxConnections > 0 && _sessions.Count >= Options.MaxConnections)
            {
                socket.Dispose();
                RaiseError(new InvalidOperationException($"최대 접속 수 {Options.MaxConnections} 를 넘어 연결을 거절했습니다."), "accept");
                continue;
            }

            try
            {
                ConfigureAccepted(socket);
                var session = new EthSession(socket, Options, OnFrameAsync, OnSessionClosed);
                _sessions[session.Id] = session;
                ClientConnected?.Invoke(this, new SessionEventArgs(session));
                session.Start();
            }
            catch (Exception ex)
            {
                socket.Dispose();
                RaiseError(ex, "accept");
            }
        }
    }

    private ValueTask OnFrameAsync(EthSession session, byte[] frame, CancellationToken token)
    {
        var dispatcher = _dispatcher;
        if (dispatcher is null) return ValueTask.CompletedTask;
        return dispatcher.EnqueueAsync(new EthMessage(frame, session.RemoteEndPoint, session.Id), session, token);
    }

    private void OnSessionClosed(EthSession session, Exception? error)
    {
        if (!_sessions.TryRemove(session.Id, out _)) return;
        if (error is not null) RaiseError(error, $"session #{session.Id}");
        try { ClientDisconnected?.Invoke(this, new SessionEventArgs(session, error)); }
        catch (Exception ex) { RaiseError(ex, "event"); }
    }

    private async ValueTask DispatchAsync(EthMessage message, EthSession? session)
    {
        var args = new MessageReceivedEventArgs(message, session, (data, ct) => session!.SendAsync(data, ct));
        MessageReceived?.Invoke(this, args);
        if (MessageHandler is { } handler) await handler(args).ConfigureAwait(false);
    }

    private void RaiseError(Exception ex, string context)
    {
        try { Error?.Invoke(this, new EthErrorEventArgs(ex, context)); } catch { }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}
