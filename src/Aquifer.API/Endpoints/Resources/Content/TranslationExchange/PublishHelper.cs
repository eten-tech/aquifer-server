using Aquifer.Data;
using Aquifer.Data.Entities;
using Aquifer.Data.Services;
using Microsoft.EntityFrameworkCore;

namespace Aquifer.API.Endpoints.Resources.Content.TranslationExchange;

/// <summary>
/// Shared publish core for human Publish and Relay translation-exchange (GAI-11824).
/// </summary>
public static class PublishHelper
{
    public static async Task PublishVersionAsync(
        AquiferDbContext dbContext,
        IResourceHistoryService historyService,
        ResourceContentVersionEntity version,
        int actingUserId,
        CancellationToken ct)
    {
        var contentId = version.ResourceContentId;
        var (_, currentlyPublishedVersion, _) =
            await Helpers.GetResourceContentVersionsAsync(contentId, dbContext, ct);

        if (currentlyPublishedVersion is not null && currentlyPublishedVersion.Id != version.Id)
        {
            currentlyPublishedVersion.IsPublished = false;
        }

        version.IsDraft = false;
        version.IsPublished = true;
        Helpers.SanitizeTiptapContent(version);

        if (version.AssignedUserId is not null)
        {
            await historyService.AddSnapshotHistoryAsync(
                version,
                version.AssignedUserId,
                version.ResourceContent.Status,
                ct);
            version.AssignedUserId = null;
            await historyService.AddAssignedUserHistoryAsync(version, null, actingUserId, ct);
        }

        var resourceContent = await dbContext.ResourceContents
                .AsTracking()
                .FirstOrDefaultAsync(x => x.Id == contentId, ct) ??
            throw new InvalidOperationException($"ResourceContent {contentId} not found.");
        resourceContent.Status = ResourceContentStatus.Complete;
        resourceContent.ContentUpdated = DateTime.UtcNow;

        await historyService.AddStatusHistoryAsync(version, ResourceContentStatus.Complete, actingUserId, ct);
    }
}
