using Aquifer.API.Common;
using Aquifer.API.Services;
using Aquifer.Common.Messages.Publishers;
using Aquifer.Data;
using Aquifer.Data.Services;
using FastEndpoints;

namespace Aquifer.API.Endpoints.Resources.Content.Publish;

public class Endpoint(
    AquiferDbContext dbContext,
    IUserService userService,
    ITranslationMessagePublisher translationMessagePublisher,
    IResourceHistoryService historyService) : Endpoint<Request>
{
    public override void Configure()
    {
        Post("/resources/content/{ContentId}/publish", "/resources/content/publish");
        Permissions(PermissionName.PublishContent);
    }

    public override async Task HandleAsync(Request request, CancellationToken ct)
    {
        if (!await userService.ValidateNonNullUserIdAsync(request.AssignedUserId, ct))
        {
            ThrowError(Helpers.InvalidUserIdResponse);
        }

        var contentIds = request.ContentId is not null ? [(int)request.ContentId] : request.ContentIds!;

        foreach (var contentId in contentIds)
        {
            var (mostRecentContentVersion, _, currentDraftVersion) =
                await Helpers.GetResourceContentVersionsAsync(contentId, dbContext, ct);

            if (mostRecentContentVersion is null)
            {
                ThrowError(Helpers.NoResourceFoundForContentIdResponse);
            }

            if (request.CreateDraft && currentDraftVersion is not null)
            {
                ThrowError(Helpers.DraftAlreadyExistsResponse);
            }

            var user = await userService.GetUserFromJwtAsync(ct);
            await Helpers.PublishVersionAsync(
                dbContext,
                historyService,
                mostRecentContentVersion,
                user.Id,
                markComplete: Helpers.ShouldMarkContentComplete(request.CreateDraft),
                ct);

            if (request.CreateDraft)
            {
                // create draft of published version
                await Helpers.CreateNewDraftAsync(
                    dbContext,
                    translationMessagePublisher,
                    contentId,
                    request.AssignedUserId,
                    mostRecentContentVersion,
                    true,
                    userService,
                    user,
                    historyService,
                    ct);
            }
        }

        await dbContext.SaveChangesAsync(ct);
        await SendNoContentAsync(ct);
    }
}
