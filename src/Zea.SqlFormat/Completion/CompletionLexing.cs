using System.Collections.Immutable;
using System.Globalization;
using Antlr4.Runtime;
using Antlr4.Runtime.Misc;
using Zea.SqlFormat.Parsing;

namespace Zea.SqlFormat.Completion;

internal enum LexemeKind { Word, QuotedName, Variable, Literal, Comment, Symbol }

internal sealed record CompletionToken(string Text, string Name, int Start, int End, LexemeKind Kind,
    bool Closed = true)
{
    internal bool Is(string word) => string.Equals(Text, word, StringComparison.OrdinalIgnoreCase);
    internal bool IsName => Kind is LexemeKind.Word or LexemeKind.QuotedName or LexemeKind.Variable;
}

internal sealed record CompletionTokens(ImmutableArray<CompletionToken> Items,
    ImmutableArray<CompletionToken> Protected)
{
    internal bool IsSuppressed(int caret) => Protected.Any(t => t.Kind != LexemeKind.QuotedName &&
        caret > t.Start && (caret < t.End || (caret == t.End && !t.Closed)));
}

internal static class CompletionLexing
{
    internal static CompletionTokens Read(string text, int caret, string dialect, CancellationToken cancellation)
    {
        var protectedTokens = ReadProtected(text, caret, dialect, cancellation);
        var masked = text.ToCharArray();
        foreach (var token in protectedTokens)
            for (var i = token.Start; i < token.End; i++)
            {
                if ((i & 255) == 0) cancellation.ThrowIfCancellationRequested();
                if (masked[i] is not ('\r' or '\n')) masked[i] = ' ';
            }
        var lexer = new SQLStandardLexer(new CancellableInput(new string(masked), cancellation)) { Dialect = dialect };
        lexer.RemoveErrorListeners();
        if (dialect == "tsql") lexer.CacheTsqlLexerStartStates();
        var tokens = ImmutableArray.CreateBuilder<CompletionToken>();
        var protectedIndex = 0;
        for (var token = lexer.NextToken(); token.Type != TokenConstants.EOF; token = lexer.NextToken())
        {
            cancellation.ThrowIfCancellationRequested();
            while (protectedIndex < protectedTokens.Length && protectedTokens[protectedIndex].End <= token.StartIndex)
            {
                AddProtected(protectedTokens[protectedIndex++]);
            }
            if (protectedIndex < protectedTokens.Length && protectedTokens[protectedIndex].Start <= token.StopIndex)
                continue;
            if (token.Channel != TokenConstants.DefaultChannel || string.IsNullOrWhiteSpace(token.Text)) continue;
            var raw = text[token.StartIndex..(token.StopIndex + 1)];
            var kind = raw.StartsWith('@') ? LexemeKind.Variable :
                IsIdentifierPart(raw[0]) ? LexemeKind.Word : LexemeKind.Symbol;
            tokens.Add(new CompletionToken(raw, dialect == "postgres" && kind == LexemeKind.Word ? raw.ToLowerInvariant() : raw,
                token.StartIndex, token.StopIndex + 1, kind));
        }
        while (protectedIndex < protectedTokens.Length) AddProtected(protectedTokens[protectedIndex++]);
        return new CompletionTokens(tokens.ToImmutable(), protectedTokens);

        void AddProtected(CompletionToken token)
        {
            if (token.Kind != LexemeKind.Comment) tokens.Add(token);
        }
    }

    internal static string Unquote(string raw)
    {
        if (raw.Length == 0 || raw[0] is not ('[' or '"' or '`')) return raw;
        var close = raw[0] == '[' ? ']' : raw[0];
        var inner = raw[1..];
        if (inner.EndsWith(close)) inner = inner[..^1];
        return inner.Replace(new string(close, 2), close.ToString(), StringComparison.Ordinal);
    }

    internal static bool IsIdentifierPart(char value) => char.IsLetterOrDigit(value) || value is '_' or '@' or '#' or '$' ||
        char.GetUnicodeCategory(value) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.ConnectorPunctuation;

    internal static ImmutableArray<string> ReadObjectName(string text, CancellationToken cancellation)
    {
        var parts = ImmutableArray.CreateBuilder<string>();
        var index = 0;
        while (index < text.Length)
        {
            cancellation.ThrowIfCancellationRequested();
            while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
            var start = index;
            if (index < text.Length && text[index] is '[' or '"' or '`')
            {
                var close = text[index++] == '[' ? ']' : text[start];
                var closed = false;
                while (index < text.Length)
                {
                    if ((index & 255) == 0) cancellation.ThrowIfCancellationRequested();
                    if (text[index++] != close) continue;
                    if (index < text.Length && text[index] == close) { index++; continue; }
                    closed = true;
                    break;
                }
                if (!closed) return [];
                parts.Add(Unquote(text[start..index]));
                while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
                if (index < text.Length && text[index] != '.') return [];
            }
            else
            {
                while (index < text.Length && text[index] != '.')
                {
                    if ((index & 255) == 0) cancellation.ThrowIfCancellationRequested();
                    index++;
                }
                var part = text[start..index].Trim();
                if (part.Length == 0) return [];
                parts.Add(part);
            }
            if (index < text.Length) index++;
        }
        return parts.ToImmutable();
    }

    private static ImmutableArray<CompletionToken> ReadProtected(string text, int caret, string dialect, CancellationToken cancellation)
    {
        var result = ImmutableArray.CreateBuilder<CompletionToken>();
        for (var i = 0; i < text.Length;)
        {
            if ((i & 255) == 0) cancellation.ThrowIfCancellationRequested();
            var start = i;
            if (i + 1 < text.Length && text[i] == '-' && text[i + 1] == '-')
            {
                i += 2;
                while (i < text.Length && text[i] is not ('\r' or '\n')) { Check(i); i++; }
                Add(LexemeKind.Comment, false);
            }
            else if (i + 1 < text.Length && text[i] == '/' && text[i + 1] == '*')
            {
                i += 2;
                var nesting = 1;
                while (i < text.Length && nesting > 0)
                {
                    Check(i);
                    if (i + 1 < text.Length && text[i] == '/' && text[i + 1] == '*') { nesting++; i += 2; }
                    else if (i + 1 < text.Length && text[i] == '*' && text[i + 1] == '/') { nesting--; i += 2; }
                    else i++;
                }
                Add(LexemeKind.Comment, nesting == 0);
            }
            else if (text[i] == '\'' || text[i] == '"' ||
                (text[i] == '[' && dialect is "tsql" or "sqlite") ||
                (text[i] == '`' && dialect is "mysql" or "mariadb" or "sqlite"))
            {
                var quote = text[i++];
                var close = quote == '[' ? ']' : quote;
                var escapeBackslash = quote == '\'' && dialect == "postgres" && start > 0 && text[start - 1] is 'E' or 'e' &&
                    (start < 2 || !IsIdentifierPart(text[start - 2]));
                var closed = false;
                var nestedOpen = false;
                while (i < text.Length)
                {
                    Check(i);
                    if (escapeBackslash && text[i] == '\\') { i = Math.Min(i + 2, text.Length); continue; }
                    if (quote == '[' && text[i] == '[') nestedOpen = true;
                    if (text[i++] != close) continue;
                    if (i < text.Length && text[i] == close) { i++; continue; }
                    closed = true;
                    break;
                }
                var closingQuoteStartsSuffixName = closed && i < text.Length && IsIdentifierPart(text[i]) &&
                    i > start + 1 && text[i - 2] == '.';
                if (quote != '\'' && start < caret && caret <= i && (!closed || nestedOpen || closingQuoteStartsSuffixName))
                {
                    var recovery = RecoverIdentifierEnd(caret, i);
                    if (recovery >= caret) { i = recovery; closed = false; }
                }
                if (quote == '\'' && start > 0 && text[start - 1] is 'N' or 'n' or 'E' or 'e' or 'B' or 'b' or 'X' or 'x' &&
                    (start < 2 || !IsIdentifierPart(text[start - 2]))) start--;
                Add(quote == '\'' ? LexemeKind.Literal : LexemeKind.QuotedName, closed);
            }
            else if (text[i] == '$' && dialect is "postgres" or "postgresql" &&
                (start == 0 || !IsIdentifierPart(text[start - 1])))
            {
                var endTag = i + 1;
                if (endTag < text.Length && (char.IsLetter(text[endTag]) || text[endTag] == '_'))
                    while (endTag < text.Length && (char.IsLetterOrDigit(text[endTag]) || text[endTag] == '_')) endTag++;
                if (endTag < text.Length && text[endTag] == '$')
                {
                    var tag = text[i..(endTag + 1)];
                    var end = text.IndexOf(tag, endTag + 1, StringComparison.Ordinal);
                    i = end < 0 ? text.Length : end + tag.Length;
                    Add(LexemeKind.Literal, end >= 0);
                }
                else i++;
            }
            else i++;

            void Add(LexemeKind kind, bool closed)
            {
                var raw = text[start..i];
                result.Add(new CompletionToken(raw, kind == LexemeKind.QuotedName ? Unquote(raw) : raw,
                    start, i, kind, closed));
            }
        }
        return result.ToImmutable();
        void Check(int index) { if ((index & 255) == 0) cancellation.ThrowIfCancellationRequested(); }

        int RecoverIdentifierEnd(int position, int limit)
        {
            for (var cursor = position; cursor < limit; cursor++)
            {
                Check(cursor);
                if (!char.IsWhiteSpace(text[cursor])) continue;
                var end = cursor;
                while (end < limit && char.IsWhiteSpace(text[end])) { Check(end); end++; }
                var wordEnd = end;
                while (wordEnd < limit && char.IsLetter(text[wordEnd])) wordEnd++;
                if (text[end..wordEnd].ToUpperInvariant() is "FROM" or "WHERE" or "JOIN" or "GROUP" or "ORDER" or "HAVING" or "UNION")
                    return cursor;
            }
            return -1;
        }
    }

    private sealed class CancellableInput(string text, CancellationToken cancellation) : ICharStream
    {
        private readonly AntlrInputStream _inner = new(text);
        private int _reads;
        public void Consume() { Check(); _inner.Consume(); }
        public int LA(int i) { Check(); return _inner.LA(i); }
        public int Mark() => _inner.Mark();
        public void Release(int marker) => _inner.Release(marker);
        public int Index => _inner.Index;
        public void Seek(int index) { Check(); _inner.Seek(index); }
        public int Size => _inner.Size;
        public string SourceName => _inner.SourceName;
        public string GetText(Interval interval) { Check(); return _inner.GetText(interval); }
        private void Check() { if ((_reads++ & 255) == 0) cancellation.ThrowIfCancellationRequested(); }
    }
}
