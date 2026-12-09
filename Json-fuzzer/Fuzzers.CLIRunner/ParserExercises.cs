using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Fuzzers.CLIRunner;

// What a fuzz run does with every generated document: read it through as many System.Text.Json entry points as
// possible, and check the results against each other.
//
// Coverage comes from reaching code that a plain JsonDocument.Parse never runs: the multi-segment and streaming
// (partial) reader, the reader options, the value getters, the DOM API and the stream/serializer paths.
// Findings come from the checks ("oracles"): every way of reading a valid document must agree with the others,
// options must reject exactly what they promise to reject, and only documented exceptions may be thrown.
// Documents may contain comments (GeneratorConfig.WsCommentWeight): those are read with JsonCommentHandling.Skip
// or Allow, and strict parsing must reject them.
//
// All random choices (split points, chunk sizes, options) come from the document seed, so a finding can be
// replayed with JsonAsData.GenerateJson(config, seed) + ParserExercises.Run(json, seed).
//
// Mutated documents (RunMutated) are usually not valid JSON, so there is no right answer to check them against.
// Instead every way of reading one must reach the same verdict: all accept it with the same result, or all reject it
// with a JsonException. Rejecting it is what runs the parser's error handling.
internal static class ParserExercises
{
    private static readonly JsonCommentHandling[] CommentHandlings =
        [JsonCommentHandling.Disallow, JsonCommentHandling.Skip, JsonCommentHandling.Allow];

    private const int MaxBufferSize = 16;

    // JsonSerializerOptions are expensive to create and cache metadata per instance, so make them once.
    private static readonly JsonSerializerOptions[,,] SerializerOptions = CreateSerializerOptions();

    public static async Task Run(string json, int seed)
    {
        var rand = new Random(~seed);
        var utf8 = Encoding.UTF8.GetBytes(json);
        var step = "Utf8JsonReader (looking for comments)";

        try
        {
            // Whether the document has comments decides which options can read it.
            var comments = HasComments(utf8);

            // The reference everything else is compared against.
            step = "JsonDocument.Parse(string)";
            using var reference = comments
                ? JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })
                : JsonDocument.Parse(json);
            var root = reference.RootElement;

            step = "Strict parsing of a document with comments";
            if (comments)
            {
                ExpectThrows<JsonException>(step, () => JsonDocument.Parse(json).Dispose());
                ExpectThrows<JsonException>(step, () => ReadSpan(utf8, default, getters: false));
            }

            step = "JsonElement API";
            var shape = new Shape();
            WalkElement(root, depth: 0, shape);

            step = "Utf8JsonReader (span)";
            var tokens = ReadSpan(utf8, RandomReaderOptions(rand, comments), getters: true);

            step = "Utf8JsonReader (multi-segment)";
            var segmented = Split(utf8, rand);
            SameTokens(step, tokens, ReadSequence(segmented, RandomReaderOptions(rand, comments), getters: true));

            step = "Utf8JsonReader (in chunks, isFinalBlock: false)";
            SameTokens(step, tokens, ReadChunked(utf8, RandomReaderOptions(rand, comments), rand, segmented: false, trySkip: false));

            step = "Utf8JsonReader (multi-segment, in chunks)";
            SameTokens(step, tokens, ReadChunked(utf8, RandomReaderOptions(rand, comments), rand, segmented: true, trySkip: false));

            step = "Utf8JsonReader.TrySkip (in chunks)";
            ReadChunked(utf8, RandomReaderOptions(rand, comments), rand, segmented: rand.Next(2) == 0, trySkip: true);

            step = "Utf8JsonReader.Skip";
            SkipContainers(utf8, segmented, RandomReaderOptions(rand, comments));

            step = "Utf8JsonReader (AllowMultipleValues)";
            ReadMultipleValues(utf8, tokens, rand, comments);

            step = "Utf8JsonReader (MaxDepth)";
            CheckReaderMaxDepth(utf8, shape.Nesting, rand, comments);

            step = "JsonDocument.Parse(bytes)";
            using (var document = JsonDocument.Parse(utf8, RandomDocumentOptions(rand, comments)))
                SameElement(step, root, document.RootElement);

            step = "JsonDocument.Parse(multi-segment sequence)";
            using (var document = JsonDocument.Parse(segmented, RandomDocumentOptions(rand, comments)))
                SameElement(step, root, document.RootElement);

            step = "JsonDocument.Parse(Stream)";
            using (var document = JsonDocument.Parse(new TrickleStream(WithRandomBom(utf8, rand), rand), RandomDocumentOptions(rand, comments)))
                SameElement(step, root, document.RootElement);

            step = "JsonDocument.ParseAsync(Stream)";
            using (var document = await JsonDocument.ParseAsync(new TrickleStream(WithRandomBom(utf8, rand), rand), RandomDocumentOptions(rand, comments)))
                SameElement(step, root, document.RootElement);

            step = "JsonDocument.ParseValue(ref Utf8JsonReader)";
            ParseValueFromReader(utf8, segmented, root, comments);

            step = "JsonDocument.Parse(MaxDepth)";
            CheckDocumentMaxDepth(utf8, shape.Nesting, rand, comments);

            step = "JsonDocument.Parse(AllowDuplicateProperties: false)";
            CheckDocumentDuplicates(utf8, shape.HasDuplicateProperties, comments);

            step = "JsonSerializer.Deserialize<JsonElement>(span, AllowDuplicateProperties: false)";
            CheckSerializerDuplicates(utf8, shape.HasDuplicateProperties, comments);

            step = "JsonSerializer.Deserialize<JsonElement>(Stream, small buffer)";
            SameElement(step, root, JsonSerializer.Deserialize<JsonElement>(
                new TrickleStream(WithRandomBom(utf8, rand), rand), RandomSerializerOptions(rand, comments)));

            step = "JsonSerializer.DeserializeAsync<JsonElement>(Stream, small buffer)";
            SameElement(step, root, await JsonSerializer.DeserializeAsync<JsonElement>(
                new TrickleStream(WithRandomBom(utf8, rand), rand), RandomSerializerOptions(rand, comments)));

            step = "JsonSerializer.DeserializeAsyncEnumerable(topLevelValues: true)";
            await DeserializeTopLevelValues(utf8, root, rand, comments);

            step = "Utf8JsonWriter round trip";
            WriterRoundTrip(root, rand);
        }
        catch (FuzzFinding)
        {
            throw;
        }
        catch (Exception e)
        {
            throw new FuzzFinding(step, $"unexpected {e.GetType().Name}: {e.Message}", e);
        }
    }

    // ---- Mutated input ------------------------------------------------------------------------------------------

    // Accepted (Tokens or Root set) or rejected (Error set) by one way of reading the document.
    private readonly record struct Verdict(string Path, List<Token>? Tokens, JsonElement? Root, Exception? Error)
    {
        public bool Accepted => Error == null;
        public override string ToString() => Accepted ? $"{Path}: accepted" : $"{Path}: {Error!.GetType().Name}: {Error.Message}";
    }

    // Returns whether the document is still valid (strict) JSON.
    public static async Task<bool> RunMutated(string text, int seed)
    {
        var rand = new Random(~seed);
        // Lone surrogates from the mutations stay invalid bytes instead of becoming U+FFFD.
        var utf8 = Wtf8.GetBytes(text);
        var loneSurrogates = Wtf8.HasLoneSurrogate(text);
        var step = "JsonDocument.Parse(bytes)";

        try
        {
            var strict = DocumentVerdict(step, () => JsonDocument.Parse(utf8));

            // The string API transcodes to UTF-8 first and refuses text with a lone surrogate (ArgumentException);
            // otherwise it must agree with the bytes.
            step = "JsonDocument.Parse(string)";
            var fromString = DocumentVerdict(step, () => JsonDocument.Parse(text));
            if (loneSurrogates)
            {
                if (fromString.Error is not ArgumentException)
                    throw new FuzzFinding(step, $"text with a lone surrogate should throw ArgumentException, got {fromString}");
            }
            else
            {
                AllAgree("JsonDocument.Parse, string and bytes", [strict, fromString]);
            }

            // Still valid JSON (the mutations missed, or cancelled out), with strings that can all be read:
            // everything Run does applies.
            if (strict.Accepted && !loneSurrogates && AllStringsReadable(utf8))
            {
                await Run(text, seed);
                return true;
            }

            // Every way of reading it, all with the same random options, must reach the same verdict.
            step = "Agreement between ways of reading";
            await CheckAgreement(utf8, rand);

            // The reader only checks the UTF-8 and the escapes inside a string when the string is read, so a document
            // with a broken character or an escaped lone surrogate in a string can be accepted. Reading those strings
            // must then fail with InvalidOperationException, which is what the API documents.
            if (strict.Accepted)
            {
                step = "Reading strings with invalid UTF-8 or UTF-16";
                using var document = JsonDocument.Parse(utf8);
                WalkInvalidUtf8(document.RootElement);
                var reader = new Utf8JsonReader(utf8);
                while (reader.Read())
                {
                    try
                    {
                        ExerciseGetters(ref reader);
                    }
                    catch (InvalidOperationException) when (reader.TokenType is JsonTokenType.String or JsonTokenType.PropertyName or JsonTokenType.Comment)
                    {
                    }
                }
            }

            return strict.Accepted;
        }
        catch (FuzzFinding)
        {
            throw;
        }
        catch (Exception e)
        {
            throw new FuzzFinding(step, $"unexpected {e.GetType().Name}: {e.Message}", e);
        }
    }

    private static bool AllStringsReadable(byte[] utf8)
    {
        var reader = new Utf8JsonReader(utf8);
        while (reader.Read())
        {
            if (reader.TokenType is not (JsonTokenType.String or JsonTokenType.PropertyName)) continue;
            try
            {
                reader.GetString();
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
        return true;
    }

    private static async Task CheckAgreement(byte[] utf8, Random rand)
    {
        var readerOptions = RandomReaderOptions(rand, comments: false);
        // JsonDocument and the serializer do not support JsonCommentHandling.Allow; Skip accepts the same documents.
        var skipComments = readerOptions.CommentHandling != JsonCommentHandling.Disallow;
        var documentOptions = new JsonDocumentOptions
        {
            CommentHandling = skipComments ? JsonCommentHandling.Skip : JsonCommentHandling.Disallow,
            AllowTrailingCommas = readerOptions.AllowTrailingCommas,
        };
        // The cached serializer options allow trailing commas when the buffer size is a multiple of 3.
        var sizes = Enumerable.Range(1, MaxBufferSize).Where(n => n % 3 == 0 == readerOptions.AllowTrailingCommas).ToArray();
        var serializerOptions = SerializerOptions[sizes[rand.Next(sizes.Length)], 1, skipComments ? 1 : 0];
        var segmented = Split(utf8, rand);

        List<Verdict> readers =
        [
            ReaderVerdict("Utf8JsonReader (span)", () => ReadSpan(utf8, readerOptions, getters: false)),
            ReaderVerdict("Utf8JsonReader (multi-segment)", () => ReadSequence(segmented, readerOptions, getters: false)),
            ReaderVerdict("Utf8JsonReader (in chunks)", () => ReadChunked(utf8, readerOptions, rand, segmented: false, trySkip: false)),
            ReaderVerdict("Utf8JsonReader (multi-segment, in chunks)", () => ReadChunked(utf8, readerOptions, rand, segmented: true, trySkip: false)),
        ];
        List<Verdict> documents =
        [
            DocumentVerdict("JsonDocument.Parse(bytes)", () => JsonDocument.Parse(utf8, documentOptions)),
            DocumentVerdict("JsonDocument.Parse(multi-segment sequence)", () => JsonDocument.Parse(segmented, documentOptions)),
            DocumentVerdict("JsonSerializer.Deserialize<JsonElement>(span)", () => JsonSerializer.Deserialize<JsonElement>(utf8, serializerOptions)),
        ];
        // The stream APIs skip a leading UTF-8 byte order mark and the others do not, as documented, so a document
        // that starts with one is left out of this comparison for them.
        if (!utf8.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            documents.Add(DocumentVerdict("JsonDocument.Parse(Stream)", () => JsonDocument.Parse(new TrickleStream(utf8, rand), documentOptions)));
            documents.Add(await DocumentVerdictAsync("JsonDocument.ParseAsync(Stream)", async () => await JsonDocument.ParseAsync(new TrickleStream(utf8, rand), documentOptions)));
            documents.Add(await DocumentVerdictAsync("JsonSerializer.DeserializeAsync<JsonElement>(Stream, small buffer)",
                async () => await JsonSerializer.DeserializeAsync<JsonElement>(new TrickleStream(utf8, rand), serializerOptions)));
        }

        var where = $"Agreement between ways of reading (comments {readerOptions.CommentHandling}, trailing commas {(readerOptions.AllowTrailingCommas ? "allowed" : "not allowed")})";

        // In Allow mode comments are tokens, so the readers accept documents that the others (Skip) do not: a document
        // that is nothing but comments. The readers are then compared among themselves, and the rest with a reader in
        // Skip mode; the Allow and Skip readers must agree except on such a document.
        if (readerOptions.CommentHandling == JsonCommentHandling.Allow)
        {
            var skipOptions = readerOptions with { CommentHandling = JsonCommentHandling.Skip };
            var skipReader = ReaderVerdict("Utf8JsonReader (span, comments Skip)", () => ReadSpan(utf8, skipOptions, getters: false));
            AllAgree(where, readers);
            AllAgree(where, [skipReader, .. documents]);

            var onlyComments = readers[0].Accepted && readers[0].Tokens!.All(IsComment);
            if (readers[0].Accepted != skipReader.Accepted && !onlyComments)
                throw new FuzzFinding("Comments Allow and Skip disagree", $"{readers[0]}\n  {skipReader}");
        }
        else
        {
            AllAgree(where, [.. readers, .. documents]);
        }

        if (readers[0].Accepted)
            foreach (var reader in readers.Skip(1)) SameTokens($"{where}: {reader.Path}", readers[0].Tokens!, reader.Tokens!);
        if (documents[0].Accepted)
            foreach (var document in documents.Skip(1)) SameElementOrRawText($"{where}: {document.Path}", documents[0].Root!.Value, document.Root!.Value);
    }

    // DeepEquals reads the strings it compares, so like GetString it throws InvalidOperationException for one with
    // invalid UTF-8 or an escaped lone surrogate. Documents with such strings are compared by their raw bytes
    // (GetRawText would have to turn invalid UTF-8 into a string too).
    private static void SameElementOrRawText(string where, JsonElement expected, JsonElement actual)
    {
        bool same;
        try
        {
            same = JsonElement.DeepEquals(expected, actual);
        }
        catch (InvalidOperationException)
        {
            same = JsonMarshal.GetRawUtf8Value(expected).SequenceEqual(JsonMarshal.GetRawUtf8Value(actual));
        }
        if (!same) throw new FuzzFinding(where, "differs from JsonDocument.Parse(bytes)");
    }

    // Everyone accepted, or everyone rejected with a JsonException.
    private static void AllAgree(string where, List<Verdict> verdicts)
    {
        foreach (var verdict in verdicts.Where(v => !v.Accepted && v.Error is not JsonException))
            throw new FuzzFinding(where, $"rejected with {verdict.Error!.GetType().Name} instead of a JsonException: {verdict}", verdict.Error);

        if (verdicts.Select(v => v.Accepted).Distinct().Count() > 1)
            throw new FuzzFinding(where, "disagree:\n  " + string.Join("\n  ", verdicts));
    }

    private static Verdict ReaderVerdict(string path, Func<List<Token>> read)
    {
        try
        {
            return new Verdict(path, read(), null, null);
        }
        catch (Exception e) when (e is not FuzzFinding)
        {
            return new Verdict(path, null, null, e);
        }
    }

    private static Verdict DocumentVerdict(string path, Func<JsonDocument> parse)
    {
        try
        {
            using var document = parse();
            return new Verdict(path, null, document.RootElement.Clone(), null);
        }
        catch (Exception e) when (e is not FuzzFinding)
        {
            return new Verdict(path, null, null, e);
        }
    }

    private static Verdict DocumentVerdict(string path, Func<JsonElement> parse)
    {
        try
        {
            return new Verdict(path, null, parse(), null);
        }
        catch (Exception e) when (e is not FuzzFinding)
        {
            return new Verdict(path, null, null, e);
        }
    }

    private static async Task<Verdict> DocumentVerdictAsync(string path, Func<Task<JsonDocument>> parse)
    {
        try
        {
            using var document = await parse();
            return new Verdict(path, null, document.RootElement.Clone(), null);
        }
        catch (Exception e) when (e is not FuzzFinding)
        {
            return new Verdict(path, null, null, e);
        }
    }

    private static async Task<Verdict> DocumentVerdictAsync(string path, Func<Task<JsonElement>> parse)
    {
        try
        {
            return new Verdict(path, null, await parse(), null);
        }
        catch (Exception e) when (e is not FuzzFinding)
        {
            return new Verdict(path, null, null, e);
        }
    }

    // The DOM of a document whose strings may hold invalid UTF-8: every string and property name either reads
    // fine or throws InvalidOperationException.
    private static void WalkInvalidUtf8(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    ReadOrInvalidOperation(() => property.Name);
                    ReadOrInvalidOperation(() => property.NameEquals("a"));
                    WalkInvalidUtf8(property.Value);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) WalkInvalidUtf8(item);
                break;
            case JsonValueKind.String:
                ReadOrInvalidOperation(() => element.GetString());
                ReadOrInvalidOperation(() => element.ValueEquals("a"));
                ReadOrInvalidOperation(() => element.TryGetDateTime(out _));
                ReadOrInvalidOperation(() => element.TryGetGuid(out _));
                break;
        }
    }

    private static void ReadOrInvalidOperation(Func<object?> read)
    {
        try
        {
            read();
        }
        catch (InvalidOperationException)
        {
        }
    }

    // ---- Utf8JsonReader ------------------------------------------------------------------------------------------

    // A token as all readers must agree on it: strings unescaped, numbers as their raw text, comments as their text
    // (only returned in JsonCommentHandling.Allow mode).
    private readonly record struct Token(JsonTokenType Type, string? Text);

    private static bool HasComments(byte[] utf8)
    {
        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Allow });
        while (reader.Read())
            if (reader.TokenType == JsonTokenType.Comment) return true;
        return false;
    }

    private delegate void ReaderAction(ref Utf8JsonReader reader);

    private static List<Token> ReadSpan(byte[] utf8, JsonReaderOptions options, bool getters)
    {
        var reader = new Utf8JsonReader(utf8, options);
        return ReadAll(ref reader, getters);
    }

    private static List<Token> ReadSequence(ReadOnlySequence<byte> utf8, JsonReaderOptions options, bool getters)
    {
        var reader = new Utf8JsonReader(utf8, options);
        return ReadAll(ref reader, getters);
    }

    private static List<Token> ReadAll(ref Utf8JsonReader reader, bool getters)
    {
        var tokens = new List<Token>();
        while (reader.Read())
        {
            tokens.Add(TokenOf(ref reader));
            if (getters) ExerciseGetters(ref reader);
        }
        if (reader.CurrentDepth != 0) throw new FuzzFinding("Utf8JsonReader", $"ended at depth {reader.CurrentDepth}");
        return tokens;
    }

    // The streaming use: data arrives in random-sized pieces, read with isFinalBlock: false and the reader state
    // carried over, keeping the bytes the reader has not consumed yet. Reaches the partial-token and rollback paths.
    private static List<Token> ReadChunked(byte[] utf8, JsonReaderOptions options, Random rand, bool segmented, bool trySkip)
    {
        var tokens = new List<Token>();
        var state = new JsonReaderState(options);
        int consumed = 0, available = 0;

        while (true)
        {
            available = Math.Min(utf8.Length, available + rand.Next(1, 9));
            var isFinalBlock = available == utf8.Length;
            var chunk = utf8.AsMemory(consumed, available - consumed);
            var reader = segmented
                ? new Utf8JsonReader(Split(chunk, rand), isFinalBlock, state)
                : new Utf8JsonReader(chunk.Span, isFinalBlock, state);

            while (reader.Read())
            {
                // TrySkip on partial data either skips the whole container or returns false and leaves the reader
                // where it was, in which case reading just continues.
                if (trySkip && reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray
                    && rand.Next(3) == 0 && reader.TrySkip())
                {
                    if (reader.TokenType is not (JsonTokenType.EndObject or JsonTokenType.EndArray))
                        throw new FuzzFinding("Utf8JsonReader.TrySkip", $"stopped at {reader.TokenType}, not at the end of the container");
                    continue;
                }
                tokens.Add(TokenOf(ref reader));
            }

            consumed += (int)reader.BytesConsumed;
            state = reader.CurrentState;
            if (isFinalBlock)
            {
                if (consumed != utf8.Length || reader.CurrentDepth != 0)
                    throw new FuzzFinding("Utf8JsonReader (in chunks)",
                        $"stopped after {consumed} of {utf8.Length} bytes at depth {reader.CurrentDepth}");
                return tokens;
            }
        }
    }

    // Skip() on every container must land on its end token, at the depth it started.
    private static void SkipContainers(byte[] utf8, ReadOnlySequence<byte> segmented, JsonReaderOptions options)
    {
        var reader = segmented.IsSingleSegment ? new Utf8JsonReader(utf8, options) : new Utf8JsonReader(segmented, options);
        while (reader.Read())
        {
            if (reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray or JsonTokenType.PropertyName))
                continue;
            var depth = reader.CurrentDepth;
            var start = reader.TokenType;
            reader.Skip();
            var expected = start switch
            {
                JsonTokenType.StartObject => reader.TokenType == JsonTokenType.EndObject,
                JsonTokenType.StartArray => reader.TokenType == JsonTokenType.EndArray,
                // Skip on a property name skips its value.
                _ => reader.CurrentDepth == depth,
            };
            if (!expected || (start != JsonTokenType.PropertyName && reader.CurrentDepth != depth))
                throw new FuzzFinding("Utf8JsonReader.Skip", $"Skip from {start} at depth {depth} ended at {reader.TokenType}, depth {reader.CurrentDepth}");
        }
    }

    // The document twice, on separate lines: a line break, not a space, because a document may end in a // comment.
    private static byte[] Twice(byte[] utf8) => [.. utf8, (byte)'\n', .. utf8];

    // The same document twice in a row, which the reader only accepts with AllowMultipleValues.
    private static void ReadMultipleValues(byte[] utf8, List<Token> tokens, Random rand, bool comments)
    {
        var twice = Twice(utf8);

        var options = RandomReaderOptions(rand, comments);
        options.AllowMultipleValues = true;
        SameTokens("Utf8JsonReader (AllowMultipleValues)", [.. tokens, .. tokens], ReadSpan(twice, options, getters: false));
        SameTokens("Utf8JsonReader (AllowMultipleValues, multi-segment)", [.. tokens, .. tokens],
            ReadSequence(Split(twice, rand), options, getters: false));

        // Without the option, the second value must be rejected.
        options.AllowMultipleValues = false;
        ExpectThrows<JsonException>("Utf8JsonReader (two values without AllowMultipleValues)",
            () => ReadSpan(twice, options, getters: false));
    }

    // MaxDepth: the reader must reject the document exactly when it nests deeper than the limit.
    private static void CheckReaderMaxDepth(byte[] utf8, int nesting, Random rand, bool comments)
    {
        if (nesting == 0) return;
        var options = RandomReaderOptions(rand, comments);
        options.MaxDepth = rand.Next(1, nesting + 2);
        var tooDeep = nesting > options.MaxDepth;
        var threw = Throws<JsonException>(() => ReadSpan(utf8, options, getters: false));
        if (threw != tooDeep)
            throw new FuzzFinding("Utf8JsonReader (MaxDepth)",
                $"nesting {nesting}, MaxDepth {options.MaxDepth}: {(threw ? "rejected" : "accepted")}");
    }

    private static Token TokenOf(ref Utf8JsonReader reader) => reader.TokenType switch
    {
        JsonTokenType.String or JsonTokenType.PropertyName => new(reader.TokenType, StringOrRaw(ref reader)),
        JsonTokenType.Comment => new(reader.TokenType, StringOrRaw(ref reader)),
        JsonTokenType.Number => new(reader.TokenType, Encoding.UTF8.GetString(
            reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan)),
        _ => new(reader.TokenType, null),
    };

    // The unescaped string or comment, or for one that GetString or GetComment refuses (invalid UTF-8, or an
    // escaped lone surrogate, which only mutated documents have) its raw bytes, so that readers can still be compared.
    private static string StringOrRaw(ref Utf8JsonReader reader)
    {
        try
        {
            return reader.TokenType == JsonTokenType.Comment ? reader.GetComment() : reader.GetString()!;
        }
        catch (InvalidOperationException)
        {
            var raw = reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan.ToArray();
            return "unreadable: " + Convert.ToHexString(raw);
        }
    }

    // Every getter for the current token, checked against each other, plus the getters for other token types,
    // which must throw InvalidOperationException.
    private static void ExerciseGetters(ref Utf8JsonReader reader)
    {
        const string where = "Utf8JsonReader getters";
        _ = reader.ValueIsEscaped;
        _ = reader.TokenStartIndex;
        _ = reader.Position;

        switch (reader.TokenType)
        {
            case JsonTokenType.String:
            case JsonTokenType.PropertyName:
            {
                var text = reader.GetString()!;
                Check(where, reader.ValueTextEquals(text), "ValueTextEquals(string) is false for its own value");
                Check(where, reader.ValueTextEquals(Encoding.UTF8.GetBytes(text)), "ValueTextEquals(utf8) is false for its own value");
                Check(where, !reader.ValueTextEquals(text + "\u0001"), "ValueTextEquals is true for a longer string");

                // The escaped form is never shorter than the unescaped one, in bytes or in chars.
                var length = reader.HasValueSequence ? (int)reader.ValueSequence.Length : reader.ValueSpan.Length;
                var chars = new char[length];
                Check(where, new string(chars, 0, reader.CopyString(chars)) == text, "CopyString(chars) differs from GetString");
                var bytes = new byte[length];
                Check(where, Encoding.UTF8.GetString(bytes, 0, reader.CopyString(bytes)) == text, "CopyString(bytes) differs from GetString");

                if (reader.TokenType == JsonTokenType.String)
                {
                    reader.TryGetDateTime(out _);
                    reader.TryGetDateTimeOffset(out _);
                    reader.TryGetGuid(out _);
                    reader.TryGetBytesFromBase64(out _);
                }
                ExpectInvalidOperation(ref reader, (ref Utf8JsonReader r) => r.GetBoolean());
                ExpectInvalidOperation(ref reader, (ref Utf8JsonReader r) => r.GetInt32());
                ExpectInvalidOperation(ref reader, (ref Utf8JsonReader r) => r.GetDouble());
                break;
            }
            case JsonTokenType.Number:
                CheckNumberGetters(ref reader);
                ExpectInvalidOperation(ref reader, (ref Utf8JsonReader r) => r.GetString());
                ExpectInvalidOperation(ref reader, (ref Utf8JsonReader r) => r.GetBoolean());
                ExpectInvalidOperation(ref reader, (ref Utf8JsonReader r) => r.ValueTextEquals("0"));
                ExpectInvalidOperation(ref reader, (ref Utf8JsonReader r) => r.GetGuid());
                break;
            case JsonTokenType.True:
            case JsonTokenType.False:
                Check(where, reader.GetBoolean() == (reader.TokenType == JsonTokenType.True), "GetBoolean disagrees with the token");
                ExpectInvalidOperation(ref reader, (ref Utf8JsonReader r) => r.GetString());
                ExpectInvalidOperation(ref reader, (ref Utf8JsonReader r) => r.GetInt64());
                break;
            case JsonTokenType.Null:
                Check(where, reader.GetString() == null, "GetString on null is not null");
                ExpectInvalidOperation(ref reader, (ref Utf8JsonReader r) => r.GetBoolean());
                ExpectInvalidOperation(ref reader, (ref Utf8JsonReader r) => r.GetDecimal());
                break;
            case JsonTokenType.Comment:
                _ = reader.GetComment();
                ExpectInvalidOperation(ref reader, (ref Utf8JsonReader r) => r.GetString());
                ExpectInvalidOperation(ref reader, (ref Utf8JsonReader r) => r.ValueTextEquals(""));
                break;
            default: // start and end of objects and arrays
                ExpectInvalidOperation(ref reader, (ref Utf8JsonReader r) => r.GetString());
                ExpectInvalidOperation(ref reader, (ref Utf8JsonReader r) => r.GetComment());
                break;
        }
    }

    private static void CheckNumberGetters(ref Utf8JsonReader reader)
    {
        const string where = "Utf8JsonReader number getters";

        // TryGetX succeeds exactly when GetX does not throw FormatException, and they agree on the value.
        if (reader.TryGetInt32(out var i32)) Check(where, reader.GetInt32() == i32, "GetInt32 != TryGetInt32");
        else ExpectFormat(ref reader, (ref Utf8JsonReader r) => r.GetInt32());
        if (reader.TryGetInt64(out var i64)) Check(where, reader.GetInt64() == i64, "GetInt64 != TryGetInt64");
        else ExpectFormat(ref reader, (ref Utf8JsonReader r) => r.GetInt64());
        if (reader.TryGetUInt64(out var u64)) Check(where, reader.GetUInt64() == u64, "GetUInt64 != TryGetUInt64");
        else ExpectFormat(ref reader, (ref Utf8JsonReader r) => r.GetUInt64());
        if (reader.TryGetDecimal(out var dec)) Check(where, reader.GetDecimal() == dec, "GetDecimal != TryGetDecimal");
        else ExpectFormat(ref reader, (ref Utf8JsonReader r) => r.GetDecimal());
        if (reader.TryGetDouble(out var dbl)) Check(where, reader.GetDouble().Equals(dbl), "GetDouble != TryGetDouble");
        else ExpectFormat(ref reader, (ref Utf8JsonReader r) => r.GetDouble());
        if (reader.TryGetSingle(out var sgl)) Check(where, reader.GetSingle().Equals(sgl), "GetSingle != TryGetSingle");
        else ExpectFormat(ref reader, (ref Utf8JsonReader r) => r.GetSingle());
        reader.TryGetByte(out _);
        reader.TryGetSByte(out _);
        reader.TryGetInt16(out _);
        reader.TryGetUInt16(out _);
        reader.TryGetUInt32(out _);

        // A narrower integer type fits in the wider ones, with the same value.
        if (reader.TryGetInt32(out i32))
        {
            Check(where, reader.TryGetInt64(out i64) && i64 == i32, "an Int32 is not the same Int64");
            Check(where, reader.TryGetDecimal(out dec) && dec == i32, "an Int32 is not the same decimal");
        }
        if (reader.TryGetInt64(out i64))
            Check(where, reader.TryGetDecimal(out dec) && dec == i64, "an Int64 is not the same decimal");
    }

    // ---- JsonDocument / JsonElement ------------------------------------------------------------------------------

    private sealed class Shape
    {
        // How many containers deep the document goes: 0 for a single value, 1 for {} or [].
        public int Nesting;
        public bool HasDuplicateProperties;
    }

    // Walks the whole DOM through the JsonElement API, checking the ways of getting at the same data agree.
    private static void WalkElement(JsonElement element, int depth, Shape shape)
    {
        const string where = "JsonElement API";
        Check(where, JsonElement.DeepEquals(element, element.Clone()), "Clone() is not DeepEquals to the original");
        _ = element.GetRawText();

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
            {
                shape.Nesting = Math.Max(shape.Nesting, depth + 1);
                var names = new HashSet<string>(StringComparer.Ordinal);
                var count = 0;
                foreach (var property in element.EnumerateObject())
                {
                    count++;
                    var name = property.Name;
                    if (!names.Add(name)) shape.HasDuplicateProperties = true;

                    Check(where, property.NameEquals(name), "NameEquals(string) is false for its own name");
                    Check(where, property.NameEquals(Encoding.UTF8.GetBytes(name)), "NameEquals(utf8) is false for its own name");
                    Check(where, property.NameEquals(name.AsSpan()), "NameEquals(span) is false for its own name");
                    Check(where, element.TryGetProperty(name, out _), "TryGetProperty(string) misses an existing property");
                    Check(where, element.TryGetProperty(Encoding.UTF8.GetBytes(name), out _), "TryGetProperty(utf8) misses an existing property");
                    _ = property.ToString();

                    WalkElement(property.Value, depth + 1, shape);
                }
                Check(where, element.GetPropertyCount() == count, "GetPropertyCount differs from EnumerateObject");
                Check(where, !element.TryGetProperty("\u0001no such property\u0001", out _), "TryGetProperty finds a missing property");
                ExpectThrows<KeyNotFoundException>(where, () => element.GetProperty("\u0001no such property\u0001"));
                ExpectThrows<InvalidOperationException>(where, () => element.GetArrayLength());
                ExpectThrows<InvalidOperationException>(where, () => element.GetString());
                break;
            }
            case JsonValueKind.Array:
            {
                shape.Nesting = Math.Max(shape.Nesting, depth + 1);
                var length = element.GetArrayLength();
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    Check(where, JsonElement.DeepEquals(item, element[index]), "indexer differs from EnumerateArray");
                    WalkElement(item, depth + 1, shape);
                    index++;
                }
                Check(where, index == length, "GetArrayLength differs from EnumerateArray");
                ExpectThrows<IndexOutOfRangeException>(where, () => _ = element[length]);
                ExpectThrows<InvalidOperationException>(where, () => element.EnumerateObject());
                ExpectThrows<InvalidOperationException>(where, () => element.TryGetProperty("a", out _));
                break;
            }
            case JsonValueKind.String:
            {
                var text = element.GetString()!;
                Check(where, element.ValueEquals(text), "ValueEquals(string) is false for its own value");
                Check(where, element.ValueEquals(Encoding.UTF8.GetBytes(text)), "ValueEquals(utf8) is false for its own value");
                Check(where, !element.ValueEquals(text + "\u0001"), "ValueEquals is true for a longer string");
                element.TryGetDateTime(out _);
                element.TryGetDateTimeOffset(out _);
                element.TryGetGuid(out _);
                element.TryGetBytesFromBase64(out _);
                ExpectThrows<InvalidOperationException>(where, () => element.GetInt32());
                ExpectThrows<InvalidOperationException>(where, () => element.GetBoolean());
                break;
            }
            case JsonValueKind.Number:
                CheckElementNumber(element);
                ExpectThrows<InvalidOperationException>(where, () => element.GetString());
                ExpectThrows<InvalidOperationException>(where, () => element.ValueEquals("0"));
                break;
            case JsonValueKind.True:
            case JsonValueKind.False:
                Check(where, element.GetBoolean() == (element.ValueKind == JsonValueKind.True), "GetBoolean disagrees with ValueKind");
                ExpectThrows<InvalidOperationException>(where, () => element.GetDouble());
                break;
            case JsonValueKind.Null:
                Check(where, element.GetString() == null, "GetString on null is not null");
                ExpectThrows<InvalidOperationException>(where, () => element.GetBoolean());
                break;
        }
    }

    private static void CheckElementNumber(JsonElement element)
    {
        const string where = "JsonElement number getters";
        if (element.TryGetInt32(out var i32)) Check(where, element.GetInt32() == i32, "GetInt32 != TryGetInt32");
        else ExpectThrows<FormatException>(where, () => element.GetInt32());
        if (element.TryGetInt64(out var i64)) Check(where, element.GetInt64() == i64, "GetInt64 != TryGetInt64");
        else ExpectThrows<FormatException>(where, () => element.GetInt64());
        if (element.TryGetUInt64(out var u64)) Check(where, element.GetUInt64() == u64, "GetUInt64 != TryGetUInt64");
        else ExpectThrows<FormatException>(where, () => element.GetUInt64());
        if (element.TryGetDecimal(out var dec)) Check(where, element.GetDecimal() == dec, "GetDecimal != TryGetDecimal");
        else ExpectThrows<FormatException>(where, () => element.GetDecimal());
        if (element.TryGetDouble(out var dbl)) Check(where, element.GetDouble().Equals(dbl), "GetDouble != TryGetDouble");
        else ExpectThrows<FormatException>(where, () => element.GetDouble());
        if (element.TryGetSingle(out var sgl)) Check(where, element.GetSingle().Equals(sgl), "GetSingle != TryGetSingle");
        else ExpectThrows<FormatException>(where, () => element.GetSingle());
        element.TryGetByte(out _);
        element.TryGetSByte(out _);
        element.TryGetInt16(out _);
        element.TryGetUInt16(out _);
        element.TryGetUInt32(out _);
    }

    // JsonDocument.ParseValue reads one value out of a reader, here from each of two concatenated copies.
    private static void ParseValueFromReader(byte[] utf8, ReadOnlySequence<byte> segmented, JsonElement root, bool comments)
    {
        // JsonDocument does not take comments as tokens, so Skip rather than Allow.
        var options = new JsonReaderOptions
        {
            AllowMultipleValues = true,
            CommentHandling = comments ? JsonCommentHandling.Skip : JsonCommentHandling.Disallow,
        };
        var twice = Twice(utf8);

        // ParseValue reads the first token itself, but after that it starts from the token the reader is on (the end
        // of the previous value), so move to the second value first.
        var reader = new Utf8JsonReader(twice, options);
        for (var i = 0; i < 2; i++)
        {
            if (i > 0) Check("JsonDocument.ParseValue", reader.Read(), "no second value");
            using var document = JsonDocument.ParseValue(ref reader);
            SameElement("JsonDocument.ParseValue", root, document.RootElement);
        }
        Check("JsonDocument.ParseValue", !reader.Read(), "data left after two values");

        var sequenceReader = new Utf8JsonReader(segmented, options);
        Check("JsonDocument.TryParseValue (multi-segment)", JsonDocument.TryParseValue(ref sequenceReader, out var parsed),
            "TryParseValue failed on a valid document");
        using (parsed) SameElement("JsonDocument.TryParseValue (multi-segment)", root, parsed!.RootElement);
    }

    private static void CheckDocumentMaxDepth(byte[] utf8, int nesting, Random rand, bool comments)
    {
        if (nesting == 0) return;
        var options = RandomDocumentOptions(rand, comments);
        options.MaxDepth = rand.Next(1, nesting + 2);
        var tooDeep = nesting > options.MaxDepth;
        var threw = Throws<JsonException>(() => JsonDocument.Parse(utf8, options).Dispose());
        if (threw != tooDeep)
            throw new FuzzFinding("JsonDocument.Parse (MaxDepth)",
                $"nesting {nesting}, MaxDepth {options.MaxDepth}: {(threw ? "rejected" : "accepted")}");
    }

    // AllowDuplicateProperties: false must reject the document exactly when an object repeats a property name.
    // The generator produces duplicate names on its own, so both outcomes come up.
    private static void CheckDocumentDuplicates(byte[] utf8, bool hasDuplicates, bool comments)
    {
        var options = new JsonDocumentOptions
        {
            AllowDuplicateProperties = false,
            CommentHandling = comments ? JsonCommentHandling.Skip : JsonCommentHandling.Disallow,
        };
        var threw = Throws<JsonException>(() => JsonDocument.Parse(utf8, options).Dispose());
        if (threw != hasDuplicates)
            throw new FuzzFinding("JsonDocument.Parse (AllowDuplicateProperties: false)",
                $"duplicate property names: {hasDuplicates}, but the document was {(threw ? "rejected" : "accepted")}");
    }

    private static void CheckSerializerDuplicates(byte[] utf8, bool hasDuplicates, bool comments)
    {
        var options = SerializerOptions[1, 0, comments ? 1 : 0];
        var threw = Throws<JsonException>(() => JsonSerializer.Deserialize<JsonElement>(utf8, options));
        if (threw != hasDuplicates)
            throw new FuzzFinding("JsonSerializer.Deserialize (AllowDuplicateProperties: false)",
                $"duplicate property names: {hasDuplicates}, but the document was {(threw ? "rejected" : "accepted")}");
    }

    // ---- Streams, serializer, writer -----------------------------------------------------------------------------

    // The document twice, read as two top-level values through the serializer's streaming path.
    private static async Task DeserializeTopLevelValues(byte[] utf8, JsonElement root, Random rand, bool comments)
    {
        var twice = Twice(utf8);

        var count = 0;
        await foreach (var value in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(
                           new TrickleStream(twice, rand), topLevelValues: true, RandomSerializerOptions(rand, comments)))
        {
            SameElement("DeserializeAsyncEnumerable", root, value);
            count++;
        }
        Check("DeserializeAsyncEnumerable", count == 2, $"{count} top-level values instead of 2");
    }

    // Writing the DOM back out and parsing it again must give the same document.
    private static void WriterRoundTrip(JsonElement root, Random rand)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = rand.Next(2) == 0 }))
            root.WriteTo(writer);
        using var again = JsonDocument.Parse(buffer.WrittenMemory);
        SameElement("Utf8JsonWriter round trip", root, again.RootElement);
    }

    // A stream that hands out data a few bytes at a time, the way a network stream can. Forces the stream readers
    // to grow and refill their buffers instead of getting everything in one Read.
    private sealed class TrickleStream(byte[] data, Random rand) : Stream
    {
        private int _position;

        public override int Read(Span<byte> buffer)
        {
            var count = Math.Min(Math.Min(buffer.Length, rand.Next(1, 17)), data.Length - _position);
            data.AsSpan(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Read(buffer.Span));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromResult(Read(buffer.AsSpan(offset, count)));

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // The stream readers skip a UTF-8 byte order mark, so half the time give them one.
    private static byte[] WithRandomBom(byte[] utf8, Random rand) =>
        rand.Next(2) == 0 ? utf8 : [0xEF, 0xBB, 0xBF, .. utf8];

    // ---- Helpers -------------------------------------------------------------------------------------------------

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> memory, Segment? previous)
        {
            Memory = memory;
            if (previous == null) return;
            RunningIndex = previous.RunningIndex + previous.Memory.Length;
            previous.Next = this;
        }
    }

    // The bytes as a chain of 1-7 byte segments, so tokens (strings, numbers, literals) get cut in the middle.
    private static ReadOnlySequence<byte> Split(ReadOnlyMemory<byte> utf8, Random rand)
    {
        if (utf8.Length == 0) return ReadOnlySequence<byte>.Empty;
        Segment? first = null, last = null;
        for (var i = 0; i < utf8.Length;)
        {
            var length = Math.Min(rand.Next(1, 8), utf8.Length - i);
            last = new Segment(utf8.Slice(i, length), last);
            first ??= last;
            i += length;
        }
        return new ReadOnlySequence<byte>(first!, 0, last!, last!.Memory.Length);
    }

    // Comment handling changes which token code runs even without comments in the input (Skip and Allow take the
    // comment-aware variants). A document with comments needs Skip or Allow. Trailing commas are not generated by
    // default, so allowing them must not change anything.
    private static JsonReaderOptions RandomReaderOptions(Random rand, bool comments) => new()
    {
        CommentHandling = comments
            ? CommentHandlings[rand.Next(1, CommentHandlings.Length)]
            : CommentHandlings[rand.Next(CommentHandlings.Length)],
        AllowTrailingCommas = rand.Next(2) == 0,
    };

    private static JsonDocumentOptions RandomDocumentOptions(Random rand, bool comments) => new()
    {
        // JsonDocument does not support JsonCommentHandling.Allow.
        CommentHandling = comments || rand.Next(2) == 0 ? JsonCommentHandling.Skip : JsonCommentHandling.Disallow,
        AllowTrailingCommas = rand.Next(2) == 0,
    };

    private static JsonSerializerOptions RandomSerializerOptions(Random rand, bool comments) =>
        SerializerOptions[rand.Next(1, MaxBufferSize + 1), 1, comments ? 1 : rand.Next(2)];

    // Index: buffer size (1..MaxBufferSize), allow duplicates, skip comments. The serializer does not support
    // JsonCommentHandling.Allow either.
    private static JsonSerializerOptions[,,] CreateSerializerOptions()
    {
        var options = new JsonSerializerOptions[MaxBufferSize + 1, 2, 2];
        for (var size = 1; size <= MaxBufferSize; size++)
        for (var allow = 0; allow < 2; allow++)
        for (var skip = 0; skip < 2; skip++)
        {
            options[size, allow, skip] = new JsonSerializerOptions
            {
                // A tiny buffer makes the serializer read the stream in many partial blocks.
                DefaultBufferSize = size,
                ReadCommentHandling = skip == 1 ? JsonCommentHandling.Skip : JsonCommentHandling.Disallow,
                AllowTrailingCommas = size % 3 == 0,
                AllowDuplicateProperties = allow == 1,
            };
            options[size, allow, skip].MakeReadOnly(populateMissingResolver: true);
        }
        return options;
    }

    // Comment tokens only show up in Allow mode. When both readers returned them, their text must match too;
    // otherwise only the other tokens are compared.
    private static void SameTokens(string where, List<Token> expected, List<Token> actual)
    {
        if (!(expected.Any(IsComment) && actual.Any(IsComment)))
        {
            expected = expected.Where(t => !IsComment(t)).ToList();
            actual = actual.Where(t => !IsComment(t)).ToList();
        }

        if (expected.Count != actual.Count)
            throw new FuzzFinding(where, $"{actual.Count} tokens instead of {expected.Count}");
        for (var i = 0; i < expected.Count; i++)
            if (expected[i] != actual[i])
                throw new FuzzFinding(where, $"token {i} is {actual[i]} instead of {expected[i]}");
    }

    private static bool IsComment(Token token) => token.Type == JsonTokenType.Comment;

    private static void SameElement(string where, JsonElement expected, JsonElement actual)
    {
        if (!JsonElement.DeepEquals(expected, actual))
            throw new FuzzFinding(where, "differs from JsonDocument.Parse(string)");
    }

    private static void Check(string where, bool condition, string message)
    {
        if (!condition) throw new FuzzFinding(where, message);
    }

    private static bool Throws<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException)
        {
            return true;
        }
    }

    private static void ExpectThrows<TException>(string where, Action action) where TException : Exception
    {
        if (!Throws<TException>(action))
            throw new FuzzFinding(where, $"expected {typeof(TException).Name}, nothing was thrown");
    }

    // Utf8JsonReader is a ref struct, so it cannot be captured by the lambdas above.
    private static void ExpectInvalidOperation(ref Utf8JsonReader reader, ReaderAction action) =>
        ExpectReaderThrows<InvalidOperationException>(ref reader, action);

    private static void ExpectFormat(ref Utf8JsonReader reader, ReaderAction action) =>
        ExpectReaderThrows<FormatException>(ref reader, action);

    private static void ExpectReaderThrows<TException>(ref Utf8JsonReader reader, ReaderAction action)
        where TException : Exception
    {
        try
        {
            action(ref reader);
        }
        catch (TException)
        {
            return;
        }
        throw new FuzzFinding("Utf8JsonReader getters",
            $"expected {typeof(TException).Name} on a {reader.TokenType} token, nothing was thrown");
    }
}

// A finding: two ways of reading the same document disagree, an option did not do what it promises, or an
// exception was thrown that the API does not document for this input. Step says which exercise found it.
internal sealed class FuzzFinding(string step, string message, Exception? inner = null)
    : Exception($"[{step}] {message}", inner)
{
    public string Step { get; } = step;
}
