using FluentValidation;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;

namespace Nexora.Sample.Application.SampleItems;

/// <summary>Returns one sample item.</summary>
public sealed record GetSampleItem(Guid Id);

/// <summary>Returns a page of sample items, newest first.</summary>
public sealed record ListSampleItems(int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed class GetSampleItemValidator : AbstractValidator<GetSampleItem>
{
    public GetSampleItemValidator()
    {
        RuleFor(q => q.Id).NotEmpty();
    }
}

public sealed class ListSampleItemsValidator : AbstractValidator<ListSampleItems>
{
    public ListSampleItemsValidator()
    {
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
    }
}

public static class GetSampleItemHandler
{
    public static async Task<SampleItemDto> Handle(
        GetSampleItem query,
        ISampleItemRepository repository,
        CancellationToken cancellationToken)
    {
        var item = await repository.GetByIdAsync(query.Id, cancellationToken)
            ?? throw new NotFoundException("Sample item", query.Id);
        return SampleItemDto.From(item);
    }
}

public static class ListSampleItemsHandler
{
    public static Task<PagedResult<SampleItemDto>> Handle(
        ListSampleItems query,
        ISampleItemRepository repository,
        CancellationToken cancellationToken) =>
        repository.ListAsync(query.PageNumber, query.PageSize, cancellationToken);
}
