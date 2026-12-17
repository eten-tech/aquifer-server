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
        // Split metadata / published payload / associations into separate queries.
        // A single projection that pulls Content + collection navigations times out in CI.
        var header = await dbContext.ResourceContents
            .AsNoTracking()
            .Where(rc => rc.Id == request.ContentId && rc.MediaType == ResourceContentMediaType.Text)
            .Select(rc => new
            {
                rc.Id,
                rc.ResourceId,
                LanguageCode = rc.Language.ISO6393Code,
                rc.Resource.EnglishLabel,
                rc.Resource.ExternalId,
                ParentResourceCode = rc.Resource.ParentResource.Code,
            })
            .SingleOrDefaultAsync(ct);

        if (header is null)
        {
            await SendNotFoundAsync(ct);
            return;
        }

        var published = await dbContext.ResourceContentVersions
            .AsNoTracking()
            .Where(v => v.ResourceContentId == header.Id && v.IsPublished)
            .Select(v => new { v.DisplayName, v.Content, v.WordCount, v.Version })
            .SingleOrDefaultAsync(ct);

        if (published is null)
        {
            await SendNotFoundAsync(ct);
            return;
        }

        var verses = await dbContext.VerseResources
            .AsNoTracking()
            .Where(vr => vr.ResourceId == header.ResourceId)
            .Select(vr => vr.VerseId)
            .ToListAsync(ct);

        var passages = await dbContext.PassageResources
            .AsNoTracking()
            .Where(pr => pr.ResourceId == header.ResourceId)
            .Select(pr => new { pr.Passage.StartVerseId, pr.Passage.EndVerseId })
            .ToListAsync(ct);

        var associated = await dbContext.AssociatedResources
            .AsNoTracking()
            .Where(ar => ar.ResourceId == header.ResourceId)
            .Select(ar => new
            {
                ar.AssociatedResource.ExternalId,
                ParentCode = ar.AssociatedResource.ParentResource.Code,
            })
            .ToListAsync(ct);

        await SendOkAsync(
            LoadFormatMapper.Map(
                header.Id,
                header.ParentResourceCode,
                header.ExternalId,
                header.LanguageCode,
                published.DisplayName,
                header.EnglishLabel,
                published.Content,
                published.WordCount,
                published.Version,
                passages.Select(p => (p.StartVerseId, p.EndVerseId)),
                verses,
                associated.Select(a => (a.ParentCode, a.ExternalId))),
            ct);
    }
}
