using Aquifer.Common.Services.Caching;
using Aquifer.Data;
using Aquifer.Data.Entities;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Get;

public class Endpoint(AquiferDbContext dbContext, ICachingApiKeyService apiKeyService)
    : Endpoint<Request, Response>
{
    public override void Configure()
    {
        Get("/resources/content/{ContentId}/translation-exchange");
        AllowAnonymous();
    }

    public override async Task HandleAsync(Request request, CancellationToken ct)
    {
        var apiKey = apiKeyService.CurrentApiKey;
        if (!apiKey.HasScope(ApiKeyScope.TranslationExchange))
        {
            await SendUnauthorizedAsync(ct);
            return;
        }

        var content = await dbContext.ResourceContents
            .AsNoTracking()
            .Where(rc => rc.Id == request.ContentId)
            .Select(rc => new
            {
                rc.Id,
                rc.MediaType,
                LanguageCode = rc.Language.ISO6393Code,
                rc.Resource.EnglishLabel,
                rc.Resource.ExternalId,
                ParentResourceCode = rc.Resource.ParentResource.Code,
                Published = rc.Versions
                    .Where(v => v.IsPublished)
                    .Select(v => new { v.DisplayName, v.Content, v.WordCount, v.Version })
                    .FirstOrDefault(),
                Verses = rc.Resource.VerseResources.Select(vr => vr.VerseId).ToList(),
                Passages = rc.Resource.PassageResources
                    .Select(pr => new { pr.Passage.StartVerseId, pr.Passage.EndVerseId })
                    .ToList(),
                Associated = rc.Resource.AssociatedResources
                    .Select(ar => new
                    {
                        ar.AssociatedResource.ExternalId,
                        ParentCode = ar.AssociatedResource.ParentResource.Code,
                    })
                    .ToList(),
            })
            .SingleOrDefaultAsync(ct);

        if (content?.Published is null || content.MediaType != ResourceContentMediaType.Text)
        {
            await SendNotFoundAsync(ct);
            return;
        }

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
                content.Passages.Select(p => (p.StartVerseId, p.EndVerseId)),
                content.Verses,
                content.Associated.Select(a => (a.ParentCode, a.ExternalId))),
            ct);
    }
}
