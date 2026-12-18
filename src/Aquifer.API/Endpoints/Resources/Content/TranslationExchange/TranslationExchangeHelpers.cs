using System.Text.Json;
using Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put;
using Aquifer.Common.Tiptap;
using Aquifer.Common.Utilities;
using Aquifer.Data.Entities;
using JavaScriptEngineSwitcher.Core;

namespace Aquifer.API.Endpoints.Resources.Content.TranslationExchange;

public static class TranslationExchangeHelpers
{
    public static bool IsHumanOwnedDraft(ResourceContentVersionEntity draft, int serviceUserId)
    {
        if (draft.AssignedUserId is not null || draft.AssignedReviewerUserId is not null)
        {
            return true;
        }

        return draft.ResourceContentVersionStatusHistories
            .Any(h => h.ChangedByUserId != serviceUserId);
    }

    public static string NormalizeTiptapJson(string raw)
    {
        var parsed = JsonUtilities.DefaultDeserialize<object>(raw);
        return JsonUtilities.DefaultSerialize(parsed);
    }

    public static bool ContentEquals(string existing, string incoming)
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
        catch (Exception ex) when (ex is JsonException or JsException)
        {
            return false;
        }
    }

    public static bool MatchesVersion(ResourceContentVersionEntity version, string displayName, string contentJson)
    {
        return version.DisplayName == displayName && ContentEquals(version.Content, contentJson);
    }

    /// <summary>
    /// Returns the version that makes a PUT a no-op, or null when a write is required.
    /// </summary>
    public static ResourceContentVersionEntity? FindUnchangedVersion(
        TranslationExchangeWriteMode mode,
        ResourceContentVersionEntity? draft,
        ResourceContentVersionEntity? published,
        string displayName,
        string contentJson)
    {
        if (mode == TranslationExchangeWriteMode.Draft &&
            draft is not null &&
            MatchesVersion(draft, displayName, contentJson))
        {
            return draft;
        }

        if (draft is null &&
            published is not null &&
            MatchesVersion(published, displayName, contentJson))
        {
            return published;
        }

        return null;
    }
}
