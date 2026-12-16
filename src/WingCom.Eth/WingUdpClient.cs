using System.Net;
using System.Net.Sockets;

namespace WingCom.Eth;

/// <summary>
/// UDP 클라이언트. 기본 상대 주소를 정해 두고 <see cref="SendAsync"/> 로 보냅니다.
/// 상대가 보낸 응답은 <see cref="EthUdpEndpoint.MessageReceived"/> 로 들어옵니다.
/// </summary>
public sealed class WingUdpClient : EthUdpEndpoint
{
    private IPEndPoint? _remote;

    /// <param name="host">상대 호스트 이름 또는 IP.</param>
    /// <param name="port">상대 포트.</param>
    /// <param name="localPort">내 쪽 포트. 0 이면 자동 배정.</param>
    public WingUdpClient(string host, int port, int localPort = 0, EthOptions? options = null) : base(options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        ArgumentOutOfRangeException.ThrowIfNegative(localPort);
        Host = host;
        Port = port;
        LocalPort = localPort;
    }

    public string Host { get; }
    public int Port { get; }
    public int LocalPort { get; }

    /// <summary>이름 해석이 끝난 상대 주소 (StartAsync 이후).</summary>
    public IPEndPoint? RemoteEndPoint => _remote;

    protected override async Task OnStartingAsync(CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(Host, out var ip))
        {
            _remote = new IPEndPoint(ip, Port);
            return;
        }
        var addresses = await Dns.GetHostAddressesAsync(Host, cancellationToken).ConfigureAwait(false);
        var address = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses.FirstOrDefault()
            ?? throw new SocketException((int)SocketError.HostNotFound);
        _remote = new IPEndPoint(address, Port);
    }

    protected override IPEndPoint GetBindEndPoint()
    {
        var family = _remote?.AddressFamily ?? AddressFamily.InterNetwork;
        return new IPEndPoint(family == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, LocalPort);
    }

    /// <summary>기본 상대 주소로 보냅니다.</summary>
    public ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
        => SendToAsync(data, _remote ?? throw new InvalidOperationException("시작되지 않았습니다."), cancellationToken);
}
