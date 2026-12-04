namespace Nexora.BuildingBlocks.Application.Abstractions;

/// <summary>
/// The actor of work done without a user (message consumers such as automatic posting, P2B-Q17), e.g.
/// <c>system:accounting-events</c>. Audit fields (<c>created_by</c> / <c>modified_by</c>) use it when there is no
/// signed-in user; a user always takes precedence. Flows with the async context until the handle is disposed.
/// </summary>
public static class SystemActor
{
    private static readonly AsyncLocal<string?> Ambient = new();

    /// <summary>The innermost active system actor, or <c>null</c>.</summary>
    public static string? Current => Ambient.Value;

    public static IDisposable Enter(string actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        var previous = Ambient.Value;
        Ambient.Value = actor;
        return new Restore(previous);
    }

    private sealed class Restore(string? previous) : IDisposable
    {
        public void Dispose() => Ambient.Value = previous;
    }
}
