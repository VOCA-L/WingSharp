using System.Net;
using System.Net.Sockets;

namespace WingCom.Eth;

/// <summary>TCP 클라이언트.</summary>
/// <example>
/// <code>
/// await using var client = new WingTcpClient("192.168.0.10", 5000, new EthOptions { AutoReconnect = true });
/// client.MessageReceived += (s, e) => Console.WriteLine(e.Message.ToHex());
/// await client.ConnectAsync();
/// await client.SendAsync("PING"u8.ToArray());
/// </code>
/// </example>
public sealed class WingTcpClient : EthStreamClient
{
    public WingTcpClient(string host, int port, EthOptions? options = null) : base(options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        Host = host;
        Port = port;
        RemoteEndPoint = IPAddress.TryParse(host, out var ip) ? new IPEndPoint(ip, port) : new DnsEndPoint(host, port);
    }

    public WingTcpClient(IPEndPoint remote, EthOptions? options = null) : base(options)
    {
        ArgumentNullException.ThrowIfNull(remote);
        Host = remote.Address.ToString();
        Port = remote.Port;
        RemoteEndPoint = remote;
    }

    public string Host { get; }
    public int Port { get; }

    public override EndPoint RemoteEndPoint { get; }

    protected override Socket CreateSocket()
    {
        var socket = RemoteEndPoint is IPEndPoint ip
            ? new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
            : new Socket(SocketType.Stream, ProtocolType.Tcp); // DnsEndPoint: IPv4/IPv6 모두 시도
        socket.NoDelay = Options.NoDelay;
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, Options.KeepAlive);
        return socket;
    }
}
