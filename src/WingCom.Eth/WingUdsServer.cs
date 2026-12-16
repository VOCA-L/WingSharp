using System.Net.Sockets;

namespace WingCom.Eth;

/// <summary>
/// Unix Domain Socket 서버. 같은 PC 안의 프로세스끼리 빠르게 통신할 때 씁니다.
/// Windows 10 1803 이상에서 동작하며, Windows 는 스트림 방식만 지원합니다.
/// </summary>
public sealed class WingUdsServer : EthStreamServer
{
    /// <param name="path">소켓 파일 경로 (예: <c>Path.Combine(Path.GetTempPath(), "wing.sock")</c>).</param>
    public WingUdsServer(string path, EthOptions? options = null) : base(options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = path;
    }

    public string Path { get; }

    protected override Socket CreateListener()
    {
        // 이전 실행에서 남은 소켓 파일이 있으면 Bind 가 실패하므로 지운다.
        if (File.Exists(Path)) File.Delete(Path);
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Bind(new UnixDomainSocketEndPoint(Path));
            socket.Listen(Options.Backlog);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    protected override void OnStopped()
    {
        try { if (File.Exists(Path)) File.Delete(Path); } catch { }
    }
}
