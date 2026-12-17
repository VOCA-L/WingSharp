using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using WingCom.Eth;
using WingCom.Core;
using WingCom.Core.Codecs;

// 아주 작은 테스트 러너: 이름과 비동기 함수 목록을 차례로 실행한다.
var tests = new (string Name, Func<Task> Body)[]
{
    ("Hex 변환", HexRoundTrip),
    ("DelimiterCodec 분할 수신", DelimiterSplit),
    ("StartEndCodec 쓰레기 데이터 제거", StartEndGarbage),
    ("LengthPrefixCodec 1/2/4 바이트", LengthPrefix),
    ("TCP 에코 (CRLF 코덱)", TcpEcho),
    ("TCP 다중 클라이언트 + 워커 4개 동시 처리", TcpManyClientsParallel),
    ("TCP 순서 보장 (워커 1개)", TcpOrdering),
    ("TCP 자동 재연결", TcpAutoReconnect),
    ("UDS 에코 (길이 헤더 코덱)", UdsEcho),
    ("UDP 에코", UdpEcho),
};

int failed = 0;
foreach (var (name, body) in tests)
{
    var sw = Stopwatch.StartNew();
    try
    {
        var run = body();
        if (await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(30))) != run)
            throw new TimeoutException("30초 안에 끝나지 않았습니다.");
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

static async Task<T> WithTimeout<T>(Task<T> task, int ms = 5000)
{
    if (await Task.WhenAny(task, Task.Delay(ms)) != task) throw new TimeoutException("응답 대기 시간 초과");
    return await task;
}

static List<byte[]> DecodeAll(IFrameCodec codec, byte[] stream)
{
    var result = new List<byte[]>();
    int offset = 0;
    while (offset < stream.Length)
    {
        var span = stream.AsSpan(offset);
        bool ok = codec.TryDecode(span, out int s, out int l, out int c);
        if (ok) result.Add(span.Slice(s, l).ToArray());
        offset += c;
        if (!ok && c == 0) break;
    }
    return result;
}

static Task HexRoundTrip()
{
    var bytes = HexUtil.FromHex("0x02 41-42,43 03");
    Assert(HexUtil.ToHex(bytes) == "02 41 42 43 03", HexUtil.ToHex(bytes));
    return Task.CompletedTask;
}

static Task DelimiterSplit()
{
    var codec = DelimiterCodec.CrLf;
    var buf = Encoding.ASCII.GetBytes("AB\r\nC");
    Assert(codec.TryDecode(buf, out var s, out var l, out var c) && l == 2 && c == 4, "첫 프레임");
    Assert(!codec.TryDecode(buf.AsSpan(c), out _, out _, out _), "불완전 프레임은 false");
    return Task.CompletedTask;
}

static Task StartEndGarbage()
{
    var frames = DecodeAll(StartEndCodec.StxEtx, [0xFF, 0xEE, 0x02, 0x31, 0x32, 0x03, 0x00, 0x02, 0x33, 0x03]);
    Assert(frames.Count == 2 && frames[0].SequenceEqual(new byte[] { 0x31, 0x32 }) && frames[1][0] == 0x33, $"프레임 {frames.Count}개");
    return Task.CompletedTask;
}

static Task LengthPrefix()
{
    foreach (var size in new[] { 1, 2, 4 })
    foreach (var big in new[] { true, false })
    foreach (var inc in new[] { true, false })
    {
        var codec = new LengthPrefixCodec(size, big, inc);
        var payload = Encoding.ASCII.GetBytes("hello");
        var frame = codec.Encode(payload);
        Assert(codec.TryDecode(frame, out var s, out var l, out var c) && c == frame.Length
               && frame.AsSpan(s, l).SequenceEqual(payload), $"size={size} big={big} inc={inc}");
        Assert(!codec.TryDecode(frame.AsSpan(0, frame.Length - 1), out _, out _, out _), "부족한 데이터");
    }
    return Task.CompletedTask;
}

static async Task TcpEcho()
{
    var options = new EthOptions { Codec = DelimiterCodec.CrLf };
    await using var server = new WingTcpServer(IPAddress.Loopback, 0, options);
    server.MessageHandler = e => e.ReplyAsync(Encoding.UTF8.GetBytes("ECHO:" + e.Message.GetString()));
    await server.StartAsync();

    await using var client = new WingTcpClient("127.0.0.1", server.BoundPort, options);
    var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.MessageReceived += (_, e) => reply.TrySetResult(e.Message.GetString());
    Assert(await client.ConnectAsync(), "연결 실패");
    await client.SendAsync(Encoding.UTF8.GetBytes("안녕"));
    var text = await WithTimeout(reply.Task);
    Assert(text == "ECHO:안녕", text);
}

static async Task TcpManyClientsParallel()
{
    const int clients = 8, perClient = 100;
    var options = new EthOptions { Codec = new LengthPrefixCodec(), WorkerCount = 4 };
    await using var server = new WingTcpServer(IPAddress.Loopback, 0, options);
    int received = 0, maxConcurrent = 0, current = 0;
    var threads = new ConcurrentDictionary<int, byte>();
    var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    server.MessageHandler = async e =>
    {
        int now = Interlocked.Increment(ref current);
        InterlockedMax(ref maxConcurrent, now);
        threads.TryAdd(Environment.CurrentManagedThreadId, 0);
        await Task.Delay(1); // 처리에 시간이 걸리는 작업 흉내
        Interlocked.Decrement(ref current);
        if (Interlocked.Increment(ref received) == clients * perClient) done.TrySetResult();
    };
    await server.StartAsync();

    var list = new List<WingTcpClient>();
    for (int i = 0; i < clients; i++)
    {
        var c = new WingTcpClient("127.0.0.1", server.BoundPort, options);
        await c.ConnectAsync();
        list.Add(c);
    }
    // 여러 스레드에서 동시에 송신
    await Task.WhenAll(list.Select(c => Task.Run(async () =>
    {
        for (int n = 0; n < perClient; n++) await c.SendAsync(BitConverter.GetBytes(n));
    })));
    await WithTimeout(done.Task.ContinueWith(_ => 0), 20000);
    foreach (var c in list) await c.DisposeAsync();
    Assert(received == clients * perClient, $"수신 {received}");
    Assert(maxConcurrent > 1, $"동시 처리 수 {maxConcurrent} (병렬 처리가 안 됨)");
    Console.WriteLine($"        → {received}건, 최대 동시 처리 {maxConcurrent}, 사용 스레드 {threads.Count}개");

    static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, current) != current) { }
    }
}

static async Task TcpOrdering()
{
    const int count = 2000;
    var options = new EthOptions { Codec = new LengthPrefixCodec(2), WorkerCount = 1 };
    await using var server = new WingTcpServer(IPAddress.Loopback, 0, options);
    var got = new List<int>();
    var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    server.MessageReceived += (_, e) =>
    {
        got.Add(BitConverter.ToInt32(e.Message.Data));
        if (got.Count == count) done.TrySetResult();
    };
    await server.StartAsync();
    await using var client = new WingTcpClient("127.0.0.1", server.BoundPort, options);
    await client.ConnectAsync();
    for (int i = 0; i < count; i++) await client.SendAsync(BitConverter.GetBytes(i));
    await WithTimeout(done.Task.ContinueWith(_ => 0), 10000);
    Assert(got.SequenceEqual(Enumerable.Range(0, count)), "순서가 뒤바뀜");
}

static async Task TcpAutoReconnect()
{
    var server = new WingTcpServer(IPAddress.Loopback, 0);
    await server.StartAsync();
    int port = server.BoundPort;

    var options = new EthOptions { AutoReconnect = true, ReconnectDelay = TimeSpan.FromMilliseconds(200) };
    await using var client = new WingTcpClient("127.0.0.1", port, options);
    var states = new ConcurrentQueue<EthConnectionState>();
    var reconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    client.StateChanged += (_, e) =>
    {
        states.Enqueue(e.State);
        if (e.State == EthConnectionState.Connected && states.Contains(EthConnectionState.Reconnecting)) reconnected.TrySetResult();
    };
    Assert(await client.ConnectAsync(), "첫 연결 실패");

    await server.StopAsync();                 // 서버가 내려가면
    await Task.Delay(500);
    server = new WingTcpServer(IPAddress.Loopback, port);
    await server.StartAsync();                // 다시 올라온 서버에 자동으로 붙어야 한다
    await WithTimeout(reconnected.Task.ContinueWith(_ => 0), 10000);
    Assert(client.IsConnected, "재연결 후 연결 상태 아님");
    await server.DisposeAsync();
}

static async Task UdsEcho()
{
    var path = Path.Combine(Path.GetTempPath(), $"wing-{Guid.NewGuid():N}.sock");
    var options = new EthOptions { Codec = new LengthPrefixCodec() };
    await using var server = new WingUdsServer(path, options);
    server.MessageReceived += (_, e) => _ = e.ReplyAsync(e.Message.Data.Reverse().ToArray());
    await server.StartAsync();

    await using var client = new WingUdsClient(path, options);
    var reply = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.MessageReceived += (_, e) => reply.TrySetResult(e.Message.Data);
    await client.ConnectAsync();
    await client.SendAsync(new byte[] { 1, 2, 3 });
    var data = await WithTimeout(reply.Task);
    Assert(data.SequenceEqual(new byte[] { 3, 2, 1 }), HexUtil.ToHex(data));
}

static async Task UdpEcho()
{
    await using var server = new WingUdpServer(IPAddress.Loopback, 0, new EthOptions { WorkerCount = 2 });
    server.MessageHandler = e => e.ReplyAsync(e.Message.Data);
    await server.StartAsync();

    await using var client = new WingUdpClient("127.0.0.1", server.BoundPort);
    int count = 0;
    var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    client.MessageReceived += (_, e) => { if (Interlocked.Increment(ref count) == 100) done.TrySetResult(); };
    await client.StartAsync();
    for (int i = 0; i < 100; i++) await client.SendAsync(BitConverter.GetBytes(i));
    await WithTimeout(done.Task.ContinueWith(_ => 0), 5000);
}
