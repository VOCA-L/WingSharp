using System.Net;
using System.Net.Sockets;

namespace WingCom.Eth;

/// <summary>Unix Domain Socket 클라이언트. <see cref="WingUdsServer"/> 와 짝을 이룹니다.</summary>
public sealed class WingUdsClient : EthStreamClient
{
    public WingUdsClient(string path, EthOptions? options = null) : base(options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = path;
        RemoteEndPoint = new UnixDomainSocketEndPoint(path);
    }

    public string Path { get; }

    public override EndPoint RemoteEndPoint { get; }

    protected override Socket CreateSocket() => new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
}
