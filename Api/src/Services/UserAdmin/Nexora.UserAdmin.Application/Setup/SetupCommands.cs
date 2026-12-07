using FluentValidation;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.Contracts.IntegrationEvents.Users;
using Nexora.UserAdmin.Application.Authorization;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Application.Users;
using Nexora.UserAdmin.Domain.Authorization;
using Nexora.UserAdmin.Domain.Organizations;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Application.Setup;

// One-time first-installation setup (TemporarySetupAccount.md, analysis D1-D6). Every command here is idempotent and
// does nothing on an installation that already has organisations or users, so existing installations are unaffected.

/// <summary>State of the first-time setup as seen by the caller.</summary>
/// <param name="Open">The setup account exists and has no organisation yet (the first organisation can be created).</param>
/// <param name="CallerIsSetupAccount">The caller is the temporary setup account.</param>
/// <param name="Completed">Setup finished and the temporary setup account was removed.</param>
public sealed record SetupStatusDto(bool Open, bool CallerIsSetupAccount, bool Completed);

/// <summary>Creates the temporary setup account on an empty installation (§3.1 A). Returns its id, or <c>null</c> when nothing was done.</summary>
public sealed record CreateTemporarySetupAccount(string Username, string Email, string FirstName, string LastName);

/// <summary>Setup status for the calling user.</summary>
public sealed record GetSetupStatus;

/// <summary>One organisation unit of the first-time setup form.</summary>
public sealed record SetupUnitInput(string Code, string Name, string? LegalName = null, string? RegistrationNumber = null, string? BaseCurrencyCode = null);

/// <summary>
/// Checks the first-organisation request of the setup account and works out what still has to be created (§3.1 C).
/// Reuses units created by an earlier, interrupted attempt with the same codes, so a retry is safe.
/// </summary>
public sealed record PlanSetupOrganization(SetupUnitInput Enterprise, SetupUnitInput Company);

/// <summary>What <see cref="PlanSetupOrganization"/> found: the unit types to use and the units that already exist.</summary>
public sealed record SetupOrganizationPlan(Guid RootTypeId, Guid CompanyTypeId, Guid? ExistingRootId, Guid? ExistingCompanyId);

/// <summary>Assigns the company to the setup account as its default organisation and grants System Administrator there (§3.1 C).</summary>
public sealed record AssignSetupAccountOrganization(Guid CompanyId);

/// <summary>Result of the first-organisation step.</summary>
public sealed record SetupOrganizationResult(Guid EnterpriseId, Guid CompanyId, Guid SetupAccountId);

/// <summary>Removes the temporary setup account once a permanent System Administrator is ready (§3.1 E). Returns whether it was removed.</summary>
public sealed record RetireTemporarySetupAccount;

public sealed class SetupUnitInputValidator : AbstractValidator<SetupUnitInput>
{
    public SetupUnitInputValidator()
    {
        RuleFor(u => u.Code).NotEmpty()
            .Must(code => OrganizationRules.IsValidCode(OrganizationRules.NormaliseCode(code)))
            .WithErrorCode("organization.code_invalid")
            .WithMessage("Code must be letters, digits, '-' or '_' (max 50).");
        RuleFor(u => u.Name).NotEmpty().MaximumLength(OrganizationRules.NameMaxLength);
        RuleFor(u => u.LegalName).MaximumLength(OrganizationRules.LegalNameMaxLength);
        RuleFor(u => u.RegistrationNumber).MaximumLength(OrganizationRules.RegistrationNumberMaxLength);
    }
}

public sealed class PlanSetupOrganizationValidator : AbstractValidator<PlanSetupOrganization>
{
    public PlanSetupOrganizationValidator()
    {
        RuleFor(c => c.Enterprise).NotNull().SetValidator(new SetupUnitInputValidator());
        RuleFor(c => c.Company).NotNull().SetValidator(new SetupUnitInputValidator());
        // One rule, so a missing and a malformed currency both carry the documented error code.
        RuleFor(c => c.Company.BaseCurrencyCode).Must(code => code is not null && code.Trim().Length == 3)
            .WithErrorCode("organization.currency_required")
            .WithMessage("The company needs a three-letter base currency.")
            .When(c => c.Company is not null);
        RuleFor(c => c.Company.Code)
            .Must((c, code) => !string.Equals(OrganizationRules.NormaliseCode(code), OrganizationRules.NormaliseCode(c.Enterprise.Code), StringComparison.OrdinalIgnoreCase))
            .WithErrorCode("setup.codes_equal")
            .WithMessage("The enterprise and the company need different codes.")
            .When(c => c.Company is not null && c.Enterprise is not null);
    }
}

public sealed class AssignSetupAccountOrganizationValidator : AbstractValidator<AssignSetupAccountOrganization>
{
    public AssignSetupAccountOrganizationValidator() => RuleFor(c => c.CompanyId).NotEmpty();
}

public static partial class CreateTemporarySetupAccountHandler
{
    public static async Task<Guid?> Handle(
        CreateTemporarySetupAccount command,
        ISetupRepository setup,
        IUserRepository users,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        ILogger<CreateTemporarySetupAccount> logger,
        CancellationToken cancellationToken)
    {
        // Once only (marker), and only on a completely empty installation.
        if (await setup.GetStateAsync(cancellationToken) is not null || !await setup.IsEmptyInstallationAsync(cancellationToken))
        {
            return null;
        }

        var user = User.CreateTemporarySetupAccount(command.Username, command.Email, command.FirstName, command.LastName);
        if (await users.UsernameExistsAsync(user.Username, cancellationToken))
        {
            throw new ConflictException("user.username_duplicate", $"Username '{user.Username}' is already taken.");
        }

        users.Add(user);
        setup.Add(SetupState.Start(user.Id, timeProvider.GetUtcNow()));
        await publisher.PublishAsync(new UserCreatedV1(
            user.Id, user.Username, user.Email, user.FirstName, user.LastName, user.DisplayName,
            DefaultOrganizationId: null, OrganizationIds: [], IsBootstrap: false, IsTemporarySetup: true));
        await audit.RecordAsync(
            new AuditEntry
            {
                Category = AuditCategories.UserAdministration,
                Action = "admin.setup.account-created",
                Summary = $"Temporary setup account '{user.Username}' created for the first-time setup.",
                EntityType = "User",
                EntityId = user.Id.ToString(),
                NewValues = new Dictionary<string, object?>
                {
                    ["username"] = user.Username,
                    ["email"] = user.Email,
                    ["temporarySetup"] = true,
                },
            },
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        LogCreated(logger, user.Username, user.Id);
        return user.Id;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Empty installation: temporary setup account {Username} ({UserId}) created. Sign in with it to create the first organisation and the permanent System Administrator; it is removed automatically afterwards.")]
    private static partial void LogCreated(ILogger logger, string username, Guid userId);
}

public static class GetSetupStatusHandler
{
    public static async Task<SetupStatusDto> Handle(GetSetupStatus query, ISetupRepository setup, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        var state = await setup.GetStateAsync(cancellationToken);
        var account = state is { IsCompleted: false } ? await setup.GetSetupAccountAsync(cancellationToken) : null;
        var open = account is { Active: true } && account.Organizations.Count == 0;
        var callerIsSetupAccount = account is not null && string.Equals(currentUser.UserId, account.Id.ToString(), StringComparison.OrdinalIgnoreCase);
        return new SetupStatusDto(open, callerIsSetupAccount, state?.IsCompleted == true);
    }
}

public static class PlanSetupOrganizationHandler
{
    public static async Task<SetupOrganizationPlan> Handle(
        PlanSetupOrganization command,
        ISetupRepository setup,
        IOrganizationRepository organizations,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        await SetupGuard.RequireOpenForCallerAsync(setup, currentUser, cancellationToken);

        var types = (await organizations.ListTypesAsync(cancellationToken)).Where(t => t.Active).ToList();
        var rootType = types.FirstOrDefault(t => t.IsRoot);
        var companyType = rootType is null ? null : types
            .Where(t => t.IsFinancialEntity && t.AllowedParents.Any(p => p.ParentTypeId == rootType.Id))
            .OrderBy(t => t.SortOrder)
            .FirstOrDefault();
        if (rootType is null || companyType is null)
        {
            throw new ConflictException("setup.unit_types_missing", "The organisation unit types needed for setup (a root type and a financial-entity type below it) are missing.");
        }

        var existingRoot = await organizations.GetUnitByCodeAsync(OrganizationRules.NormaliseCode(command.Enterprise.Code), cancellationToken);
        if (existingRoot is not null && (existingRoot.TypeId != rootType.Id || existingRoot.ParentId is not null || !existingRoot.Active))
        {
            throw new ConflictException("organization.code_duplicate", $"An organisation unit with code '{existingRoot.Code}' already exists.");
        }

        var existingCompany = await organizations.GetUnitByCodeAsync(OrganizationRules.NormaliseCode(command.Company.Code), cancellationToken);
        if (existingCompany is not null
            && (existingRoot is null || existingCompany.TypeId != companyType.Id || existingCompany.ParentId != existingRoot.Id || !existingCompany.Active))
        {
            throw new ConflictException("organization.code_duplicate", $"An organisation unit with code '{existingCompany.Code}' already exists.");
        }

        return new SetupOrganizationPlan(rootType.Id, companyType.Id, existingRoot?.Id, existingCompany?.Id);
    }
}

public static class AssignSetupAccountOrganizationHandler
{
    public static async Task<SetupOrganizationResult> Handle(
        AssignSetupAccountOrganization command,
        ISetupRepository setup,
        IUserRepository users,
        IOrganizationLookup organizations,
        IAuthorizationRepository authorization,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IPermissionCacheEvictor evictor,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var account = await SetupGuard.RequireOpenForCallerAsync(setup, currentUser, cancellationToken);
        var company = await organizations.FindByIdAsync(command.CompanyId, cancellationToken);
        if (company is not { Active: true, IsFinancialEntity: true })
        {
            RuleViolations.ThrowIfAny([RuleViolations.Violation("setup.company_invalid", "companyId", "The setup account can only be assigned to an active financial entity.")]);
        }

        var role = await authorization.GetRoleByCodeAsync(Role.SystemAdministratorCode, cancellationToken);
        if (role is not { Active: true })
        {
            throw new ConflictException("setup.role_missing", "The System Administrator role is missing or inactive.");
        }

        account.AssignFirstOrganization(company!.Id);
        users.Touch(account);
        authorization.Add(new UserRole(account.Id, role.Id, company.Id));

        var organizationIds = account.Organizations.Select(o => o.OrganizationId).ToList();
        await publisher.PublishAsync(new UserUpdatedV1(
            account.Id, account.Email, account.FirstName, account.LastName, account.DisplayName, account.DefaultOrganizationId, organizationIds)
        {
            OrganizationId = company.Id,
        });
        await publisher.PublishAsync(new UserRolesChangedV1(account.Id, company.Id) { OrganizationId = company.Id });
        await audit.RecordAsync(
            new AuditEntry
            {
                Category = AuditCategories.UserAdministration,
                Action = "admin.setup.organization-assigned",
                Summary = $"Temporary setup account '{account.Username}' assigned to {company.Code} with System Administrator.",
                EntityType = "User",
                EntityId = account.Id.ToString(),
                NewValues = new Dictionary<string, object?>
                {
                    ["defaultOrganizationId"] = company.Id,
                    ["organizationIds"] = organizationIds,
                    ["roles"] = new[] { role.Code },
                },
                OrganizationId = company.Id,
            },
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await evictor.EvictAsync([(account.Id, company.Id)], cancellationToken);
        return new SetupOrganizationResult(Guid.Empty, company.Id, account.Id);
    }
}

public static partial class RetireTemporarySetupAccountHandler
{
    public static async Task<bool> Handle(
        RetireTemporarySetupAccount command,
        ISetupRepository setup,
        IAuthorizationRepository authorization,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IPermissionCacheEvictor evictor,
        TimeProvider timeProvider,
        ILogger<RetireTemporarySetupAccount> logger,
        CancellationToken cancellationToken)
    {
        var state = await setup.GetStateAsync(cancellationToken);
        if (state is null || state.IsCompleted)
        {
            return false;
        }

        var account = await setup.GetSetupAccountAsync(cancellationToken);
        if (account is not null && !await setup.PermanentAdministratorReadyAsync(account.Id, cancellationToken))
        {
            LogKept(logger);
            return false;
        }

        var evict = new List<(Guid, Guid)>();
        if (account is not null)
        {
            evict.AddRange((await authorization.ListUserRolesAsync(account.Id, null, cancellationToken)).Select(r => (r.UserId, r.OrganizationId)).Distinct());
            setup.Remove(account);
            await publisher.PublishAsync(new UserRemovedV1(account.Id) { OrganizationId = account.DefaultOrganizationId });
            await audit.RecordAsync(
                new AuditEntry
                {
                    Category = AuditCategories.UserAdministration,
                    Action = "admin.setup.account-removed",
                    Summary = $"Temporary setup account '{account.Username}' removed: a permanent System Administrator is in place.",
                    EntityType = "User",
                    EntityId = account.Id.ToString(),
                    PreviousValues = new Dictionary<string, object?>
                    {
                        ["username"] = account.Username,
                        ["temporarySetup"] = true,
                        ["organizationIds"] = account.Organizations.Select(o => o.OrganizationId).ToList(),
                    },
                    OrganizationId = account.DefaultOrganizationId,
                },
                cancellationToken);
        }

        state.Complete(timeProvider.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (evict.Count > 0)
        {
            await evictor.EvictAsync(evict, cancellationToken);
        }

        LogRemoved(logger);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Temporary setup account kept: no permanent System Administrator has signed in yet.")]
    private static partial void LogKept(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "First-time setup completed: the temporary setup account was removed and will not be created again.")]
    private static partial void LogRemoved(ILogger logger);
}

/// <summary>Shared check: setup is open and the caller is the temporary setup account.</summary>
internal static class SetupGuard
{
    public static async Task<User> RequireOpenForCallerAsync(ISetupRepository setup, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        var state = await setup.GetStateAsync(cancellationToken);
        var account = state is { IsCompleted: false } ? await setup.GetSetupAccountAsync(cancellationToken) : null;
        if (account is null || !string.Equals(currentUser.UserId, account.Id.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new ForbiddenAccessException("Only the temporary setup account may use the setup endpoints.", "setup.forbidden");
        }

        if (!account.Active || account.Organizations.Count > 0)
        {
            throw new ConflictException("setup.closed", "The first organisation has already been set up.");
        }

        return account;
    }
}
