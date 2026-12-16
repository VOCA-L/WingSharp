using System.Net;

namespace WingCom.Eth;

/// <summary>
/// UDP 서버. 지정한 포트에서 여러 상대의 데이터그램을 받고, <see cref="MessageReceivedEventArgs.ReplyAsync"/> 로 보낸 쪽에 응답합니다.
/// </summary>
public sealed class WingUdpServer : EthUdpEndpoint
{
    public WingUdpServer(int port, EthOptions? options = null) : this(IPAddress.Any, port, options) { }

    public WingUdpServer(IPAddress address, int port, EthOptions? options = null) : base(options)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentOutOfRangeException.ThrowIfNegative(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        Address = address;
        Port = port;
    }

    public IPAddress Address { get; }
    public int Port { get; }

    public int BoundPort => (LocalEndPoint as IPEndPoint)?.Port ?? Port;

    protected override IPEndPoint GetBindEndPoint() => new(Address, Port);
}
