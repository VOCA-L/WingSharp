using System.Threading.Channels;

namespace WingCom.Eth;

/// <summary>
/// 수신 큐(Channel) 와 처리 워커들. 수신 루프는 메시지를 큐에 넣기만 하고,
/// 스레드풀 위의 워커 N 개가 큐에서 꺼내 핸들러를 실행합니다.
/// </summary>
internal sealed class MessageDispatcher
{
    private readonly Channel<(EthMessage Message, EthSession? Session)> _queue;
    private readonly Task[] _workers;
    private readonly Func<EthMessage, EthSession?, ValueTask> _handler;
    private readonly Action<Exception> _onError;

    public MessageDispatcher(int workerCount, int capacity, Func<EthMessage, EthSession?, ValueTask> handler, Action<Exception> onError)
    {
        _handler = handler;
        _onError = onError;
        _queue = Channel.CreateBounded<(EthMessage, EthSession?)>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = workerCount == 1,
            SingleWriter = false,
        });
        _workers = new Task[workerCount];
        for (int i = 0; i < workerCount; i++)
            _workers[i] = Task.Run(WorkerLoopAsync);
    }

    /// <summary>큐에 쌓여 아직 처리되지 않은 메시지 수.</summary>
    public int Pending => _queue.Reader.Count;

    public ValueTask EnqueueAsync(EthMessage message, EthSession? session, CancellationToken cancellationToken)
        => _queue.Writer.WriteAsync((message, session), cancellationToken);

    private async Task WorkerLoopAsync()
    {
        await foreach (var (message, session) in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                await _handler(message, session).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _onError(ex);
            }
        }
    }

    /// <summary>새 메시지를 더 받지 않고, 남은 메시지를 처리한 뒤 워커를 끝냅니다.</summary>
    public async Task CompleteAsync(TimeSpan timeout)
    {
        _queue.Writer.TryComplete();
        // 핸들러 안에서 Stop 을 부른 경우 자기 자신을 기다리게 되므로 제한 시간을 둔다.
        await Task.WhenAny(Task.WhenAll(_workers), Task.Delay(timeout)).ConfigureAwait(false);
    }
}
