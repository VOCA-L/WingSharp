using System.Text;
using WingCom.Core;

namespace WingSharp.Sample;

public enum LogKind { Rx, Tx, Sys, Err }

/// <summary>로그 한 줄. 데이터가 있으면 표시 모드(TEXT/HEX)에 맞춰 <see cref="Text"/> 를 만든다.</summary>
public sealed record LogEntry(DateTime Time, LogKind Kind, string Peer, string Text, byte[]? Data)
{
    public string TimeText => Time.ToString("HH:mm:ss.fff");
    public string KindText => Kind switch { LogKind.Rx => "RX", LogKind.Tx => "TX", LogKind.Err => "ERR", _ => "SYS" };

    public LogEntry Render(bool hex)
    {
        if (Data is null) return this;
        var body = hex ? HexUtil.ToHex(Data) : Printable(Encoding.UTF8.GetString(Data));
        return this with { Text = $"{body}   ({Data.Length} B)" };
    }

    private static string Printable(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(char.IsControl(c) ? '·' : c);
        return sb.ToString();
    }
}
