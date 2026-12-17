namespace WingCom.Core;

/// <summary>바이트 배열과 "0A 1B FF" 형식 16진 문자열 사이의 변환.</summary>
public static class HexUtil
{
    public static string ToHex(ReadOnlySpan<byte> data, char separator = ' ')
    {
        if (data.IsEmpty) return string.Empty;
        return string.Create(data.Length * 3 - 1, (data.ToArray(), separator), static (span, state) =>
        {
            const string digits = "0123456789ABCDEF";
            var (bytes, sep) = state;
            for (int i = 0, j = 0; i < bytes.Length; i++)
            {
                if (i > 0) span[j++] = sep;
                span[j++] = digits[bytes[i] >> 4];
                span[j++] = digits[bytes[i] & 0xF];
            }
        });
    }

    /// <summary>공백, 쉼표, '-', "0x" 접두어를 무시하고 16진 문자열을 바이트로 바꿉니다.</summary>
    public static byte[] FromHex(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var cleaned = text.Replace("0x", "", StringComparison.OrdinalIgnoreCase);
        Span<char> buffer = cleaned.Length <= 1024 ? stackalloc char[cleaned.Length] : new char[cleaned.Length];
        int n = 0;
        foreach (var c in cleaned)
        {
            if (char.IsWhiteSpace(c) || c is ',' or '-' or ':') continue;
            if (!Uri.IsHexDigit(c)) throw new FormatException($"16진수가 아닌 문자 '{c}' 가 있습니다.");
            buffer[n++] = c;
        }
        if (n % 2 != 0) throw new FormatException("16진 문자열의 자릿수가 홀수입니다.");
        return Convert.FromHexString(buffer[..n]);
    }
}
