using System.Net;
using System.Net.Sockets;

namespace WingCom.Eth;

/// <summary>TCP 서버.</summary>
/// <example>
/// <code>
/// await using var server = new WingTcpServer(5000);
/// server.MessageReceived += (s, e) => e.ReplyAsync(e.Message.Data); // 에코
/// await server.StartAsync();
/// </code>
/// </example>
public sealed class WingTcpServer : EthStreamServer
{
    /// <summary>모든 IPv4 주소의 <paramref name="port"/> 에서 대기합니다. 0 이면 빈 포트를 자동 배정합니다.</summary>
    public WingTcpServer(int port, EthOptions? options = null) : this(IPAddress.Any, port, options) { }

    public WingTcpServer(IPAddress address, int port, EthOptions? options = null) : base(options)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentOutOfRangeException.ThrowIfNegative(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        Address = address;
        Port = port;
    }

    public IPAddress Address { get; }
    public int Port { get; }

    /// <summary>실제로 열린 포트 (포트 0 으로 시작했을 때 유용).</summary>
    public int BoundPort => (LocalEndPoint as IPEndPoint)?.Port ?? Port;

    protected override Socket CreateListener()
    {
        var socket = new Socket(Address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            if (Address.Equals(IPAddress.IPv6Any)) socket.DualMode = true;
            socket.Bind(new IPEndPoint(Address, Port));
            socket.Listen(Options.Backlog);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    protected override void ConfigureAccepted(Socket socket)
    {
        socket.NoDelay = Options.NoDelay;
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, Options.KeepAlive);
    }
}
