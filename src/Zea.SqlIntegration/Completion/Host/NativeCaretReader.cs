using System.Runtime.InteropServices;

namespace Zea.SqlIntegration.Completion;

internal sealed class NativeCaretReader : IDisposable
{
    private IAutomation? _automation;
    private bool _unavailable;
    private int? _lastError;

    public NativeCaret? Read(string editorRuntimeId, string text, CancellationToken cancellationToken)
    {
        if (_unavailable)
        {
            return null;
        }

        var owned = new HashSet<object>(ReferenceEqualityComparer.Instance);
        T Own<T>(T value) where T : class?
        {
            if (value is not null)
            {
                owned.Add(value);
            }

            return value;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            _automation ??= (IAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(
                new Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E"), true)!)!;
            var focused = _automation.GetFocusedElement();
            if (focused is null)
            {
                return null;
            }

            var element = Own(focused);
            var walker = Own(_automation.GetRawViewWalker());
            if (walker is null)
            {
                return null;
            }

            for (var depth = 0; depth < 18; depth++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var runtimeId = element.GetRuntimeId();
                if (runtimeId is null)
                {
                    return null;
                }

                if (RuntimeKey(runtimeId) == editorRuntimeId)
                {
                    var iid = typeof(ITextPattern2).GUID;
                    var pattern = Own(element.GetCurrentPatternAs(10024, in iid));
                    if (pattern is null)
                    {
                        return null;
                    }

                    var caret = Own(pattern.GetCaretRange(out var active));
                    if (caret is null || !active || caret.CompareEndpoints(0, caret, 1) != 0)
                    {
                        return null;
                    }

                    var document = Own(pattern.GetDocumentRange());
                    if (document is null || !string.Equals(ReadRangeText(document), text, StringComparison.Ordinal))
                    {
                        return null;
                    }

                    var prefix = Own(document.Clone());
                    if (prefix is null)
                    {
                        return null;
                    }

                    prefix.MoveEndpointByRange(1, caret, 0);
                    var prefixText = ReadRangeText(prefix);
                    if (!text.StartsWith(prefixText, StringComparison.Ordinal))
                    {
                        return null;
                    }

                    var suffix = Own(document.Clone());
                    if (suffix is null)
                    {
                        return null;
                    }

                    suffix.MoveEndpointByRange(0, caret, 1);
                    if (!text.AsSpan(prefixText.Length).SequenceEqual(ReadRangeText(suffix)))
                    {
                        return null;
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    return new NativeCaret(prefixText.Length, caret.GetBoundingRectangles() ?? []);
                }

                var parent = walker.GetParentElement(element);
                if (parent is null)
                {
                    return null;
                }

                element = Own(parent);
            }
        }
        catch (COMException error)
        {
            if (_lastError != error.HResult)
            {
                _lastError = error.HResult;
                SqlTrace.Log($"completion.host.caretPattern2Unavailable hresult=0x{error.HResult:X8}");
            }
        }
        catch (Exception error) when (error is TypeLoadException or InvalidCastException or NotSupportedException)
        {
            _unavailable = true;
            SqlTrace.Log($"completion.host.caretPattern2Unavailable exception={error.GetType().Name}");
        }
        finally
        {
            foreach (var value in owned)
            {
                Marshal.ReleaseComObject(value);
            }
        }

        return null;
    }

    public void Dispose()
    {
        if (_automation is not null)
        {
            Marshal.ReleaseComObject(_automation);
            _automation = null;
        }
    }

    internal static string RuntimeKey(int[] runtimeId) => string.Join(".", runtimeId);

    private static string ReadRangeText(ITextRange range) => UiaSqlText.Read(
        range.CompareEndpoints(0, range, 1) == 0,
        () => range.GetText(-1),
        () =>
        {
            var start = range.Clone() ?? throw new NotSupportedException("The UI Automation provider could not clone a text range.");
            try
            {
                start.MoveEndpointByRange(1, range, 0);
                return start.GetText(-1);
            }
            finally
            {
                Marshal.ReleaseComObject(start);
            }
        },
        candidate =>
        {
            var found = range.FindText(candidate, false, false);
            if (found is null)
            {
                return false;
            }

            try
            {
                return found.CompareEndpoints(0, range, 0) == 0 && found.CompareEndpoints(1, range, 1) == 0;
            }
            finally
            {
                Marshal.ReleaseComObject(found);
            }
        });

    internal sealed record NativeCaret(int Offset, double[] Rectangles);

    // The unused declarations retain the SDK vtable order. Managed UIA does not expose TextPattern2.
    [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAutomation
    {
        void CompareElements();
        void CompareRuntimeIds();
        void GetRootElement();
        void ElementFromHandle();
        void ElementFromPoint();
        IElement? GetFocusedElement();
        void GetRootElementBuildCache();
        void ElementFromHandleBuildCache();
        void ElementFromPointBuildCache();
        void GetFocusedElementBuildCache();
        void CreateTreeWalker();
        void GetControlViewWalker();
        void GetContentViewWalker();
        IWalker? GetRawViewWalker();
    }

    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IElement
    {
        void SetFocus();
        [return: MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_I4)]
        int[]? GetRuntimeId();
        void FindFirst();
        void FindAll();
        void FindFirstBuildCache();
        void FindAllBuildCache();
        void BuildUpdatedCache();
        void GetCurrentPropertyValue();
        void GetCurrentPropertyValueEx();
        void GetCachedPropertyValue();
        void GetCachedPropertyValueEx();
        ITextPattern2? GetCurrentPatternAs(int patternId, in Guid iid);
    }

    [ComImport, Guid("4042C624-389C-4AFC-A630-9DF854A541FC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWalker
    {
        IElement? GetParentElement(IElement element);
    }

    [ComImport, Guid("506A921A-FCC9-409F-B23B-37EB74106872"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITextPattern2
    {
        void RangeFromPoint();
        void RangeFromChild();
        void GetSelection();
        void GetVisibleRanges();
        ITextRange? GetDocumentRange();
        void GetSupportedTextSelection();
        void RangeFromAnnotation();
        ITextRange? GetCaretRange([MarshalAs(UnmanagedType.Bool)] out bool isActive);
    }

    [ComImport, Guid("A543CC6A-F4AE-494B-8239-C814481187A8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITextRange
    {
        ITextRange? Clone();
        void Compare();
        int CompareEndpoints(int endpoint, ITextRange range, int targetEndpoint);
        void ExpandToEnclosingUnit();
        void FindAttribute();
        ITextRange? FindText([MarshalAs(UnmanagedType.BStr)] string text,
            [MarshalAs(UnmanagedType.Bool)] bool backward, [MarshalAs(UnmanagedType.Bool)] bool ignoreCase);
        void GetAttributeValue();
        [return: MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_R8)]
        double[]? GetBoundingRectangles();
        void GetEnclosingElement();
        [return: MarshalAs(UnmanagedType.BStr)]
        string? GetText(int maximumLength);
        void Move();
        void MoveEndpointByUnit();
        void MoveEndpointByRange(int endpoint, ITextRange range, int targetEndpoint);
    }
}
