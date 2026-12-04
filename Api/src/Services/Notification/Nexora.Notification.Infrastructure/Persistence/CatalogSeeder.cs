using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Notification.Application;
using Nexora.Notification.Domain;
using Nexora.Notification.Infrastructure.Directory;

namespace Nexora.Notification.Infrastructure.Persistence;

/// <summary>
/// Refreshes the notification types and the <b>global</b> templates from the catalogue file after the migrations
/// (Notifications.md §1.1–§1.2, N4): the file is the source of the global texts; company overrides are never touched.
/// Every template is validated against its type before anything is written – an invalid file stops the start.
/// </summary>
internal sealed partial class CatalogSeeder(CatalogLocation location, TimeProvider time, ILogger<CatalogSeeder> logger) : IDataSeeder<NotificationDbContext>
{
    public int Order => 1;

    public async Task SeedAsync(NotificationDbContext context, CancellationToken cancellationToken)
    {
        var file = CatalogFile.Load(location.Path);
        var types = await context.NotificationTypes.ToDictionaryAsync(t => t.Code, cancellationToken);
        var templates = await context.Templates.Where(t => t.OrganizationId == null).ToListAsync(cancellationToken);
        var sort = 0;
        int typeChanges = 0, templateChanges = 0;
        foreach (var entry in file.Types)
        {
            sort += 10;
            var sample = System.Text.Json.JsonSerializer.Serialize(entry.SampleModel);
            if (!types.TryGetValue(entry.Code, out var type))
            {
                type = new NotificationType(entry.Code, entry.Category, entry.Title, entry.Channels, entry.Mandatory, entry.Placeholders, entry.DefaultLink, sample, sort, entry.RedactAfterSend);
                context.NotificationTypes.Add(type);
                typeChanges++;
            }
            else if (type.Apply(entry.Category, entry.Title, entry.Channels, entry.Mandatory, entry.Placeholders, entry.DefaultLink, sample, sort, entry.RedactAfterSend))
            {
                typeChanges++;
            }

            foreach (var channel in entry.Channels)
            {
                var seed = entry.Templates.GetValueOrDefault(channel) ?? throw new InvalidOperationException($"Catalogue type '{entry.Code}' has no {channel} template.");
                var text = new TemplateText(seed.Subject, seed.Title, seed.BodyText, seed.BodyHtml);
                TemplateRenderer.Validate(type, channel, text);
                var existing = templates.FirstOrDefault(t => t.TypeCode == entry.Code && t.Channel == channel);
                if (existing is null)
                {
                    context.Templates.Add(NotificationTemplate.Global(entry.Code, channel, text, time.GetUtcNow()));
                    templateChanges++;
                }
                else if (existing.Text != text)
                {
                    existing.Set(text, time.GetUtcNow(), "system:seed");
                    templateChanges++;
                }
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        LogSeeded(logger, file.Types.Count, typeChanges, templateChanges);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Notification catalogue: {Types} type(s); {TypeChanges} type and {TemplateChanges} global template change(s) applied.")]
    private static partial void LogSeeded(ILogger logger, int types, int typeChanges, int templateChanges);
}
