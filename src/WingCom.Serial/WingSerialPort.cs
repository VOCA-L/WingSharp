using System.IO.Ports;
using System.Threading.Channels;
using WingCom.Core.Codecs;

namespace WingCom.Serial;

/// <summary>
/// 큐 기반 비동기 시리얼 포트.
/// <list type="bullet">
/// <item>읽기 루프 → 코덱으로 프레임 분리 → 수신 큐 → 처리 워커 N 개 (<see cref="SerialOptions.WorkerCount"/>)</item>
/// <item><see cref="SendAsync"/> (여러 스레드) → 송신 큐 → 쓰기 루프 → 포트</item>
/// <item>USB 분리 등으로 닫히면 <see cref="SerialOptions.AutoReopen"/> 에 따라 다시 엽니다.</item>
/// </list>
/// </summary>
/// <example><code>
/// await using var port = new WingSerialPort(new SerialOptions { PortName = "COM3", BaudRate = 115200, Codec = DelimiterCodec.CrLf });
/// port.MessageReceived += (s, e) => Console.WriteLine(e.Message.GetString());
/// await port.OpenAsync();
/// await port.SendAsync("PING"u8.ToArray());
/// </code></example>
public sealed class WingSerialPort : IAsyncDisposable
{
    private readonly Func<Stream>? _streamFactory;
    private readonly WorkQueue<SerialMessage> _dispatcher;
    private readonly SemaphoreSlim _openLock = new(1, 1);
    private CancellationTokenSource _lifetime = new();
    private Link? _link;
    private int _state;
    private int _reopening;
    private volatile bool _stopRequested = true;
    private bool _disposed;
    private long _bytesSent, _bytesReceived, _messagesSent, _messagesReceived;

    public WingSerialPort(SerialOptions options) : this(options, null) { }

    /// <param name="streamFactory">테스트·가상 포트용. 지정하면 실제 COM 포트 대신 이 스트림을 엽니다.</param>
    internal WingSerialPort(SerialOptions options, Func<Stream>? streamFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options.Validate();
        _streamFactory = streamFactory;
        _dispatcher = new WorkQueue<SerialMessage>(Options.WorkerCount, Options.ReceiveQueueCapacity, DispatchAsync, ex => RaiseError(ex, "handler"));
    }

    /// <summary>PC 에 있는 COM 포트 이름 (COM1, COM2, COM10 … 숫자 순).</summary>
    public static string[] GetPortNames() => SerialPort.GetPortNames()
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(n => n.Length).ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    /// <summary>
    /// 장비 없이 시험할 수 있는 가상 케이블. 두 포트가 서로 연결되어 한쪽에서 보낸 데이터를 다른 쪽이 받습니다.
    /// 한 번 닫으면 다시 열 수 없으므로 새로 만들어 쓰세요.
    /// </summary>
    public static (WingSerialPort A, WingSerialPort B) CreateLoopbackPair(SerialOptions? a = null, SerialOptions? b = null)
    {
        var (sa, sb) = LoopbackStream.CreatePair();
        int usedA = 0, usedB = 0;
        Stream Once(Stream s, ref int used) => Interlocked.Exchange(ref used, 1) == 0 ? s : throw new IOException("가상 케이블은 한 번만 열 수 있습니다.");
        var portA = new WingSerialPort(a ?? new SerialOptions { PortName = "LOOP-A" }, () => Once(sa, ref usedA));
        var portB = new WingSerialPort(b ?? new SerialOptions { PortName = "LOOP-B" }, () => Once(sb, ref usedB));
        return (portA, portB);
    }

    public SerialOptions Options { get; }

    public string PortName => Options.PortName;

    public SerialPortState State => (SerialPortState)Volatile.Read(ref _state);

    public bool IsOpen => State == SerialPortState.Open;

    public long BytesSent => Interlocked.Read(ref _bytesSent);
    public long BytesReceived => Interlocked.Read(ref _bytesReceived);
    public long MessagesSent => Interlocked.Read(ref _messagesSent);
    public long MessagesReceived => Interlocked.Read(ref _messagesReceived);

    /// <summary>처리 대기 중인 수신 메시지 수.</summary>
    public int PendingMessages => _dispatcher.Pending;

    /// <summary>송신 큐에 쌓여 아직 보내지 않은 프레임 수.</summary>
    public int PendingSends => _link?.SendQueue.Reader.Count ?? 0;

    public event EventHandler<SerialStateChangedEventArgs>? StateChanged;

    /// <summary>메시지 수신. 처리 워커 스레드에서 호출됩니다.</summary>
    public event EventHandler<SerialMessageReceivedEventArgs>? MessageReceived;

    public event EventHandler<SerialErrorEventArgs>? Error;

    /// <summary>비동기 처리가 필요할 때 쓰는 핸들러. 이벤트 다음에 호출됩니다.</summary>
    public Func<SerialMessageReceivedEventArgs, ValueTask>? MessageHandler { get; set; }

    // ------------------------------------------------------------------ 열기 / 닫기

    /// <summary>
    /// 포트를 엽니다. 성공하면 true.
    /// 실패했을 때 <see cref="SerialOptions.AutoReopen"/> 이 켜져 있으면 백그라운드에서 계속 시도하고 false 를,
    /// 꺼져 있으면 예외를 던집니다.
    /// </summary>
    public async Task<bool> OpenAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsOpen) return true;
        _stopRequested = false;
        if (_lifetime.IsCancellationRequested)
        {
            _lifetime.Dispose();
            _lifetime = new CancellationTokenSource();
        }
        try
        {
            await OpenOnceAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (Options.AutoReopen && !cancellationToken.IsCancellationRequested)
        {
            RaiseError(ex, "open");
            StartReopenLoop();
            return false;
        }
    }

    private async Task OpenOnceAsync(CancellationToken cancellationToken)
    {
        await _openLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsOpen) return;
            if (State != SerialPortState.Reopening) SetState(SerialPortState.Opening);
            Stream stream;
            IDisposable? owner = null;
            try
            {
                if (_streamFactory is not null)
                {
                    stream = _streamFactory();
                }
                else
                {
                    var o = Options;
                    var port = new SerialPort(o.PortName, o.BaudRate, o.Parity, o.DataBits, o.StopBits)
                    {
                        Handshake = o.Handshake,
                        DtrEnable = o.DtrEnable,
                        RtsEnable = o.RtsEnable,
                        ReadTimeout = SerialPort.InfiniteTimeout,
                        WriteTimeout = o.WriteTimeout <= TimeSpan.Zero ? SerialPort.InfiniteTimeout : (int)o.WriteTimeout.TotalMilliseconds,
                        ReadBufferSize = Math.Max(4096, o.ReceiveBufferSize),
                    };
                    try { await Task.Run(port.Open, cancellationToken).ConfigureAwait(false); }
                    catch { port.Dispose(); throw; }
                    owner = port;
                    stream = port.BaseStream;
                }
            }
            catch
            {
                if (State != SerialPortState.Reopening) SetState(SerialPortState.Closed);
                throw;
            }

            var link = new Link(this, stream, owner);
            _link = link;
            SetState(SerialPortState.Open);
            link.Start();
        }
        finally
        {
            _openLock.Release();
        }
    }

    /// <summary>포트를 닫고 자동 다시 열기도 멈춥니다. 송신 큐에 남은 데이터는 버려집니다.</summary>
    public async Task CloseAsync()
    {
        _stopRequested = true;
        _lifetime.Cancel();
        var link = Interlocked.Exchange(ref _link, null);
        if (link is not null) await link.DisposeAsync().ConfigureAwait(false);
        SetState(SerialPortState.Closed);
    }

    private void OnLinkClosed(Link link, Exception? error)
    {
        if (Interlocked.CompareExchange(ref _link, null, link) != link) return;
        if (error is not null) RaiseError(error, "port");
        SetState(SerialPortState.Closed, error);
        if (Options.AutoReopen && !_stopRequested) StartReopenLoop();
    }

    private void StartReopenLoop()
    {
        if (Interlocked.Exchange(ref _reopening, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var token = _lifetime.Token;
                while (!_stopRequested && !token.IsCancellationRequested && !IsOpen)
                {
                    SetState(SerialPortState.Reopening);
                    try
                    {
                        await Task.Delay(Options.ReopenDelay, token).ConfigureAwait(false);
                        await OpenOnceAsync(token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                    catch (Exception ex) { RaiseError(ex, "reopen"); }
                }
            }
            catch (ObjectDisposedException) { }
            finally
            {
                Volatile.Write(ref _reopening, 0);
                if (!IsOpen && State == SerialPortState.Reopening) SetState(SerialPortState.Closed);
            }
        });
    }

    // ------------------------------------------------------------------ 송신

    /// <summary>페이로드를 코덱으로 프레임화해 송신 큐에 넣습니다. 열려 있지 않으면 <see cref="InvalidOperationException"/>.</summary>
    public ValueTask SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        var link = _link is { IsAlive: true } l ? l : throw new InvalidOperationException($"{PortName} 이(가) 열려 있지 않습니다.");
        return link.SendQueue.Writer.WriteAsync(Options.Codec.Encode(payload.Span), cancellationToken);
    }

    /// <summary>기다리지 않고 송신 큐에 넣습니다. 닫혀 있거나 큐가 가득 찼으면 false.</summary>
    public bool TrySend(ReadOnlySpan<byte> payload)
        => _link is { IsAlive: true } link && link.SendQueue.Writer.TryWrite(Options.Codec.Encode(payload));

    // ------------------------------------------------------------------ 수신 처리

    private async ValueTask DispatchAsync(SerialMessage message)
    {
        var args = new SerialMessageReceivedEventArgs(message, this);
        MessageReceived?.Invoke(this, args);
        if (MessageHandler is { } handler) await handler(args).ConfigureAwait(false);
    }

    private void SetState(SerialPortState state, Exception? error = null)
    {
        if (Interlocked.Exchange(ref _state, (int)state) == (int)state) return;
        try { StateChanged?.Invoke(this, new SerialStateChangedEventArgs(state, error)); }
        catch (Exception ex) { RaiseError(ex, "event"); }
    }

    private void RaiseError(Exception ex, string context)
    {
        try { Error?.Invoke(this, new SerialErrorEventArgs(ex, context)); } catch { }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await CloseAsync().ConfigureAwait(false);
        await _dispatcher.CompleteAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        _lifetime.Dispose();
        _openLock.Dispose();
    }

    public override string ToString() => Options.ToString();

    // ------------------------------------------------------------------ 열린 포트 하나

    /// <summary>열린 포트 하나에 대한 읽기·프레임·쓰기 루프. 닫히면 버리고, 다시 열면 새로 만든다.</summary>
    private sealed class Link : IAsyncDisposable
    {
        private readonly WingSerialPort _owner;
        private readonly Stream _stream;
        private readonly IDisposable? _resource;
        private readonly CancellationTokenSource _cts = new();
        private readonly Channel<byte[]> _chunks = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        private Task _readTask = Task.CompletedTask, _frameTask = Task.CompletedTask, _writeTask = Task.CompletedTask;
        private int _closed;

        public Link(WingSerialPort owner, Stream stream, IDisposable? resource)
        {
            _owner = owner;
            _stream = stream;
            _resource = resource;
            SendQueue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(owner.Options.SendQueueCapacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
            });
        }

        public Channel<byte[]> SendQueue { get; }

        public bool IsAlive => Volatile.Read(ref _closed) == 0;

        public void Start()
        {
            _readTask = Task.Run(ReadLoopAsync);
            _frameTask = Task.Run(FrameLoopAsync);
            _writeTask = Task.Run(WriteLoopAsync);
        }

        // 포트에서 읽은 덩어리를 그대로 _chunks 에 넣는다. (시리얼 읽기는 취소가 잘 안 돼서 자르기는 다른 루프가 한다)
        private async Task ReadLoopAsync()
        {
            var token = _cts.Token;
            var buffer = new byte[_owner.Options.ReceiveBufferSize];
            Exception? error = null;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    int read = await _stream.ReadAsync(buffer, token).ConfigureAwait(false);
                    if (read == 0) { error = new IOException("포트가 닫혔습니다."); break; }
                    Interlocked.Add(ref _owner._bytesReceived, read);
                    _chunks.Writer.TryWrite(buffer.AsSpan(0, read).ToArray());
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (ObjectDisposedException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (!token.IsCancellationRequested) { error = ex; }
            catch { }
            finally
            {
                _chunks.Writer.TryComplete();
                Close(error);
            }
        }

        private async Task FrameLoopAsync()
        {
            var token = _cts.Token;
            var options = _owner.Options;
            var codec = options.Codec;
            bool rawIdle = codec is RawCodec && options.RawIdleTimeout > TimeSpan.Zero;
            var buffer = new byte[Math.Max(256, options.ReceiveBufferSize)];
            int count = 0;
            try
            {
                while (await _chunks.Reader.WaitToReadAsync(token).ConfigureAwait(false))
                {
                    while (_chunks.Reader.TryRead(out var chunk)) Append(ref buffer, ref count, chunk);

                    if (rawIdle)
                    {
                        // 조용해질 때까지 모은 뒤 한 메시지로 넘긴다.
                        while (true)
                        {
                            using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
                            idle.CancelAfter(options.RawIdleTimeout);
                            try
                            {
                                if (!await _chunks.Reader.WaitToReadAsync(idle.Token).ConfigureAwait(false)) break;
                                while (_chunks.Reader.TryRead(out var more)) Append(ref buffer, ref count, more);
                            }
                            catch (OperationCanceledException) when (!token.IsCancellationRequested) { break; }
                        }
                        if (count > 0) await EmitAsync(buffer.AsSpan(0, count).ToArray(), token).ConfigureAwait(false);
                        count = 0;
                        continue;
                    }

                    int offset = 0;
                    while (offset < count)
                    {
                        var span = buffer.AsSpan(offset, count - offset);
                        bool found = codec.TryDecode(span, out int start, out int length, out int consumed);
                        if (consumed < 0 || consumed > span.Length) throw new InvalidOperationException("코덱이 잘못된 consumed 값을 돌려주었습니다.");
                        if (!found)
                        {
                            offset += consumed;
                            if (consumed == 0) break;
                            continue;
                        }
                        if (consumed == 0) throw new InvalidOperationException("코덱이 프레임을 찾았지만 consumed 가 0 입니다.");
                        var frame = span.Slice(start, length).ToArray();
                        offset += consumed;
                        await EmitAsync(frame, token).ConfigureAwait(false);
                    }
                    if (offset > 0)
                    {
                        Buffer.BlockCopy(buffer, offset, buffer, 0, count - offset);
                        count -= offset;
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) { Close(ex); }
        }

        private static void Append(ref byte[] buffer, ref int count, byte[] chunk)
        {
            if (count + chunk.Length > buffer.Length)
                Array.Resize(ref buffer, Math.Max(buffer.Length * 2, count + chunk.Length));
            Buffer.BlockCopy(chunk, 0, buffer, count, chunk.Length);
            count += chunk.Length;
        }

        private ValueTask EmitAsync(byte[] frame, CancellationToken token)
        {
            Interlocked.Increment(ref _owner._messagesReceived);
            return _owner._dispatcher.EnqueueAsync(new SerialMessage(frame, _owner.PortName), token);
        }

        private async Task WriteLoopAsync()
        {
            var token = _cts.Token;
            Exception? error = null;
            try
            {
                await foreach (var frame in SendQueue.Reader.ReadAllAsync(token).ConfigureAwait(false))
                {
                    await _stream.WriteAsync(frame, token).ConfigureAwait(false);
                    await _stream.FlushAsync(token).ConfigureAwait(false);
                    Interlocked.Add(ref _owner._bytesSent, frame.Length);
                    Interlocked.Increment(ref _owner._messagesSent);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (ObjectDisposedException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (!token.IsCancellationRequested) { error = ex; }
            catch { }
            finally
            {
                Close(error);
            }
        }

        private void Close(Exception? error)
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return;
            SendQueue.Writer.TryComplete();
            try { _cts.Cancel(); } catch (ObjectDisposedException) { }
            try { _stream.Dispose(); } catch { }
            try { _resource?.Dispose(); } catch { }
            try { _owner.OnLinkClosed(this, error); } catch { }
        }

        public async ValueTask DisposeAsync()
        {
            Close(null);
            try { await Task.WhenAll(_readTask, _frameTask, _writeTask).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); } catch { }
            _cts.Dispose();
        }
    }
}
