using System.Threading.Channels;

namespace WingCom.Serial;

/// <summary>
/// 메모리 안에서 두 끝을 잇는 가상 시리얼 케이블의 한쪽 끝.
/// 한쪽에 쓴 데이터는 다른 쪽에서 읽힙니다. 한쪽을 닫으면 다른 쪽 읽기는 0 을 돌려줍니다(끊김).
/// </summary>
internal sealed class LoopbackStream : Stream
{
    private readonly Channel<byte[]> _incoming = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
    private LoopbackStream? _peer;
    private byte[] _current = [];
    private int _currentOffset;
    private int _closed;

    public static (LoopbackStream A, LoopbackStream B) CreatePair()
    {
        var a = new LoopbackStream();
        var b = new LoopbackStream();
        a._peer = b;
        b._peer = a;
        return (a, b);
    }

    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        while (_currentOffset >= _current.Length)
        {
            if (!await _incoming.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false)) return 0;
            if (_incoming.Reader.TryRead(out var next)) { _current = next; _currentOffset = 0; }
        }
        int n = Math.Min(buffer.Length, _current.Length - _currentOffset);
        _current.AsMemory(_currentOffset, n).CopyTo(buffer);
        _currentOffset += n;
        return n;
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _closed) != 0) throw new ObjectDisposedException(nameof(LoopbackStream));
        var peer = _peer ?? throw new InvalidOperationException("연결되지 않은 루프백입니다.");
        if (!peer._incoming.Writer.TryWrite(buffer.ToArray())) throw new IOException("상대 포트가 닫혔습니다.");
        return ValueTask.CompletedTask;
    }

    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    public override void Flush() { }
    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (Interlocked.Exchange(ref _closed, 1) == 0)
        {
            _incoming.Writer.TryComplete();          // 내 읽기 종료
            _peer?._incoming.Writer.TryComplete();   // 상대 읽기도 끊김(0) 으로 끝남
        }
        base.Dispose(disposing);
    }
}
