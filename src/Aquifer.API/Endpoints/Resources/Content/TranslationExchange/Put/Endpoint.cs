using System.Text;
using Aquifer.API.Configuration;
using Aquifer.API.Services;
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
    IResourceHistoryService historyService,
    IOptions<ConfigurationOptions> configurationOptions,
    ITranslationExchangeServiceUserValidator serviceUserValidator) : Endpoint<Request, Response>
{
    public override void Configure()
    {
        Put("/resources/content/{BaseContentId}/translation-exchange");
        AllowAnonymous();
        PreProcessor<TranslationExchangeApiKeyPreProcessor<Request>>();
    }

    public override async Task HandleAsync(Request request, CancellationToken ct)
    {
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

        // Do not Include Versions — that loads every version's Content blob for the base article.
        var baseContent = await dbContext.ResourceContents
            .AsNoTracking()
            .Where(x => x.Id == request.BaseContentId && x.MediaType == ResourceContentMediaType.Text)
            .Select(x => new BaseContentInfo(
                x.Id,
                x.LanguageId,
                x.ResourceId,
                x.Versions.Any(v => v.IsPublished),
                x.Versions
                    .Where(v => v.IsPublished)
                    .Select(v => v.WordCount)
                    .FirstOrDefault()))
            .SingleOrDefaultAsync(ct);
        if (baseContent is null || !baseContent.HasPublished)
        {
            await SendNotFoundAsync(ct);
            return;
        }

        var contentJson = TranslationExchangeHelpers.NormalizeTiptapJson(request.TiptapJsonArrayString);
        var draftContent = new DraftContent(
            request.DisplayName,
            contentJson,
            Encoding.UTF8.GetByteCount(contentJson),
            request.WordCount ??
            TiptapConverter.ConvertJsonToHtmlItems(contentJson).Sum(HtmlUtilities.GetWordCount));

        var translation = await ResolveTranslationAsync(baseContent.ResourceId, language.Id, ct);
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

        var unchangedVersion = translation is null
            ? null
            : TranslationExchangeHelpers.FindUnchangedVersion(
                request.As,
                draft,
                published,
                draftContent.DisplayName,
                draftContent.ContentJson);
        if (unchangedVersion is not null)
        {
            await SendOkAsync(
                new Response
                {
                    ContentId = translation!.Id,
                    VersionId = unchangedVersion.Id,
                    As = request.As,
                    Unchanged = true,
                },
                ct);
            return;
        }

        draft = await UpsertDraftAsync(
            translation,
            draft,
            published,
            baseContent,
            language.Id,
            draftContent,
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
        int resourceId,
        int languageId,
        CancellationToken ct)
    {
        var translation = await dbContext.ResourceContents
            .AsTracking()
            .SingleOrDefaultAsync(
                x => x.ResourceId == resourceId &&
                    x.LanguageId == languageId &&
                    x.MediaType == ResourceContentMediaType.Text,
                ct);

        if (translation is null)
        {
            return null;
        }

        // Load only the open draft / published rows (plus status history for conflict checks).
        // Avoid pulling every historical version's Content blob.
        await dbContext.Entry(translation)
            .Collection(x => x.Versions)
            .Query()
            .Where(v => v.IsDraft || v.IsPublished)
            .Include(v => v.ResourceContentVersionStatusHistories)
            .LoadAsync(ct);

        return translation;
    }

    private async Task<ResourceContentVersionEntity> UpsertDraftAsync(
        ResourceContentEntity? translation,
        ResourceContentVersionEntity? draft,
        ResourceContentVersionEntity? published,
        BaseContentInfo baseContent,
        int languageId,
        DraftContent draftContent,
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
                DisplayName = draftContent.DisplayName,
                Content = draftContent.ContentJson,
                ContentSize = draftContent.ContentSize,
                WordCount = draftContent.WordCount,
                SourceWordCount = baseContent.PublishedWordCount,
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
            var maxVersion = await dbContext.ResourceContentVersions
                .Where(v => v.ResourceContentId == translation.Id)
                .MaxAsync(v => (int?)v.Version, ct) ?? 0;
            draft = new ResourceContentVersionEntity
            {
                IsPublished = false,
                IsDraft = true,
                ReviewLevel = ResourceContentVersionReviewLevel.Professional,
                DisplayName = draftContent.DisplayName,
                Content = draftContent.ContentJson,
                ContentSize = draftContent.ContentSize,
                WordCount = draftContent.WordCount,
                SourceWordCount = published?.WordCount ?? draftContent.WordCount,
                Version = maxVersion + 1,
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

        draft.DisplayName = draftContent.DisplayName;
        draft.Content = draftContent.ContentJson;
        draft.ContentSize = draftContent.ContentSize;
        draft.WordCount = draftContent.WordCount;
        translation.ContentUpdated = DateTime.UtcNow;
        return draft;
    }

    private sealed record BaseContentInfo(
        int Id,
        int LanguageId,
        int ResourceId,
        bool HasPublished,
        int? PublishedWordCount);

    private sealed record DraftContent(
        string DisplayName,
        string ContentJson,
        int ContentSize,
        int WordCount);
}
