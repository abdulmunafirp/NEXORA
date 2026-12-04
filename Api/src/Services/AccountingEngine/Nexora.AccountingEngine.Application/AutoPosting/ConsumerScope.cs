using Microsoft.Extensions.DependencyInjection;

namespace Nexora.AccountingEngine.Application.AutoPosting;

/// <summary>
/// The services of a scope opened outside a user request (message consumers, P2B-Q17). gRPC callers and the settings
/// reader use them when there is no HTTP context, so they need no <see cref="IServiceProvider"/> in their constructor
/// (Wolverine's generated handler code does not allow service location). Empty in request scopes.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ConsumerScope
{
    /// <summary>The scope's services, or <c>null</c> outside a scope opened by <see cref="ConsumerScopes.CreateConsumerScope"/>.</summary>
    public IServiceProvider? Services { get; private set; }

    /// <summary>The scope's services; a scope without a request that was not opened as a consumer scope is a programming error.</summary>
    public IServiceProvider Required => Services ?? throw new InvalidOperationException("No HTTP request and no consumer scope: open the scope with CreateConsumerScope().");

    internal void Attach(IServiceProvider services) => Services = services;
}

public static class ConsumerScopes
{
    /// <summary>A new scope whose <see cref="ConsumerScope"/> knows the scope's services.</summary>
    public static AsyncServiceScope CreateConsumerScope(this IServiceScopeFactory scopes)
    {
        var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ConsumerScope>().Attach(scope.ServiceProvider);
        return scope;
    }
}
