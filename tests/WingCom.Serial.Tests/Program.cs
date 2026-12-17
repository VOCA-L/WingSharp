using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Ports;
using System.Text;
using WingCom.Core.Codecs;
using WingCom.Serial;

var tests = new (string Name, Func<Task> Body)[]
{
    ("옵션 요약 문자열", OptionsText),
    ("가상 케이블 에코 (CRLF 코덱)", LoopbackEcho),
    ("Raw 코덱: 조용해질 때까지 묶기", RawIdleGrouping),
    ("STX/ETX 프레임 + 쓰레기 데이터", StxEtxFrames),
    ("여러 스레드 동시 송신 + 워커 4개", ParallelSendAndWorkers),
    ("순서 보장 (워커 1개)", Ordering),
    ("상대가 닫으면 Closed 로 바뀜", PeerClose),
    ("닫힌 포트 송신은 예외", SendWhenClosed),
};

int failed = 0;
foreach (var (name, body) in tests)
{
    var sw = Stopwatch.StartNew();
    try
    {
        var run = body();
        if (await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(30))) != run) throw new TimeoutException("30초 안에 끝나지 않았습니다.");
        await run;
        Console.WriteLine($"  PASS  {name} ({sw.ElapsedMilliseconds} ms)");
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"  FAIL  {name}: {ex.GetType().Name}: {ex.Message}");
    }
}
Console.WriteLine(failed == 0 ? $"모든 테스트 통과 ({tests.Length}개)" : $"{failed}개 실패 / {tests.Length}개");
return failed == 0 ? 0 : 1;

static void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

static async Task WaitUntil(Func<bool> condition, int ms = 5000)
{
    var sw = Stopwatch.StartNew();
    while (!condition())
    {
        if (sw.ElapsedMilliseconds > ms) throw new TimeoutException("조건 대기 시간 초과");
        await Task.Delay(10);
    }
}

static Task OptionsText()
{
    var o = new SerialOptions { PortName = "COM7", BaudRate = 115200, Parity = Parity.Even, StopBits = StopBits.Two };
    Assert(o.ToString() == "COM7 · 115200 8E2", o.ToString());
    return Task.CompletedTask;
}

static async Task LoopbackEcho()
{
    var (a, b) = WingSerialPort.CreateLoopbackPair(
        new SerialOptions { PortName = "A", Codec = DelimiterCodec.CrLf },
        new SerialOptions { PortName = "B", Codec = DelimiterCodec.CrLf });
    await using var _a = a; await using var _b = b;
    b.MessageHandler = e => e.ReplyAsync(Encoding.ASCII.GetBytes("ECHO " + e.Message.GetString()));
    var got = new TaskCompletionSource<string>();
    a.MessageReceived += (_, e) => got.TrySetResult(e.Message.GetString());
    await a.OpenAsync(); await b.OpenAsync();
    Assert(a.IsOpen && b.IsOpen, "열림 상태가 아님");
    await a.SendAsync("PING"u8.ToArray());
    var reply = await got.Task.WaitAsync(TimeSpan.FromSeconds(5));
    Assert(reply == "ECHO PING", reply);
    await WaitUntil(() => a.MessagesSent == 1 && b.MessagesReceived == 1);
}

static async Task RawIdleGrouping()
{
    var (a, b) = WingSerialPort.CreateLoopbackPair(null, new SerialOptions { PortName = "B", RawIdleTimeout = TimeSpan.FromMilliseconds(60) });
    await using var _a = a; await using var _b = b;
    var msgs = new ConcurrentQueue<string>();
    b.MessageReceived += (_, e) => msgs.Enqueue(e.Message.GetString());
    await a.OpenAsync(); await b.OpenAsync();
    await a.SendAsync("AB"u8.ToArray());
    await Task.Delay(10);
    await a.SendAsync("CD"u8.ToArray());     // 60ms 안에 이어서 → 한 메시지
    await Task.Delay(250);
    await a.SendAsync("EF"u8.ToArray());     // 쉬었다가 → 새 메시지
    await WaitUntil(() => msgs.Count >= 2);
    await Task.Delay(100);
    var list = msgs.ToArray();
    Assert(list.Length == 2 && list[0] == "ABCD" && list[1] == "EF", string.Join("|", list));
}

static async Task StxEtxFrames()
{
    var (a, b) = WingSerialPort.CreateLoopbackPair(null, new SerialOptions { PortName = "B", Codec = StartEndCodec.StxEtx });
    await using var _a = a; await using var _b = b;
    var msgs = new ConcurrentQueue<string>();
    b.MessageReceived += (_, e) => msgs.Enqueue(e.Message.GetString());
    await a.OpenAsync(); await b.OpenAsync();
    // a 는 Raw 라 그대로 보낸다: 쓰레기 + 프레임 2개 (두 번째는 나뉘어 도착)
    await a.SendAsync(new byte[] { 0x55, 0x02, (byte)'H', (byte)'I', 0x03, 0x02, (byte)'Y' });
    await Task.Delay(30);
    await a.SendAsync(new byte[] { (byte)'O', 0x03 });
    await WaitUntil(() => msgs.Count >= 2);
    var list = msgs.ToArray();
    Assert(list[0] == "HI" && list[1] == "YO", string.Join("|", list));
}

static async Task ParallelSendAndWorkers()
{
    var (a, b) = WingSerialPort.CreateLoopbackPair(
        new SerialOptions { PortName = "A", Codec = new LengthPrefixCodec(2) },
        new SerialOptions { PortName = "B", Codec = new LengthPrefixCodec(2), WorkerCount = 4 });
    await using var _a = a; await using var _b = b;
    int handled = 0, concurrent = 0, maxConcurrent = 0;
    var seen = new ConcurrentDictionary<string, bool>();
    b.MessageHandler = async e =>
    {
        int now = Interlocked.Increment(ref concurrent);
        int m;
        while ((m = Volatile.Read(ref maxConcurrent)) < now && Interlocked.CompareExchange(ref maxConcurrent, now, m) != m) { }
        await Task.Delay(5);
        seen[e.Message.GetString()] = true;
        Interlocked.Decrement(ref concurrent);
        Interlocked.Increment(ref handled);
    };
    await a.OpenAsync(); await b.OpenAsync();
    await Task.WhenAll(Enumerable.Range(0, 8).Select(t => Task.Run(async () =>
    {
        for (int i = 0; i < 25; i++) await a.SendAsync(Encoding.ASCII.GetBytes($"T{t}-{i}"));
    })));
    await WaitUntil(() => Volatile.Read(ref handled) == 200, 10000);
    Assert(seen.Count == 200, $"고유 메시지 {seen.Count}/200");
    Assert(maxConcurrent > 1, $"동시 처리 없음 (최대 {maxConcurrent})");
}

static async Task Ordering()
{
    var (a, b) = WingSerialPort.CreateLoopbackPair(
        new SerialOptions { PortName = "A", Codec = DelimiterCodec.Lf },
        new SerialOptions { PortName = "B", Codec = DelimiterCodec.Lf, WorkerCount = 1 });
    await using var _a = a; await using var _b = b;
    var order = new ConcurrentQueue<int>();
    b.MessageReceived += (_, e) => order.Enqueue(int.Parse(e.Message.GetString()));
    await a.OpenAsync(); await b.OpenAsync();
    for (int i = 0; i < 300; i++) await a.SendAsync(Encoding.ASCII.GetBytes(i.ToString()));
    await WaitUntil(() => order.Count == 300);
    Assert(order.SequenceEqual(Enumerable.Range(0, 300)), "순서가 바뀜");
}

static async Task PeerClose()
{
    var (a, b) = WingSerialPort.CreateLoopbackPair();
    await using var _b = b;
    var closed = new TaskCompletionSource<SerialPortState>();
    b.StateChanged += (_, e) => { if (e.State == SerialPortState.Closed) closed.TrySetResult(e.State); };
    await a.OpenAsync(); await b.OpenAsync();
    await a.DisposeAsync();
    await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
    Assert(!b.IsOpen, "아직 열려 있음");
}

static async Task SendWhenClosed()
{
    var (a, b) = WingSerialPort.CreateLoopbackPair();
    await using var _a = a; await using var _b = b;
    try
    {
        await a.SendAsync("X"u8.ToArray());
        throw new Exception("예외가 나야 함");
    }
    catch (InvalidOperationException) { }
    Assert(!a.TrySend("X"u8), "TrySend 가 true");
}
