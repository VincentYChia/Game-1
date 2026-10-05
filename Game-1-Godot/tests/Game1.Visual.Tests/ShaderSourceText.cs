using System.Text;

namespace Game1.Visual.Tests;

/// <summary>
/// READS A C# FILE'S <c>const string</c> SHADER LITERALS AS TEXT AND RESOLVES THEIR CONCATENATIONS
/// (PEOPLE_AND_GEAR_BUILD_SPEC section 10.5, task W0b).
///
/// Why text and not the compiled constants: scripts/body/BodyShaders.cs says <c>using Godot;</c> and builds
/// ShaderMaterial statics, so it is linked into no test project (spec fact 54), and its literals are
/// <c>private</c>. Linking it would drag the engine into a headless host; changing its access to reach the
/// strings would be an edit to the file under guard. Reading the file is the one way to fingerprint the six
/// enemy shader codes without touching them (finding COR-17 / BLD-3, option (a)).
///
/// What it understands, and nothing more: <c>[modifiers] const string Name = term (+ term)* ;</c> where a term
/// is a verbatim literal (<c>@"..."</c>, with <c>""</c> as a quote), a regular literal (<c>"..."</c> with the
/// simple escapes) or the name of another const string in the same file. Comments, char literals and every
/// other token are skipped by a real lexer pass, so a comment that happens to say "const string" or a quote
/// inside a comment cannot start a false literal. Anything else inside a const's initialiser (an
/// interpolation, a raw string, a call, a parenthesis, a name the file does not define) THROWS: a resolver
/// that guessed would hash the wrong text and agree with itself forever, which is the one way this guard
/// could stop being able to fail.
///
/// The access modifier is ignored on purpose: W2b turns the literals from <c>private</c> to <c>internal</c>,
/// which changes no shader, so it must change no hash.
/// </summary>
internal static class ShaderSourceText
{
    private enum Tok { Ident, Str, Punct, Unsupported }

    private readonly record struct Token(Tok Kind, string Text, int Line);

    /// <summary>Every <c>const string</c> in <paramref name="source"/>, resolved to its full text. Line endings
    /// inside the literals are normalised to LF first, so the value is the same on a CRLF checkout (git's
    /// autocrlf) as on an LF one: the guard is about what the shader says, not how git wrote the file.</summary>
    internal static IReadOnlyDictionary<string, string> ResolveAll(string source)
    {
        var tokens = Lex(source.Replace("\r\n", "\n", StringComparison.Ordinal));
        var terms = new Dictionary<string, List<Token>>(StringComparer.Ordinal);
        for (var i = 0; i + 3 < tokens.Count; i++)
        {
            if (!IsIdent(tokens[i], "const") || !IsIdent(tokens[i + 1], "string")) continue;
            if (tokens[i + 2].Kind != Tok.Ident || !IsPunct(tokens[i + 3], "="))
                throw new FormatException($"line {tokens[i].Line}: 'const string' not followed by '<Name> ='");
            var name = tokens[i + 2].Text;
            var list = new List<Token>();
            var j = i + 4;
            while (true)
            {
                if (j >= tokens.Count) throw new FormatException($"const {name}: no ';' before the end of the file");
                var t = tokens[j];
                if (t.Kind is not (Tok.Str or Tok.Ident))
                    throw new FormatException($"const {name} (line {t.Line}): a term must be a string literal or a const name, found '{t.Text}'");
                list.Add(t);
                j++;
                if (j >= tokens.Count) throw new FormatException($"const {name}: no ';' before the end of the file");
                if (IsPunct(tokens[j], ";")) break;
                if (!IsPunct(tokens[j], "+"))
                    throw new FormatException($"const {name} (line {tokens[j].Line}): expected '+' or ';', found '{tokens[j].Text}'");
                j++;
            }
            if (!terms.TryAdd(name, list)) throw new FormatException($"const {name} is defined twice");
            i = j;
        }

        var done = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in terms.Keys) Resolve(name, terms, done, new HashSet<string>(StringComparer.Ordinal));
        return done;
    }

    /// <summary>One const's resolved text; throws when the file has no such const.</summary>
    internal static string Resolve(string source, string name)
        => ResolveAll(source).TryGetValue(name, out var text)
            ? text
            : throw new KeyNotFoundException($"no 'const string {name}' in the source");

    /// <summary>FNV-1a 64 of the text's UTF-8 bytes, the hash every W0b golden types (section 10.5).</summary>
    internal static ulong Hash(string text)
    {
        var h = new Fnv1a64();
        foreach (var b in Encoding.UTF8.GetBytes(text)) h.Byte(b);
        return h.Value;
    }

    private static string Resolve(string name, Dictionary<string, List<Token>> terms, Dictionary<string, string> done,
                                  HashSet<string> active)
    {
        if (done.TryGetValue(name, out var cached)) return cached;
        if (!terms.TryGetValue(name, out var list))
            throw new FormatException($"'{name}' is not a const string defined in this file");
        if (!active.Add(name)) throw new FormatException($"const {name} refers to itself");
        var sb = new StringBuilder();
        foreach (var t in list)
            sb.Append(t.Kind == Tok.Str ? t.Text : Resolve(t.Text, terms, done, active));
        active.Remove(name);
        var text = sb.ToString();
        done[name] = text;
        return text;
    }

    private static bool IsIdent(Token t, string text) => t.Kind == Tok.Ident && t.Text == text;

    private static bool IsPunct(Token t, string text) => t.Kind == Tok.Punct && t.Text == text;

    /// <summary>A C# lexer just deep enough for this job: comments are dropped, literals are decoded, and the
    /// literal forms this resolver refuses to interpret (interpolated and raw strings) become Unsupported
    /// tokens, which only matter if they turn up inside a const string's initialiser.</summary>
    private static List<Token> Lex(string s)
    {
        var tokens = new List<Token>();
        var line = 1;
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '\n') { line++; i++; continue; }
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && At(s, i + 1) == '/')
            {
                while (i < s.Length && s[i] != '\n') i++;
                continue;
            }
            if (c == '/' && At(s, i + 1) == '*')
            {
                var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) throw new FormatException($"line {line}: unterminated block comment");
                line += Count(s, i, end + 2, '\n');
                i = end + 2;
                continue;
            }
            if (c == '"' && At(s, i + 1) == '"' && At(s, i + 2) == '"')
                throw new FormatException($"line {line}: a raw string literal; this resolver does not read them");
            if ((c == '$' && (At(s, i + 1) is '"' or '@')) || (c == '@' && At(s, i + 1) == '$'))
            {
                // Skipped as one token so its quotes cannot desynchronise the lexer; refused only if a const uses it.
                var start = line;
                i = SkipInterpolated(s, i, ref line);
                tokens.Add(new Token(Tok.Unsupported, "$\"...\"", start));
                continue;
            }
            if (c == '@' && At(s, i + 1) == '"')
            {
                var start = line;
                var sb = new StringBuilder();
                i += 2;
                while (true)
                {
                    if (i >= s.Length) throw new FormatException($"line {start}: unterminated verbatim string");
                    if (s[i] == '"')
                    {
                        if (At(s, i + 1) == '"') { sb.Append('"'); i += 2; continue; }
                        i++;
                        break;
                    }
                    if (s[i] == '\n') line++;
                    sb.Append(s[i]);
                    i++;
                }
                tokens.Add(new Token(Tok.Str, sb.ToString(), start));
                continue;
            }
            if (c == '"')
            {
                var sb = new StringBuilder();
                i++;
                while (true)
                {
                    if (i >= s.Length || s[i] == '\n') throw new FormatException($"line {line}: unterminated string");
                    if (s[i] == '"') { i++; break; }
                    if (s[i] == '\\')
                    {
                        var e = At(s, i + 1);
                        sb.Append(e switch
                        {
                            'n' => '\n', 't' => '\t', 'r' => '\r', '0' => '\0', '\\' => '\\', '"' => '"', '\'' => '\'',
                            _ => throw new FormatException($"line {line}: escape '\\{e}' is not one this resolver decodes"),
                        });
                        i += 2;
                        continue;
                    }
                    sb.Append(s[i]);
                    i++;
                }
                tokens.Add(new Token(Tok.Str, sb.ToString(), line));
                continue;
            }
            if (c == '\'')
            {
                // A char literal: '\'' and '"' must not open a string.
                i++;
                if (At(s, i) == '\\') i += 2; else i++;
                while (i < s.Length && s[i] != '\'') i++;
                i++;
                tokens.Add(new Token(Tok.Punct, "'c'", line));
                continue;
            }
            if (char.IsLetter(c) || c == '_' || (c == '@' && (char.IsLetter(At(s, i + 1)) || At(s, i + 1) == '_')))
            {
                var start = c == '@' ? i + 1 : i;
                i = start;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                tokens.Add(new Token(Tok.Ident, s[start..i], line));
                continue;
            }
            tokens.Add(new Token(Tok.Punct, c.ToString(), line));
            i++;
        }
        return tokens;
    }

    /// <summary>Skips an interpolated string ($"..", $@"..", @$".."), braces and nested literals included.</summary>
    private static int SkipInterpolated(string s, int i, ref int line)
    {
        var verbatim = false;
        while (i < s.Length && s[i] != '"') { if (s[i] == '@') verbatim = true; i++; }
        i++;
        var depth = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '\n') line++;
            if (depth == 0)
            {
                if (c == '{' && At(s, i + 1) == '{') { i += 2; continue; }
                if (c == '{') { depth++; i++; continue; }
                if (verbatim && c == '"' && At(s, i + 1) == '"') { i += 2; continue; }
                if (!verbatim && c == '\\') { i += 2; continue; }
                if (c == '"') return i + 1;
                i++;
                continue;
            }
            if (c == '{') depth++;
            else if (c == '}') depth--;
            else if (c == '"')
            {
                // A plain literal inside a hole: skip to its close so its braces do not count.
                i++;
                while (i < s.Length && s[i] != '"') { if (s[i] == '\\') i++; i++; }
            }
            i++;
        }
        throw new FormatException($"line {line}: unterminated interpolated string");
    }

    private static char At(string s, int i) => i < s.Length ? s[i] : '\0';

    private static int Count(string s, int from, int to, char c)
    {
        var n = 0;
        for (var k = from; k < to; k++) if (s[k] == c) n++;
        return n;
    }
}

/// <summary>
/// The FNV-1a 64 accumulator the three W0b goldens share (the shader codes, the enemy rigs, the enemy poses).
/// One copy, because a golden is only as good as the agreement between the value it typed and the value it
/// computes, and two copies of a hash are two places for that agreement to drift. Floats are hashed by their
/// IEEE bits, little-endian, exactly as <c>BodyArrays.ComputeHash</c> hashes a mesh: a value that moves by one
/// ulp moves the hash, and -0 differs from +0, which is the strictness a byte-identity claim needs.
/// </summary>
internal struct Fnv1a64
{
    private ulong _h;
    private bool _started;

    public ulong Value => _started ? _h : Offset;

    private const ulong Offset = 14695981039346656037UL;
    private const ulong Prime = 1099511628211UL;

    public void Byte(byte b)
    {
        if (!_started) { _h = Offset; _started = true; }
        _h ^= b;
        _h *= Prime;
    }

    public void Int(int x) { Byte((byte)x); Byte((byte)(x >> 8)); Byte((byte)(x >> 16)); Byte((byte)(x >> 24)); }

    public void Float(float f) => Int(BitConverter.SingleToInt32Bits(f));

    public void Bool(bool b) => Byte(b ? (byte)1 : (byte)0);

    /// <summary>A string as its length then its UTF-16 code units, so "ab"+"c" and "a"+"bc" differ.</summary>
    public void Text(string s)
    {
        Int(s.Length);
        foreach (var ch in s) { Byte((byte)ch); Byte((byte)(ch >> 8)); }
    }
}
