using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Zea.SqlFormat.Completion;

[assembly: InternalsVisibleTo("CompletionHostChecks")]

namespace Zea.SqlIntegration.Completion;

internal sealed record DBeaverSwtTextState(string Text, int CaretOffset, CompletionSpan Selection,
    double[]? CaretRectangles);

internal sealed class DBeaverSwtTextDocument(nint window, nint focus, uint processId)
{
    private const int RoleText = 0x2A;
    private const int StateFocused = 0x04;
    private const int UnavailableStates = 0x01 | 0x40 | 0x8000 | 0x10000;
    private const int MaximumDocumentLength = 2_000_000;
    private static readonly Guid AccessibleId = new("618736E0-3C3D-11CF-810C-00AA00389B71");
    private static readonly Guid TextId = new("24FD2FFB-3AAD-4A08-8335-A3AD89C0FB4B");

    internal bool TryRead(CancellationToken token, out DBeaverSwtTextState? state, out string reason)
    {
        state = null;
        token.ThrowIfCancellationRequested();
        using var session = Open(out reason);
        if (session is null || !Read(session, token, out var first, out reason) ||
            !Read(session, token, out var second, out reason)) return false;
        if (first!.Text != second!.Text || first.CaretOffset != second.CaretOffset ||
            first.Selection != second.Selection || !HasFocus())
        {
            reason = "swtCaptureChanged";
            return false;
        }

        state = second;
        return true;
    }

    internal bool Select(string expectedText, CompletionSpan selection, int caret, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (selection.Start < 0 || selection.Length < 0 || (long)selection.Start + selection.Length > expectedText.Length ||
            caret != selection.Start && caret != selection.End) return false;
        using var session = Open(out _);
        if (session is null || !Read(session, token, out var current, out _) || current!.Text != expectedText ||
            !HasFocus()) return false;
        var anchor = caret == selection.End ? selection.Start : selection.End;
        token.ThrowIfCancellationRequested();
        var result = current.Selection.Length == 0
            ? session.Text.AddSelection(anchor, caret)
            : session.Text.SetSelection(0, anchor, caret);
        return result == 0 && Read(session, token, out var selected, out _) && selected!.Text == expectedText &&
            selected.Selection == selection && selected.CaretOffset == caret && HasFocus();
    }

    internal static bool TrySelection(int textLength, int caret, int count, int start, int end,
        out CompletionSpan selection)
    {
        selection = default;
        if (textLength < 0 || caret < 0 || caret > textLength || count is < 0 or > 1) return false;
        if (count == 0)
        {
            selection = new CompletionSpan(caret, 0);
            return true;
        }

        if (start < 0 || end < 0 || start > textLength || end > textLength || start == end) return false;
        var first = Math.Min(start, end);
        var last = Math.Max(start, end);
        if (caret != first && caret != last) return false;
        selection = new CompletionSpan(first, last - first);
        return true;
    }

    private Session? Open(out string reason)
    {
        reason = "swtFocusChanged";
        if (!HasFocus()) return null;
        var className = new StringBuilder(80);
        GetClassName(focus, className, className.Capacity);
        if (!className.ToString().StartsWith("SWT_Window", StringComparison.Ordinal))
        {
            reason = "swtEditorUnavailable";
            return null;
        }

        reason = "swtAccessibleUnavailable";
        if (AccessibleObjectFromWindow(focus, 0xFFFFFFFC, in AccessibleId, out var accessible) != 0 ||
            accessible is null) return null;
        var retained = false;
        try
        {
            if (!IsEditable(accessible) || accessible is not IServiceProvider services) return null;
            // SWT exposes IA2 through QueryService even when QueryInterface rejects the same IID.
            var result = services.QueryService(in AccessibleId, in TextId, out var pointer);
            if (result != 0 || pointer == 0)
            {
                if (pointer != 0) Marshal.Release(pointer);
                reason = "swtTextInterfaceUnavailable";
                return null;
            }

            IAccessibleText text;
            try { text = (IAccessibleText)Marshal.GetObjectForIUnknown(pointer); }
            finally { Marshal.Release(pointer); }
            retained = true;
            reason = "";
            return new Session(accessible, text);
        }
        finally
        {
            if (!retained) Marshal.ReleaseComObject(accessible);
        }
    }

    private bool HasFocus()
    {
        if (GetForegroundWindow() != window) return false;
        var thread = GetWindowThreadProcessId(window, out var windowProcess);
        GetWindowThreadProcessId(focus, out var focusProcess);
        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        return thread != 0 && windowProcess == processId && focusProcess == processId &&
            GetGUIThreadInfo(thread, ref info) && info.Focus == focus;
    }

    private static bool IsEditable(IAccessible accessible) => accessible.Role(0) is RoleText &&
        accessible.State(0) is int state && (state & (UnavailableStates | StateFocused)) == StateFocused;

    private bool Read(Session session, CancellationToken token, out DBeaverSwtTextState? state, out string reason)
    {
        state = null;
        reason = "swtReadOnlyEditor";
        token.ThrowIfCancellationRequested();
        if (!IsEditable(session.Accessible)) return false;
        reason = "swtTextUnavailable";
        if (session.Text.CharacterCount(out var length) != 0 || length < 0) return false;
        if (length > MaximumDocumentLength)
        {
            reason = "documentTooLarge";
            return false;
        }
        if (session.Text.Text(0, length, out var text) != 0 || text is null || text.Length != length) return false;
        token.ThrowIfCancellationRequested();
        reason = "swtSelectionUnavailable";
        if (session.Text.CaretOffset(out var caret) != 0 || session.Text.SelectionCount(out var count) != 0) return false;
        var start = 0;
        var end = 0;
        if (count == 1 && session.Text.Selection(0, out start, out end) != 0) return false;
        if (!TrySelection(length, caret, count, start, end, out var selection)) return false;
        state = new DBeaverSwtTextState(text, caret, selection, PhysicalCaretRectangle());
        reason = "";
        return true;
    }

    internal static CaretBounds? RectangleFromCorners(int left, int top, int right, int bottom)
    {
        var width = (long)right - left;
        var height = (long)bottom - top;
        return width is >= 0 and <= int.MaxValue && height is > 0 and <= int.MaxValue
            ? new CaretBounds(left, top, Math.Max(1, (int)width), (int)height) : null;
    }

    private double[]? PhysicalCaretRectangle()
    {
        var context = GetWindowDpiAwarenessContext(focus);
        if (context == 0) return null;
        var previous = SetThreadDpiAwarenessContext(context);
        if (previous == 0) return null;
        try
        {
            var thread = GetWindowThreadProcessId(window, out var windowProcess);
            var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
            if (windowProcess != processId || GetForegroundWindow() != window ||
                !GetGUIThreadInfo(thread, ref info) || info.Focus != focus || info.Caret != focus) return null;
            GetWindowThreadProcessId(info.Caret, out var caretProcess);
            if (caretProcess != processId) return null;
            var start = new Point { X = info.CaretLeft, Y = info.CaretTop };
            var end = new Point { X = info.CaretRight, Y = info.CaretBottom };
            // rcCaret uses its window's units. SWT's IA2 screen bounds can use a separate zoom.
            if (!ClientToScreen(info.Caret, ref start) || !ClientToScreen(info.Caret, ref end) ||
                !LogicalToPhysicalPointForPerMonitorDPI(info.Caret, ref start) ||
                !LogicalToPhysicalPointForPerMonitorDPI(info.Caret, ref end) ||
                RectangleFromCorners(start.X, start.Y, end.X, end.Y) is not { } bounds) return null;
            return [bounds.X, bounds.Y, bounds.Width, bounds.Height];
        }
        finally
        {
            SetThreadDpiAwarenessContext(previous);
        }
    }

    private sealed class Session(IAccessible accessible, IAccessibleText text) : IDisposable
    {
        internal IAccessible Accessible { get; } = accessible;
        internal IAccessibleText Text { get; } = text;
        public void Dispose()
        {
            Marshal.ReleaseComObject(Text);
            Marshal.ReleaseComObject(Accessible);
        }
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig] int QueryService(in Guid service, in Guid interfaceId, out nint result);
    }

    [ComImport, Guid("618736E0-3C3D-11CF-810C-00AA00389B71"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IAccessible
    {
        [return: MarshalAs(UnmanagedType.IDispatch)] object Parent();
        int ChildCount();
        [return: MarshalAs(UnmanagedType.IDispatch)] object Child([MarshalAs(UnmanagedType.Struct)] object id);
        [return: MarshalAs(UnmanagedType.BStr)] string? Name([MarshalAs(UnmanagedType.Struct)] object id);
        [return: MarshalAs(UnmanagedType.BStr)] string? Value([MarshalAs(UnmanagedType.Struct)] object id);
        [return: MarshalAs(UnmanagedType.BStr)] string? Description([MarshalAs(UnmanagedType.Struct)] object id);
        [return: MarshalAs(UnmanagedType.Struct)] object Role([MarshalAs(UnmanagedType.Struct)] object id);
        [return: MarshalAs(UnmanagedType.Struct)] object State([MarshalAs(UnmanagedType.Struct)] object id);
    }

    [ComImport, Guid("24FD2FFB-3AAD-4A08-8335-A3AD89C0FB4B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAccessibleText
    {
        [PreserveSig] int AddSelection(int start, int end);
        [PreserveSig] int Attributes(int offset, out int start, out int end, [MarshalAs(UnmanagedType.BStr)] out string? attributes);
        [PreserveSig] int CaretOffset(out int offset);
        [PreserveSig] int CharacterExtents(int offset, int coordinates, out int x, out int y, out int width, out int height);
        [PreserveSig] int SelectionCount(out int count);
        [PreserveSig] int OffsetAtPoint(int x, int y, int coordinates, out int offset);
        [PreserveSig] int Selection(int index, out int start, out int end);
        [PreserveSig] int Text(int start, int end, [MarshalAs(UnmanagedType.BStr)] out string? text);
        [PreserveSig] int TextBeforeOffset(int offset, int boundary, out int start, out int end, [MarshalAs(UnmanagedType.BStr)] out string? text);
        [PreserveSig] int TextAfterOffset(int offset, int boundary, out int start, out int end, [MarshalAs(UnmanagedType.BStr)] out string? text);
        [PreserveSig] int TextAtOffset(int offset, int boundary, out int start, out int end, [MarshalAs(UnmanagedType.BStr)] out string? text);
        [PreserveSig] int RemoveSelection(int index);
        [PreserveSig] int SetCaretOffset(int offset);
        [PreserveSig] int SetSelection(int index, int start, int end);
        [PreserveSig] int CharacterCount(out int count);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint Size, Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int CaretLeft, CaretTop, CaretRight, CaretBottom;
    }

    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(nint window, uint objectId, in Guid interfaceId,
        [MarshalAs(UnmanagedType.Interface)] out IAccessible? result);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder className, int capacity);
    [DllImport("user32.dll")] private static extern nint GetWindowDpiAwarenessContext(nint window);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ClientToScreen(nint window, ref Point point);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool LogicalToPhysicalPointForPerMonitorDPI(nint window, ref Point point);
}
