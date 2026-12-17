using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using WingCom.Core.Codecs;

namespace WingCom.Eth;

/// <summary>
/// 연결된 스트림 소켓(TCP 또는 UDS) 하나.
/// 수신 루프와 송신 루프가 각각 독립된 비동기 작업으로 돌고, 보낼 데이터는 송신 큐를 거칩니다.
/// 그래서 여러 스레드에서 동시에 SendAsync 를 불러도 프레임이 섞이지 않습니다.
/// </summary>
public sealed class EthSession : IAsyncDisposable
{
    private static long s_nextId;

    private readonly Socket _socket;
    private readonly IFrameCodec _codec;
    private readonly int _receiveBufferSize;
    private readonly Channel<byte[]> _sendQueue;
    private readonly CancellationTokenSource _cts = new();
    private readonly Func<EthSession, byte[], CancellationToken, ValueTask> _onFrame;
    private readonly Action<EthSession, Exception?> _onClosed;
    private Task _receiveTask = Task.CompletedTask;
    private Task _sendTask = Task.CompletedTask;
    private int _closed;
    private long _bytesSent, _bytesReceived, _messagesSent, _messagesReceived;

    internal EthSession(Socket socket, EthOptions options, Func<EthSession, byte[], CancellationToken, ValueTask> onFrame, Action<EthSession, Exception?> onClosed)
    {
        _socket = socket;
        _codec = options.Codec;
        _receiveBufferSize = options.ReceiveBufferSize;
        _onFrame = onFrame;
        _onClosed = onClosed;
        _sendQueue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(options.SendQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
        });
        Id = Interlocked.Increment(ref s_nextId);
        RemoteEndPoint = SafeEndPoint(() => socket.RemoteEndPoint);
        LocalEndPoint = SafeEndPoint(() => socket.LocalEndPoint);
        ConnectedAt = DateTimeOffset.Now;
    }

    /// <summary>프로세스 안에서 고유한 세션 번호.</summary>
    public long Id { get; }

    public EndPoint? RemoteEndPoint { get; }
    public EndPoint? LocalEndPoint { get; }
    public DateTimeOffset ConnectedAt { get; }
    public bool IsConnected => Volatile.Read(ref _closed) == 0;

    public long BytesSent => Interlocked.Read(ref _bytesSent);
    public long BytesReceived => Interlocked.Read(ref _bytesReceived);
    public long MessagesSent => Interlocked.Read(ref _messagesSent);
    public long MessagesReceived => Interlocked.Read(ref _messagesReceived);

    /// <summary>송신 큐에 쌓여 아직 보내지 않은 프레임 수.</summary>
    public int PendingSends => _sendQueue.Reader.Count;

    /// <summary>사용자가 세션에 붙여 둘 임의 데이터 (예: 장비 ID).</summary>
    public object? Tag { get; set; }

    internal void Start()
    {
        _receiveTask = Task.Run(ReceiveLoopAsync);
        _sendTask = Task.Run(SendLoopAsync);
    }

    /// <summary>페이로드를 코덱으로 프레임화해 송신 큐에 넣습니다. 큐가 가득 차면 자리가 날 때까지 기다립니다.</summary>
    public ValueTask SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        if (!IsConnected) throw new InvalidOperationException("연결이 끊긴 세션입니다.");
        return _sendQueue.Writer.WriteAsync(_codec.Encode(payload.Span), cancellationToken);
    }

    /// <summary>기다리지 않고 송신 큐에 넣습니다. 큐가 가득 찼거나 끊겼으면 false.</summary>
    public bool TrySend(ReadOnlySpan<byte> payload)
        => IsConnected && _sendQueue.Writer.TryWrite(_codec.Encode(payload));

    private async Task ReceiveLoopAsync()
    {
        var token = _cts.Token;
        var buffer = new byte[_receiveBufferSize];
        int count = 0;
        Exception? error = null;
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (count == buffer.Length)
                    Array.Resize(ref buffer, buffer.Length * 2); // 큰 프레임 수용. 상한은 코덱이 검사한다.

                int read = await _socket.ReceiveAsync(buffer.AsMemory(count), SocketFlags.None, token).ConfigureAwait(false);
                if (read == 0) break; // 상대가 정상 종료
                count += read;
                Interlocked.Add(ref _bytesReceived, read);

                int offset = 0;
                while (TryNextFrame(buffer, ref offset, count, out var frame))
                {
                    Interlocked.Increment(ref _messagesReceived);
                    await _onFrame(this, frame, token).ConfigureAwait(false);
                }
                if (offset > 0)
                {
                    Buffer.BlockCopy(buffer, offset, buffer, 0, count - offset);
                    count -= offset;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (ObjectDisposedException) { }
        catch (SocketException ex) when (IsNormalDisconnect(ex)) { }
        catch (Exception ex) { error = ex; }
        finally
        {
            Close(error);
        }
    }

    private bool TryNextFrame(byte[] buffer, ref int offset, int count, out byte[] frame)
    {
        while (offset < count)
        {
            var span = buffer.AsSpan(offset, count - offset);
            bool found = _codec.TryDecode(span, out int start, out int length, out int consumed);
            if (consumed < 0 || consumed > span.Length) throw new InvalidOperationException("코덱이 잘못된 consumed 값을 돌려주었습니다.");
            if (found)
            {
                if (consumed == 0) throw new InvalidOperationException("코덱이 프레임을 찾았지만 consumed 가 0 입니다.");
                frame = span.Slice(start, length).ToArray();
                offset += consumed;
                return true;
            }
            offset += consumed;
            if (consumed == 0) break;
        }
        frame = [];
        return false;
    }

    private async Task SendLoopAsync()
    {
        var token = _cts.Token;
        Exception? error = null;
        try
        {
            await foreach (var frame in _sendQueue.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                int sent = 0;
                while (sent < frame.Length)
                    sent += await _socket.SendAsync(frame.AsMemory(sent), SocketFlags.None, token).ConfigureAwait(false);
                Interlocked.Add(ref _bytesSent, frame.Length);
                Interlocked.Increment(ref _messagesSent);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (ObjectDisposedException) { }
        catch (SocketException ex) when (IsNormalDisconnect(ex)) { }
        catch (Exception ex) { error = ex; }
        finally
        {
            Close(error);
        }
    }

    /// <summary>연결을 끊습니다. 송신 큐에 남은 데이터는 버려집니다.</summary>
    public void Close() => Close(null);

    private void Close(Exception? error)
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        _sendQueue.Writer.TryComplete();
        try { _cts.Cancel(); } catch (ObjectDisposedException) { }
        try { _socket.Shutdown(SocketShutdown.Both); } catch { /* 이미 끊김 */ }
        _socket.Dispose();
        try { _onClosed(this, error); } catch { /* 콜백 오류는 무시 */ }
    }

    public async ValueTask DisposeAsync()
    {
        Close(null);
        try { await Task.WhenAll(_receiveTask, _sendTask).ConfigureAwait(false); } catch { }
        _cts.Dispose();
    }

    public override string ToString() => $"#{Id} {RemoteEndPoint}";

    private static bool IsNormalDisconnect(SocketException ex) => ex.SocketErrorCode is
        SocketError.ConnectionReset or SocketError.ConnectionAborted or SocketError.Shutdown or
        SocketError.OperationAborted or SocketError.Interrupted or SocketError.NotConnected;

    private static EndPoint? SafeEndPoint(Func<EndPoint?> get)
    {
        try { return get(); } catch { return null; }
    }
}
