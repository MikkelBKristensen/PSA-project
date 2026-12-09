using System.Text;

namespace Fuzzers.CLIRunner;

// Mutated text can contain lone surrogates (half of a UTF-16 surrogate pair). Encoding.UTF8 would quietly replace
// each with U+FFFD, so the parser would never see the broken character. This writes a lone surrogate the way UTF-8
// writes any other code point (3 bytes, ED A0 80 to ED BF BF, known as WTF-8). Those bytes are invalid UTF-8, which
// is exactly what the parser should get to see. Text without lone surrogates comes out as plain UTF-8.
internal static class Wtf8
{
    public static byte[] GetBytes(string text)
    {
        if (!HasLoneSurrogate(text)) return Encoding.UTF8.GetBytes(text);

        var bytes = new List<byte>(text.Length * 3);
        for (var i = 0; i < text.Length; i++)
        {
            int codePoint = text[i];
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                codePoint = char.ConvertToUtf32(text[i], text[i + 1]);
                i++;
            }
            Append(bytes, codePoint);
        }
        return bytes.ToArray();
    }

    public static bool HasLoneSurrogate(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
            else if (char.IsSurrogate(text[i])) return true;
        }
        return false;
    }

    private static void Append(List<byte> bytes, int codePoint)
    {
        switch (codePoint)
        {
            case < 0x80:
                bytes.Add((byte)codePoint);
                break;
            case < 0x800:
                bytes.Add((byte)(0xC0 | (codePoint >> 6)));
                bytes.Add((byte)(0x80 | (codePoint & 0x3F)));
                break;
            case < 0x10000:
                bytes.Add((byte)(0xE0 | (codePoint >> 12)));
                bytes.Add((byte)(0x80 | ((codePoint >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (codePoint & 0x3F)));
                break;
            default:
                bytes.Add((byte)(0xF0 | (codePoint >> 18)));
                bytes.Add((byte)(0x80 | ((codePoint >> 12) & 0x3F)));
                bytes.Add((byte)(0x80 | ((codePoint >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (codePoint & 0x3F)));
                break;
        }
    }
}
