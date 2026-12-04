using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.BuildingBlocks.Application.Exceptions;

/// <summary>
/// Classifies expected business outcomes: validation, business-rule, not-found, conflict and access failures (including
/// a data-scope denial, 403 <c>data_scope.denied</c>). They are answered with a 4xx response, are never retried, and are
/// not logged as errors.
/// </summary>
public static class BusinessFailures
{
    public static bool IsBusinessFailure(Exception exception) => exception is
        ValidationException
        or DomainException
        or NotFoundException
        or ConflictException
        or ForbiddenAccessException
        or DataScopeDeniedException;
}
