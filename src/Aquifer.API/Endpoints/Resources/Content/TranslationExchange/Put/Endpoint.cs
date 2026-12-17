using System.Text;
using Aquifer.API.Configuration;
using Aquifer.API.Services;
using Aquifer.Common.Services.Caching;
using Aquifer.Common.Tiptap;
using Aquifer.Common.Utilities;
using Aquifer.Data;
using Aquifer.Data.Entities;
using Aquifer.Data.Services;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put;

public class Endpoint(
    AquiferDbContext dbContext,
    ICachingApiKeyService apiKeyService,
    IResourceHistoryService historyService,
    IOptions<ConfigurationOptions> configurationOptions,
    ITranslationExchangeServiceUserValidator serviceUserValidator) : Endpoint<Request, Response>
{
    public override void Configure()
    {
        Put("/resources/content/{BaseContentId}/translation-exchange");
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

        await serviceUserValidator.EnsureConfiguredAsync(ct);

        var serviceUserId = configurationOptions.Value.TranslationExchange!.ServiceUserId;
        var languageCode = request.LanguageCode.Trim().ToLowerInvariant();
        var language = await dbContext.Languages
            .AsNoTracking()
            .SingleOrDefaultAsync(l => l.ISO6393Code == languageCode, ct);
        if (language is null)
        {
            AddError(nameof(request.LanguageCode), $"Unknown language code `{languageCode}`");
            await SendErrorsAsync(cancellation: ct);
            return;
        }

        var baseContent = await dbContext.ResourceContents
            .AsTracking()
            .Where(x => x.Id == request.BaseContentId)
            .Include(x => x.Versions)
            .Include(x => x.Resource)
            .SingleOrDefaultAsync(ct);
        if (baseContent is null ||
            baseContent.MediaType != ResourceContentMediaType.Text ||
            !baseContent.Versions.Any(v => v.IsPublished))
        {
            await SendNotFoundAsync(ct);
            return;
        }

        var contentJson = TranslationExchangeHelpers.NormalizeTiptapJson(request.TiptapJsonArrayString);
        var contentSize = Encoding.UTF8.GetByteCount(contentJson);
        var wordCount = request.WordCount ??
            TiptapConverter.ConvertJsonToHtmlItems(contentJson).Sum(HtmlUtilities.GetWordCount);

        var translation = await ResolveTranslationAsync(baseContent, language.Id, ct);
        var draft = translation?.Versions.SingleOrDefault(v => v.IsDraft);
        var published = translation?.Versions.SingleOrDefault(v => v.IsPublished);

        if (draft is not null && TranslationExchangeHelpers.IsHumanOwnedDraft(draft, serviceUserId))
        {
            await SendAsync(
                new Response
                {
                    ContentId = translation!.Id,
                    VersionId = draft.Id,
                    As = request.As,
                    Unchanged = false,
                },
                StatusCodes.Status409Conflict,
                ct);
            return;
        }

        if (TryGetUnchangedResponse(request, translation, draft, published, contentJson, out var unchangedResponse))
        {
            await SendOkAsync(unchangedResponse!, ct);
            return;
        }

        draft = await UpsertDraftAsync(
            translation,
            draft,
            published,
            baseContent,
            language.Id,
            request.DisplayName,
            contentJson,
            contentSize,
            wordCount,
            serviceUserId,
            ct);

        translation ??= draft.ResourceContent;

        if (request.As == TranslationExchangeWriteMode.Published)
        {
            await dbContext.SaveChangesAsync(ct);
            await Helpers.PublishVersionAsync(
                dbContext,
                historyService,
                draft,
                serviceUserId,
                markComplete: true,
                ct);
            translation.ContentUpdated = DateTime.UtcNow;
        }

        await dbContext.SaveChangesAsync(ct);
        await SendOkAsync(
            new Response
            {
                ContentId = translation.Id,
                VersionId = draft.Id,
                As = request.As,
                Unchanged = false,
            },
            ct);
    }

    private async Task<ResourceContentEntity?> ResolveTranslationAsync(
        ResourceContentEntity baseContent,
        int languageId,
        CancellationToken ct)
    {
        return await dbContext.ResourceContents
            .AsTracking()
            .Include(x => x.Versions)
            .ThenInclude(v => v.ResourceContentVersionStatusHistories)
            .SingleOrDefaultAsync(
                x => x.ResourceId == baseContent.ResourceId &&
                    x.LanguageId == languageId &&
                    x.MediaType == ResourceContentMediaType.Text,
                ct);
    }

    private static bool TryGetUnchangedResponse(
        Request request,
        ResourceContentEntity? translation,
        ResourceContentVersionEntity? draft,
        ResourceContentVersionEntity? published,
        string contentJson,
        out Response? response)
    {
        response = null;
        if (translation is null)
        {
            return false;
        }

        if (request.As == TranslationExchangeWriteMode.Draft &&
            draft is not null &&
            TranslationExchangeHelpers.MatchesVersion(draft, request.DisplayName, contentJson))
        {
            response = new Response
            {
                ContentId = translation.Id,
                VersionId = draft.Id,
                As = request.As,
                Unchanged = true,
            };
            return true;
        }

        if (draft is null &&
            published is not null &&
            TranslationExchangeHelpers.MatchesVersion(published, request.DisplayName, contentJson) &&
            request.As is TranslationExchangeWriteMode.Draft or TranslationExchangeWriteMode.Published)
        {
            response = new Response
            {
                ContentId = translation.Id,
                VersionId = published.Id,
                As = request.As,
                Unchanged = true,
            };
            return true;
        }

        return false;
    }

    private async Task<ResourceContentVersionEntity> UpsertDraftAsync(
        ResourceContentEntity? translation,
        ResourceContentVersionEntity? draft,
        ResourceContentVersionEntity? published,
        ResourceContentEntity baseContent,
        int languageId,
        string displayName,
        string contentJson,
        int contentSize,
        int wordCount,
        int serviceUserId,
        CancellationToken ct)
    {
        if (translation is null)
        {
            var version = new ResourceContentVersionEntity
            {
                IsPublished = false,
                IsDraft = true,
                ReviewLevel = ResourceContentVersionReviewLevel.Professional,
                DisplayName = displayName,
                Content = contentJson,
                ContentSize = contentSize,
                WordCount = wordCount,
                SourceWordCount = baseContent.Versions.Single(v => v.IsPublished).WordCount,
                Version = 1,
            };
            translation = new ResourceContentEntity
            {
                SourceLanguageId = baseContent.LanguageId,
                LanguageId = languageId,
                ResourceId = baseContent.ResourceId,
                MediaType = ResourceContentMediaType.Text,
                Status = ResourceContentStatus.TranslationEditorReview,
                Trusted = true,
                ContentUpdated = DateTime.UtcNow,
                Versions = [version],
            };
            version.ResourceContent = translation;
            await dbContext.ResourceContents.AddAsync(translation, ct);
            await historyService.AddStatusHistoryAsync(
                version,
                translation.Status,
                serviceUserId,
                ct);
            return version;
        }

        if (draft is null)
        {
            var nextVersion = (translation.Versions.MaxBy(v => v.Version)?.Version ?? 0) + 1;
            draft = new ResourceContentVersionEntity
            {
                IsPublished = false,
                IsDraft = true,
                ReviewLevel = ResourceContentVersionReviewLevel.Professional,
                DisplayName = displayName,
                Content = contentJson,
                ContentSize = contentSize,
                WordCount = wordCount,
                SourceWordCount = published?.WordCount ?? wordCount,
                Version = nextVersion,
                ResourceContentId = translation.Id,
                ResourceContent = translation,
            };
            await dbContext.ResourceContentVersions.AddAsync(draft, ct);
            translation.Status = ResourceContentStatus.TranslationEditorReview;
            translation.ContentUpdated = DateTime.UtcNow;
            await historyService.AddStatusHistoryAsync(
                draft,
                translation.Status,
                serviceUserId,
                ct);
            return draft;
        }

        draft.DisplayName = displayName;
        draft.Content = contentJson;
        draft.ContentSize = contentSize;
        draft.WordCount = wordCount;
        translation.ContentUpdated = DateTime.UtcNow;
        return draft;
    }
}
