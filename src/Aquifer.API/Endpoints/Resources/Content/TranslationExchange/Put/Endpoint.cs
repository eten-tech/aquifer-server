using System.Text;
using Aquifer.API.Configuration;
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
    IOptions<ConfigurationOptions> configurationOptions) : Endpoint<Request, Response>
{
    public override void Configure()
    {
        Put("/resources/content/{BaseContentId}/translation-exchange");
        AllowAnonymous();
    }

    public override async Task HandleAsync(Request request, CancellationToken ct)
    {
        var apiKey = apiKeyService.CurrentApiKey;
        if (!apiKey.HasScope(ApiKeyScope.TranslationExchange) &&
            !apiKey.HasScope(ApiKeyScope.InternalApi))
        {
            await SendUnauthorizedAsync(ct);
            return;
        }

        var asMode = request.As.Trim().ToLowerInvariant();
        if (asMode is not ("draft" or "published"))
        {
            AddError(nameof(request.As), "as must be \"draft\" or \"published\"");
            await SendErrorsAsync(cancellation: ct);
            return;
        }

        var serviceUserId = configurationOptions.Value.TranslationExchange?.ServiceUserId
            ?? throw new InvalidOperationException(
                "TranslationExchange:ServiceUserId is not configured.");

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

        var contentJson = NormalizeTiptapJson(request.TiptapJsonArrayString);
        var contentSize = Encoding.UTF8.GetByteCount(contentJson);
        var wordCount = request.WordCount ??
            TiptapConverter.ConvertJsonToHtmlItems(contentJson).Sum(HtmlUtilities.GetWordCount);

        var translation = await dbContext.ResourceContents
            .AsTracking()
            .Include(x => x.Versions)
            .SingleOrDefaultAsync(
                x => x.ResourceId == baseContent.ResourceId && x.LanguageId == language.Id,
                ct);

        if (translation is null)
        {
            var version = new ResourceContentVersionEntity
            {
                IsPublished = false,
                IsDraft = true,
                ReviewLevel = ResourceContentVersionReviewLevel.Professional,
                DisplayName = request.DisplayName,
                Content = contentJson,
                ContentSize = contentSize,
                WordCount = wordCount,
                SourceWordCount = baseContent.Versions.Single(v => v.IsPublished).WordCount,
                Version = 1,
            };
            translation = new ResourceContentEntity
            {
                SourceLanguageId = baseContent.LanguageId,
                LanguageId = language.Id,
                ResourceId = baseContent.ResourceId,
                MediaType = ResourceContentMediaType.Text,
                Status = ResourceContentStatus.TranslationEditorReview,
                Trusted = true,
                ContentUpdated = DateTime.UtcNow,
                Versions = [version],
            };
            await dbContext.ResourceContents.AddAsync(translation, ct);
            await historyService.AddStatusHistoryAsync(
                version,
                translation.Status,
                serviceUserId,
                ct);

            if (asMode == "published")
            {
                await dbContext.SaveChangesAsync(ct);
                await PublishHelper.PublishVersionAsync(
                    dbContext,
                    historyService,
                    version,
                    serviceUserId,
                    ct);
            }

            await dbContext.SaveChangesAsync(ct);
            await SendOkAsync(
                new Response
                {
                    ContentId = translation.Id,
                    VersionId = version.Id,
                    As = asMode,
                    Unchanged = false,
                },
                ct);
            return;
        }

        var draft = translation.Versions.SingleOrDefault(v => v.IsDraft);
        var published = translation.Versions.SingleOrDefault(v => v.IsPublished);

        // Idempotent: same content as current draft or published → no-op.
        if (draft is not null &&
            draft.DisplayName == request.DisplayName &&
            ContentEquals(draft.Content, contentJson) &&
            asMode == "draft")
        {
            await SendOkAsync(
                new Response
                {
                    ContentId = translation.Id,
                    VersionId = draft.Id,
                    As = asMode,
                    Unchanged = true,
                },
                ct);
            return;
        }

        if (published is not null &&
            draft is null &&
            published.DisplayName == request.DisplayName &&
            ContentEquals(published.Content, contentJson) &&
            asMode == "published")
        {
            await SendOkAsync(
                new Response
                {
                    ContentId = translation.Id,
                    VersionId = published.Id,
                    As = asMode,
                    Unchanged = true,
                },
                ct);
            return;
        }

        if (draft is null)
        {
            var nextVersion = (translation.Versions.MaxBy(v => v.Version)?.Version ?? 0) + 1;
            draft = new ResourceContentVersionEntity
            {
                IsPublished = false,
                IsDraft = true,
                ReviewLevel = ResourceContentVersionReviewLevel.Professional,
                DisplayName = request.DisplayName,
                Content = contentJson,
                ContentSize = contentSize,
                WordCount = wordCount,
                SourceWordCount = published?.WordCount ?? wordCount,
                Version = nextVersion,
                ResourceContentId = translation.Id,
            };
            await dbContext.ResourceContentVersions.AddAsync(draft, ct);
            translation.Status = ResourceContentStatus.TranslationEditorReview;
            translation.ContentUpdated = DateTime.UtcNow;
            await historyService.AddStatusHistoryAsync(
                draft,
                translation.Status,
                serviceUserId,
                ct);
        }
        else
        {
            draft.DisplayName = request.DisplayName;
            draft.Content = contentJson;
            draft.ContentSize = contentSize;
            draft.WordCount = wordCount;
            translation.ContentUpdated = DateTime.UtcNow;
        }

        if (asMode == "published")
        {
            await dbContext.SaveChangesAsync(ct);
            await PublishHelper.PublishVersionAsync(
                dbContext,
                historyService,
                draft,
                serviceUserId,
                ct);
        }

        await dbContext.SaveChangesAsync(ct);
        await SendOkAsync(
            new Response
            {
                ContentId = translation.Id,
                VersionId = draft.Id,
                As = asMode,
                Unchanged = false,
            },
            ct);
    }

    private static string NormalizeTiptapJson(string raw)
    {
        // Accept already-serialized tip-tap arrays; re-serialize for stable compare.
        var parsed = JsonUtilities.DefaultDeserialize<object>(raw);
        return JsonUtilities.DefaultSerialize(parsed);
    }

    private static bool ContentEquals(string existing, string incoming)
    {
        if (existing == incoming)
        {
            return true;
        }

        try
        {
            var existingHtml = TiptapConverter.ConvertJsonToHtmlItems(existing);
            var incomingHtml = TiptapConverter.ConvertJsonToHtmlItems(incoming);
            return existingHtml.SequenceEqual(incomingHtml);
        }
        catch
        {
            return false;
        }
    }
}
