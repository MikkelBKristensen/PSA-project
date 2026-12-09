using Fuzzers.Util;

namespace Fuzzers.Fuzz;

// What mutations insert and replace with. Unlike the grammar, which only writes what JSON allows where it allows it,
// mutations are meant to break things, so this includes what JSON strings must not hold unescaped.
public static class MutationAlphabet
{
    public static readonly string[] Characters =
    [
        .. Alphabet.PlainCharacters,
        // Not allowed unescaped inside a JSON string.
        "\"", "\\",
        .. Enumerable.Range(0, 0x20).Select(c => ((char)c).ToString()),
        // Line/paragraph separators (rejected in // comments), byte order mark, replacement character.
        "\u2028", "\u2029", "\uFEFF", "\uFFFD",
    ];

    // Pieces of JSON (and of almost-JSON) that are meaningful to a parser: tokens, near-miss literals and numbers,
    // escapes valid and invalid, comment markers, and lone surrogates.
    public static readonly string[] Fragments =
    [
        "{", "}", "[", "]", ",", ":", "\"", "{}", "[]", "\"\":", "{\"\":", "\"a\":1,",
        "true", "false", "null", "tru", "nul", "fals", "True", "NULL", "undefined",
        "0", "-", "-0", "00", "01", "1.", ".5", "1e", "1e+", "1e999", "1E-999", "+1", "0x1F",
        "9999999999999999999999999", "-9223372036854775809", "NaN", "Infinity", "-Infinity",
        "\\\"", "\\\\", "\\/", "\\b", "\\n", "\\u", "\\u00", "\\u0000", "\\uD83D", "\\uDE00", "\\uD83D\\uDE00",
        "\\x41", "\\U0041", "\\'", "\\a",
        "//", "/*", "*/", "/**/", "// comment\n", "/* comment */",
        " ", "\t", "\r\n", "\u00A0", "\u2028", "\uFEFF",
        "\uD800", "\uDBFF", "\uDC00", "\uDFFF",
        // Deeper than System.Text.Json's default maximum depth of 64.
        new string('[', 70),
    ];
}
