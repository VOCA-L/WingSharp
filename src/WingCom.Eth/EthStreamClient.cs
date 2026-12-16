using System.Net;
using System.Net.Sockets;

namespace WingCom.Eth;

/// <summary>
/// 스트림 클라이언트(TCP/UDS) 공통 구현. 송신 큐, 수신 큐 + 처리 워커, 자동 재연결을 포함합니다.
/// </summary>
public abstract class EthStreamClient : IAsyncDisposable
{
    private readonly MessageDispatcher _dispatcher;
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private CancellationTokenSource _lifetime = new();
    private EthSession? _session;
    private int _reconnecting;
    private volatile bool _stopRequested = true;
    private int _state;
    private bool _disposed;

    protected EthStreamClient(EthOptions? options)
    {
        Options = (options ?? new EthOptions()).Validate();
        _dispatcher = new MessageDispatcher(Options.WorkerCount, Options.ReceiveQueueCapacity, DispatchAsync, ex => RaiseError(ex, "handler"));
    }

    public EthOptions Options { get; }

    public EthConnectionState State => (EthConnectionState)Volatile.Read(ref _state);

    public bool IsConnected => State == EthConnectionState.Connected;

    /// <summary>현재 연결. 끊긴 상태면 null.</summary>
    public EthSession? Session => _session is { IsConnected: true } s ? s : null;

    /// <summary>처리 대기 중인 수신 메시지 수.</summary>
    public int PendingMessages => _dispatcher.Pending;

    public event EventHandler<ConnectionStateChangedEventArgs>? StateChanged;

    /// <summary>메시지 수신. 처리 워커 스레드에서 호출됩니다.</summary>
    public event EventHandler<MessageReceivedEventArgs>? MessageReceived;

    public event EventHandler<EthErrorEventArgs>? Error;

    /// <summary>비동기 처리가 필요할 때 쓰는 핸들러. 이벤트 다음에 호출됩니다.</summary>
    public Func<MessageReceivedEventArgs, ValueTask>? MessageHandler { get; set; }

    /// <summary>접속할 주소.</summary>
    public abstract EndPoint RemoteEndPoint { get; }

    protected abstract Socket CreateSocket();

    /// <summary>
    /// 연결합니다. 성공하면 true.
    /// 실패했을 때 <see cref="EthOptions.AutoReconnect"/> 가 켜져 있으면 백그라운드에서 계속 재시도하고 false 를 돌려주며,
    /// 꺼져 있으면 예외를 던집니다.
    /// </summary>
    public async Task<bool> ConnectAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsConnected) return true;
        _stopRequested = false;
        if (_lifetime.IsCancellationRequested)
        {
            _lifetime.Dispose();
            _lifetime = new CancellationTokenSource();
        }
        try
        {
            await ConnectOnceAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (Options.AutoReconnect && !cancellationToken.IsCancellationRequested)
        {
            RaiseError(ex, "connect");
            StartReconnectLoop();
            return false;
        }
    }

    private async Task ConnectOnceAsync(CancellationToken cancellationToken)
    {
        await _connectLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsConnected) return;
            if (State != EthConnectionState.Reconnecting) SetState(EthConnectionState.Connecting);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
            timeout.CancelAfter(Options.ConnectTimeout);

            var socket = CreateSocket();
            try
            {
                await socket.ConnectAsync(RemoteEndPoint, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && !_lifetime.IsCancellationRequested)
            {
                socket.Dispose();
                MarkConnectFailed();
                throw new TimeoutException($"{RemoteEndPoint} 연결 시간({Options.ConnectTimeout.TotalSeconds:0.#}초)을 넘었습니다.");
            }
            catch
            {
                socket.Dispose();
                MarkConnectFailed();
                throw;
            }

            var session = new EthSession(socket, Options, OnFrameAsync, OnSessionClosed);
            _session = session;
            SetState(EthConnectionState.Connected);
            session.Start();
        }
        finally
        {
            _connectLock.Release();
        }
    }

    private void MarkConnectFailed()
    {
        // 재연결 중이면 상태를 Reconnecting 으로 유지해 이벤트가 반복되지 않게 한다.
        if (State != EthConnectionState.Reconnecting) SetState(EthConnectionState.Disconnected);
    }

    /// <summary>연결을 끊고 자동 재연결도 멈춥니다.</summary>
    public async Task DisconnectAsync()
    {
        _stopRequested = true;
        _lifetime.Cancel();
        var session = Interlocked.Exchange(ref _session, null);
        if (session is not null) await session.DisposeAsync().ConfigureAwait(false);
        SetState(EthConnectionState.Disconnected);
    }

    /// <summary>송신 큐에 넣습니다. 연결되지 않았으면 <see cref="InvalidOperationException"/>.</summary>
    public ValueTask SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        var session = Session ?? throw new InvalidOperationException("연결되어 있지 않습니다.");
        return session.SendAsync(payload, cancellationToken);
    }

    /// <summary>기다리지 않고 송신 큐에 넣습니다. 연결이 없거나 큐가 가득 찼으면 false.</summary>
    public bool TrySend(ReadOnlySpan<byte> payload) => Session?.TrySend(payload) ?? false;

    private ValueTask OnFrameAsync(EthSession session, byte[] frame, CancellationToken token)
        => _dispatcher.EnqueueAsync(new EthMessage(frame, session.RemoteEndPoint, 0), session, token);

    private void OnSessionClosed(EthSession session, Exception? error)
    {
        if (Interlocked.CompareExchange(ref _session, null, session) != session) return;
        if (error is not null) RaiseError(error, "session");
        SetState(EthConnectionState.Disconnected, error);
        if (Options.AutoReconnect && !_stopRequested) StartReconnectLoop();
    }

    private void StartReconnectLoop()
    {
        if (Interlocked.Exchange(ref _reconnecting, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var token = _lifetime.Token;
                while (!_stopRequested && !token.IsCancellationRequested && !IsConnected)
                {
                    SetState(EthConnectionState.Reconnecting);
                    try
                    {
                        await Task.Delay(Options.ReconnectDelay, token).ConfigureAwait(false);
                        await ConnectOnceAsync(token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                    catch (Exception ex) { RaiseError(ex, "reconnect"); }
                }
            }
            catch (ObjectDisposedException) { }
            finally
            {
                Volatile.Write(ref _reconnecting, 0);
                if (!IsConnected && State == EthConnectionState.Reconnecting) SetState(EthConnectionState.Disconnected);
            }
        });
    }

    private async ValueTask DispatchAsync(EthMessage message, EthSession? session)
    {
        var args = new MessageReceivedEventArgs(message, session, (data, ct) => session!.SendAsync(data, ct));
        MessageReceived?.Invoke(this, args);
        if (MessageHandler is { } handler) await handler(args).ConfigureAwait(false);
    }

    private void SetState(EthConnectionState state, Exception? error = null)
    {
        if (Interlocked.Exchange(ref _state, (int)state) == (int)state) return;
        try { StateChanged?.Invoke(this, new ConnectionStateChangedEventArgs(state, error)); }
        catch (Exception ex) { RaiseError(ex, "event"); }
    }

    private void RaiseError(Exception ex, string context)
    {
        try { Error?.Invoke(this, new EthErrorEventArgs(ex, context)); } catch { }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await DisconnectAsync().ConfigureAwait(false);
        await _dispatcher.CompleteAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        _lifetime.Dispose();
        _connectLock.Dispose();
        GC.SuppressFinalize(this);
    }
}
