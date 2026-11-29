namespace Zea.SqlIntegration.Completion;

public readonly record struct CaretBounds(int X, int Y, int Width, int Height);

public sealed record SqlNativeCompletionProof(nint Window, uint ProcessId, nint FocusWindow)
{
    internal Guid HostId { get; init; }
}

public sealed record SqlEditorSnapshot(nint Window, uint ProcessId, string EditorIdentity,
    string Text, int CaretOffset, int SelectionStart, int SelectionLength, string Dialect,
    CaretBounds CaretBounds, string? DatabaseHint, string? SchemaHint = null, string? ServerHint = null, int? PortHint = null,
    string? PrincipalHint = null)
{
    internal Guid HostId { get; init; }
    public nint FocusWindow { get; internal init; }
    public bool SupportsNativeCompletionControl { get; internal init; }
}

public enum CompletionApplyOutcome
{
    Applied, Stale, Unsupported, Cancelled, InputFailed
}
