namespace Fuzzers.Util;

public static class Alphabet
{
    public static readonly string[] PlainCharacters =
    [
        // 0x20 to 0x7F inclusive. JSON allows DEL (0x7F) unescaped in strings.
        .. Enumerable.Range(0x20, 0x80 - 0x20).Select(c => ((char)c).ToString()).Where(c => c is not "\"" and not "\\"),
    "é", "€", "😀",
];
}
