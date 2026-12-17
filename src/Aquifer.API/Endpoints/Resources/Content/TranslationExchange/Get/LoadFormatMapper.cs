namespace Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Get;

/// <summary>
/// Maps Aquifer published content fields into Relay's ResourceItemToLoad shape.
/// </summary>
public static class LoadFormatMapper
{
    public static Response Map(
        int contentId,
        string parentResourceCode,
        string? externalId,
        string languageCode,
        string displayName,
        string englishLabel,
        string tiptapJsonArrayString,
        int? wordCount,
        int version,
        IEnumerable<(int StartVerseId, int EndVerseId)> passages,
        IEnumerable<int> verses,
        IEnumerable<(string ParentResourceCode, string? ExternalId)> associatedResources)
    {
        return new Response
        {
            ContentId = contentId,
            ParentResourceCode = parentResourceCode,
            ExternalId = externalId ?? contentId.ToString(),
            LanguageCode = languageCode,
            DisplayName = displayName,
            EnglishLabel = englishLabel,
            TiptapJsonArrayString = tiptapJsonArrayString,
            WordCount = wordCount,
            Version = version,
            Passages = passages
                .Select(p => new PassageDto { StartVerseId = p.StartVerseId, EndVerseId = p.EndVerseId })
                .ToList(),
            Verses = verses.Select(v => new VerseDto { VerseId = v }).ToList(),
            AssociatedResources = associatedResources
                .Select(a => new AssociatedResourceDto
                {
                    ParentResourceCode = a.ParentResourceCode,
                    ExternalId = a.ExternalId ?? string.Empty,
                })
                .ToList(),
        };
    }
}
