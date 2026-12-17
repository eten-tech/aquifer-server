using Aquifer.Data;
using Aquifer.Data.Entities;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Get;

public class Endpoint(AquiferDbContext dbContext) : Endpoint<Request, Response>
{
    public override void Configure()
    {
        Get("/resources/content/{ContentId}/translation-exchange");
        AllowAnonymous();
        PreProcessor<TranslationExchangeApiKeyPreProcessor<Request>>();
    }

    public override async Task HandleAsync(Request request, CancellationToken ct)
    {
        // Keep the published payload query narrow; verses/passages/associations
        // are loaded separately to avoid a cartesian explosion / SQL timeout.
        var content = await dbContext.ResourceContents
            .AsNoTracking()
            .Where(rc => rc.Id == request.ContentId)
            .Select(rc => new
            {
                rc.Id,
                rc.ResourceId,
                rc.MediaType,
                LanguageCode = rc.Language.ISO6393Code,
                rc.Resource.EnglishLabel,
                rc.Resource.ExternalId,
                ParentResourceCode = rc.Resource.ParentResource.Code,
                Published = rc.Versions
                    .Where(v => v.IsPublished)
                    .Select(v => new { v.DisplayName, v.Content, v.WordCount, v.Version })
                    .FirstOrDefault(),
            })
            .SingleOrDefaultAsync(ct);

        if (content?.Published is null || content.MediaType != ResourceContentMediaType.Text)
        {
            await SendNotFoundAsync(ct);
            return;
        }

        var verses = await dbContext.VerseResources
            .AsNoTracking()
            .Where(vr => vr.ResourceId == content.ResourceId)
            .Select(vr => vr.VerseId)
            .ToListAsync(ct);

        var passages = await dbContext.PassageResources
            .AsNoTracking()
            .Where(pr => pr.ResourceId == content.ResourceId)
            .Select(pr => new { pr.Passage.StartVerseId, pr.Passage.EndVerseId })
            .ToListAsync(ct);

        var associated = await dbContext.AssociatedResources
            .AsNoTracking()
            .Where(ar => ar.ResourceId == content.ResourceId)
            .Select(ar => new
            {
                ar.AssociatedResource.ExternalId,
                ParentCode = ar.AssociatedResource.ParentResource.Code,
            })
            .ToListAsync(ct);

        await SendOkAsync(
            LoadFormatMapper.Map(
                content.Id,
                content.ParentResourceCode,
                content.ExternalId,
                content.LanguageCode,
                content.Published.DisplayName,
                content.EnglishLabel,
                content.Published.Content,
                content.Published.WordCount,
                content.Published.Version,
                passages.Select(p => (p.StartVerseId, p.EndVerseId)),
                verses,
                associated.Select(a => (a.ParentCode, a.ExternalId))),
            ct);
    }
}
