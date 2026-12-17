namespace Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Get;

/// <summary>
/// Load-format shaped response for Relay (ResourceItemToLoad fields + content id).
/// </summary>
public class Response
{
    public required string ParentResourceCode { get; set; }
    public required string ExternalId { get; set; }
    public required string LanguageCode { get; set; }
    public required string DisplayName { get; set; }
    public required string EnglishLabel { get; set; }
    public required string TiptapJsonArrayString { get; set; }
    public int? WordCount { get; set; }
    public string? MediaMetadataJson { get; set; }
    public int? MediaSize { get; set; }
    public string? ExternalVersion { get; set; }
    /// Published ResourceContentVersion.Version — Relay uses this as the
    /// source revision for continuous sync (GAI-11799).
    public int? Version { get; set; }
    public required List<PassageDto> Passages { get; set; }
    public required List<VerseDto> Verses { get; set; }
    public required List<AssociatedResourceDto> AssociatedResources { get; set; }
    public int ContentId { get; set; }
}

public class PassageDto
{
    public int StartVerseId { get; set; }
    public int EndVerseId { get; set; }
}

public class VerseDto
{
    public int VerseId { get; set; }
}

public class AssociatedResourceDto
{
    public required string ParentResourceCode { get; set; }
    public required string ExternalId { get; set; }
}
