using System.Threading.Channels;

namespace WingCom.Serial;

/// <summary>수신 큐(Channel) 와 스레드풀 처리 워커 N 개. WingCom.Eth 의 디스패처와 같은 구조입니다.</summary>
internal sealed class WorkQueue<T>
{
    private readonly Channel<T> _queue;
    private readonly Task[] _workers;
    private readonly Func<T, ValueTask> _handler;
    private readonly Action<Exception> _onError;

    public WorkQueue(int workerCount, int capacity, Func<T, ValueTask> handler, Action<Exception> onError)
    {
        _handler = handler;
        _onError = onError;
        _queue = Channel.CreateBounded<T>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = workerCount == 1,
        });
        _workers = new Task[workerCount];
        for (int i = 0; i < workerCount; i++) _workers[i] = Task.Run(WorkerLoopAsync);
    }

    public int Pending => _queue.Reader.Count;

    public ValueTask EnqueueAsync(T item, CancellationToken cancellationToken) => _queue.Writer.WriteAsync(item, cancellationToken);

    private async Task WorkerLoopAsync()
    {
        await foreach (var item in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try { await _handler(item).ConfigureAwait(false); }
            catch (Exception ex) { _onError(ex); }
        }
    }

    public async Task CompleteAsync(TimeSpan timeout)
    {
        _queue.Writer.TryComplete();
        await Task.WhenAny(Task.WhenAll(_workers), Task.Delay(timeout)).ConfigureAwait(false);
    }
}
