using System.Text.Json.Serialization;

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
    public TranslationExchangeWriteMode As { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TranslationExchangeWriteMode
{
    None = 0,

    [JsonStringEnumMemberName("draft")]
    Draft = 1,

    [JsonStringEnumMemberName("published")]
    Published = 2,
}
