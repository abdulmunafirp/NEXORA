namespace Nexora.BuildingBlocks.Messaging;

/// <summary>Service-specific messaging settings passed to <c>AddNexoraMessaging</c>.</summary>
public sealed class NexoraMessagingSetup
{
    /// <summary>
    /// Integration event types whose listener processes one message at a time on each node
    /// (for example <c>AuditRecordedV1</c> in the Audit Service, AuditTrail.md §1.2).
    /// </summary>
    public ISet<Type> SequentialListeners { get; } = new HashSet<Type>();
}
