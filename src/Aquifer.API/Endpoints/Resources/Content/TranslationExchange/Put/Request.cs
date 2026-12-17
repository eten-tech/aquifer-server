namespace Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put;

public class Request
{
    public int BaseContentId { get; set; }
    public required string LanguageCode { get; set; }
    public required string DisplayName { get; set; }
    public required string TiptapJsonArrayString { get; set; }
    public int? WordCount { get; set; }

    /// <summary>
    /// Required: <c>draft</c> or <c>published</c>.
    /// </summary>
    public required string As { get; set; }
}
