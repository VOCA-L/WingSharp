using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;

namespace WingCom.Eth;

/// <summary>
/// UDP 공통 구현. 데이터그램 하나가 메시지 하나입니다 (코덱 미사용).
/// <para>구조: 수신 루프 1개 → 수신 큐 → 처리 워커 N개, 송신은 송신 큐 → 송신 루프 1개.</para>
/// </summary>
public abstract class EthUdpEndpoint : IAsyncDisposable
{
    private const int MaxDatagram = 65_507;
    private readonly object _gate = new();
    private Socket? _socket;
    private CancellationTokenSource? _cts;
    private Channel<(byte[] Data, EndPoint Target)>? _sendQueue;
    private MessageDispatcher? _dispatcher;
    private Task _receiveTask = Task.CompletedTask;
    private Task _sendTask = Task.CompletedTask;
    private long _bytesSent, _bytesReceived, _messagesSent, _messagesReceived;

    protected EthUdpEndpoint(EthOptions? options)
    {
        Options = (options ?? new EthOptions()).Validate();
    }

    public EthOptions Options { get; }

    public bool IsRunning { get; private set; }

    /// <summary>실제로 바인딩된 주소.</summary>
    public EndPoint? LocalEndPoint { get; private set; }

    public long BytesSent => Interlocked.Read(ref _bytesSent);
    public long BytesReceived => Interlocked.Read(ref _bytesReceived);
    public long MessagesSent => Interlocked.Read(ref _messagesSent);
    public long MessagesReceived => Interlocked.Read(ref _messagesReceived);

    public int PendingMessages => _dispatcher?.Pending ?? 0;

    /// <summary>데이터그램 수신. 처리 워커 스레드에서 호출됩니다.</summary>
    public event EventHandler<MessageReceivedEventArgs>? MessageReceived;

    public event EventHandler<EthErrorEventArgs>? Error;

    public Func<MessageReceivedEventArgs, ValueTask>? MessageHandler { get; set; }

    /// <summary>바인딩할 로컬 주소.</summary>
    protected abstract IPEndPoint GetBindEndPoint();

    protected virtual Task OnStartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await OnStartingAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            if (IsRunning) throw new InvalidOperationException("이미 실행 중입니다.");
            var bind = GetBindEndPoint();
            var socket = new Socket(bind.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                if (bind.Address.Equals(IPAddress.IPv6Any)) socket.DualMode = true;
                socket.EnableBroadcast = Options.EnableBroadcast;
                if (OperatingSystem.IsWindows())
                {
                    // 상대 포트가 닫혀 있을 때 ICMP 때문에 수신이 ConnectionReset 으로 깨지는 Windows 동작을 끈다.
                    const int SIO_UDP_CONNRESET = unchecked((int)0x9800000C);
                    socket.IOControl(SIO_UDP_CONNRESET, [0, 0, 0, 0], null);
                }
                socket.Bind(bind);
            }
            catch
            {
                socket.Dispose();
                throw;
            }

            _socket = socket;
            LocalEndPoint = socket.LocalEndPoint;
            _cts = new CancellationTokenSource();
            _sendQueue = Channel.CreateBounded<(byte[], EndPoint)>(new BoundedChannelOptions(Options.SendQueueCapacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
            });
            _dispatcher = new MessageDispatcher(Options.WorkerCount, Options.ReceiveQueueCapacity, DispatchAsync, ex => RaiseError(ex, "handler"));
            IsRunning = true;
            var token = _cts.Token;
            _receiveTask = Task.Run(() => ReceiveLoopAsync(socket, _dispatcher, token));
            _sendTask = Task.Run(() => SendLoopAsync(socket, _sendQueue.Reader, token));
        }
    }

    public async Task StopAsync()
    {
        Socket? socket;
        CancellationTokenSource? cts;
        MessageDispatcher? dispatcher;
        lock (_gate)
        {
            if (!IsRunning) return;
            IsRunning = false;
            (socket, cts, dispatcher) = (_socket, _cts, _dispatcher);
            _sendQueue?.Writer.TryComplete();
            _socket = null;
        }
        cts?.Cancel();
        socket?.Dispose();
        try { await Task.WhenAll(_receiveTask, _sendTask).ConfigureAwait(false); } catch { }
        if (dispatcher is not null) await dispatcher.CompleteAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        cts?.Dispose();
    }

    /// <summary>지정한 주소로 데이터그램을 보냅니다 (송신 큐 경유).</summary>
    public ValueTask SendToAsync(ReadOnlyMemory<byte> data, EndPoint target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (data.Length > MaxDatagram) throw new ArgumentException($"UDP 데이터그램은 {MaxDatagram} 바이트를 넘을 수 없습니다.", nameof(data));
        var queue = _sendQueue;
        if (!IsRunning || queue is null) throw new InvalidOperationException("시작되지 않았습니다.");
        return queue.Writer.WriteAsync((data.ToArray(), target), cancellationToken);
    }

    private async Task ReceiveLoopAsync(Socket socket, MessageDispatcher dispatcher, CancellationToken token)
    {
        var buffer = new byte[MaxDatagram];
        EndPoint any = socket.AddressFamily == AddressFamily.InterNetworkV6
            ? new IPEndPoint(IPAddress.IPv6Any, 0)
            : new IPEndPoint(IPAddress.Any, 0);
        while (!token.IsCancellationRequested)
        {
            try
            {
                var result = await socket.ReceiveFromAsync(buffer, SocketFlags.None, any, token).ConfigureAwait(false);
                Interlocked.Add(ref _bytesReceived, result.ReceivedBytes);
                Interlocked.Increment(ref _messagesReceived);
                var message = new EthMessage(buffer.AsSpan(0, result.ReceivedBytes).ToArray(), result.RemoteEndPoint, 0);
                await dispatcher.EnqueueAsync(message, null, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.ConnectionReset or SocketError.MessageSize)
            {
                // 일시적인 오류는 건너뛰고 계속 받는다.
            }
            catch (SocketException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                RaiseError(ex, "receive");
                await Task.Delay(100, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private async Task SendLoopAsync(Socket socket, ChannelReader<(byte[] Data, EndPoint Target)> reader, CancellationToken token)
    {
        try
        {
            await foreach (var (data, target) in reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                try
                {
                    await socket.SendToAsync(data, SocketFlags.None, target, token).ConfigureAwait(false);
                    Interlocked.Add(ref _bytesSent, data.Length);
                    Interlocked.Increment(ref _messagesSent);
                }
                catch (SocketException ex) when (!token.IsCancellationRequested)
                {
                    RaiseError(ex, $"send to {target}");
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    private async ValueTask DispatchAsync(EthMessage message, EthSession? _)
    {
        var remote = message.RemoteEndPoint!;
        var args = new MessageReceivedEventArgs(message, null, (data, ct) => SendToAsync(data, remote, ct));
        MessageReceived?.Invoke(this, args);
        if (MessageHandler is { } handler) await handler(args).ConfigureAwait(false);
    }

    protected void RaiseError(Exception ex, string context)
    {
        try { Error?.Invoke(this, new EthErrorEventArgs(ex, context)); } catch { }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}
