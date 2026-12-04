namespace Nexora.BuildingBlocks.Messaging;

/// <summary>Messaging settings (section <c>Messaging</c>).</summary>
public sealed class MessagingOptions
{
    public const string SectionName = "Messaging";

    private static readonly int[] DefaultCooldownRetryDelaysMilliseconds = [100, 500, 1000];
    private static readonly int[] DefaultScheduledRetryDelaysSeconds = [5, 30, 120, 600];

    /// <summary>PostgreSQL schema that holds the Wolverine inbox, outbox and dead-letter tables.</summary>
    public string DurabilitySchema { get; set; } = "wolverine";

    /// <summary>
    /// How Wolverine loads handler code. <see cref="MessagingCodeGeneration.Static"/> (default, production) uses code
    /// pre-generated at build time with <c>codegen write</c>; <see cref="MessagingCodeGeneration.Dynamic"/>
    /// (Development) compiles it at startup with Roslyn.
    /// </summary>
    public MessagingCodeGeneration CodeGeneration { get; set; } = MessagingCodeGeneration.Static;

    /// <summary>
    /// Immediate in-memory retries (with cooldown) for transient failures, in milliseconds.
    /// Defaults to 100, 500, 1000 when not configured.
    /// </summary>
    public int[]? CooldownRetryDelaysMilliseconds { get; set; }

    /// <summary>
    /// Scheduled (durable) retries after the cooldown retries are exhausted, in seconds.
    /// After the last one the message moves to the dead-letter queue. Defaults to 5, 30, 120, 600.
    /// </summary>
    public int[]? ScheduledRetryDelaysSeconds { get; set; }

    internal TimeSpan[] CooldownDelays =>
        (CooldownRetryDelaysMilliseconds is { Length: > 0 } values ? values : DefaultCooldownRetryDelaysMilliseconds)
            .Select(ms => TimeSpan.FromMilliseconds(ms))
            .ToArray();

    internal TimeSpan[] ScheduledDelays =>
        (ScheduledRetryDelaysSeconds is { Length: > 0 } values ? values : DefaultScheduledRetryDelaysSeconds)
            .Select(seconds => TimeSpan.FromSeconds(seconds))
            .ToArray();
}
