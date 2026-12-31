using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.Runs;

namespace Nexora.Reporting.Infrastructure.Projections;

/// <summary>
/// In-memory holds of the Development rebuild pause (one Reporting instance in the runtime tests). The pause polls, so a
/// hold placed while the run is already pausing still keeps it before the swap.
/// </summary>
public sealed class RebuildTestHold(IOptions<ReportingOptions> options, TimeProvider time) : IRebuildTestHold
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    private readonly ConcurrentDictionary<Guid, bool> holds = new();

    /// <inheritdoc />
    public bool Enabled => options.Value.Testing.RebuildPauseSeconds > 0;

    /// <inheritdoc />
    public void Hold(Guid runId) => holds[runId] = true;

    /// <inheritdoc />
    public void Release(Guid runId)
    {
        if (holds.ContainsKey(runId))
        {
            holds[runId] = false;
        }
    }

    /// <inheritdoc />
    public async Task PauseAsync(Guid runId, CancellationToken cancellationToken)
    {
        var testing = options.Value.Testing;
        var start = time.GetUtcNow();
        var pauseEnd = start.AddSeconds(testing.RebuildPauseSeconds);
        var holdEnd = start.AddSeconds(testing.RebuildHoldSeconds);
        try
        {
            while (true)
            {
                var now = time.GetUtcNow();
                var held = holds.TryGetValue(runId, out var active);
                if (held ? !active || now >= holdEnd : now >= pauseEnd)
                {
                    return;
                }

                await Task.Delay(PollInterval, time, cancellationToken);
            }
        }
        finally
        {
            holds.TryRemove(runId, out _);
        }
    }
}
