using Antlr4.Runtime;
using Antlr4.Runtime.Misc;

namespace Zea.SqlFormat.Completion;

internal sealed class CancellableInput(string text, CancellationToken cancellation) : ICharStream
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
