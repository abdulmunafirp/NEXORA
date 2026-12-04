using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Sample;
using Nexora.Sample.Domain.SampleItems;

namespace Nexora.Sample.Application.SampleItems;

/// <summary>Creates a sample item and publishes <see cref="SampleItemCreatedV1"/> through the outbox.</summary>
/// <param name="Name">Unique item name.</param>
/// <param name="Description">Optional description.</param>
/// <param name="OrganizationUnitId">
/// Owning unit inside the active organisation (DataAccessScopes.md §1.3). It must be an active unit of the organisation
/// within the user's data scope; otherwise the save is refused with 403 <c>data_scope.denied</c> (audited).
/// </param>
public sealed record CreateSampleItem(string Name, string? Description, Guid OrganizationUnitId);

public sealed class CreateSampleItemValidator : AbstractValidator<CreateSampleItem>
{
    public CreateSampleItemValidator()
    {
        RuleFor(c => c.Name).NotEmpty().MaximumLength(SampleItem.NameMaxLength);
        RuleFor(c => c.Description).MaximumLength(SampleItem.DescriptionMaxLength);
        RuleFor(c => c.OrganizationUnitId).NotEmpty();
    }
}

public static class CreateSampleItemHandler
{
    /// <summary>
    /// Saves the item and the integration event in one transaction. The event is sent to RabbitMQ only after commit.
    /// The organisation is the token's active organisation; the data-scope write check runs at save.
    /// </summary>
    public static async Task<SampleItemDto> Handle(
        CreateSampleItem command,
        ISampleItemRepository repository,
        IIntegrationEventPublisher publisher,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var organizationId = currentUser.OrganizationId ?? throw new ForbiddenAccessException("The access token has no active organisation.");
        if (await repository.ExistsByNameAsync(command.Name.Trim(), cancellationToken))
        {
            throw new ConflictException("sample.name_duplicate", $"A sample item named '{command.Name.Trim()}' already exists.");
        }

        var item = SampleItem.Create(command.Name, command.Description, organizationId, command.OrganizationUnitId);
        repository.Add(item);

        await publisher.PublishAsync(new SampleItemCreatedV1(item.Id, item.Name)
        {
            UserId = currentUser.UserId,
            OrganizationId = organizationId,
        });
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return SampleItemDto.From(item);
    }
}
