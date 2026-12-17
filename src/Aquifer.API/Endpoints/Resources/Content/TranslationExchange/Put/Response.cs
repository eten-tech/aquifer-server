namespace Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put;

public class Response
{
    public int ContentId { get; set; }
    public int VersionId { get; set; }
    public required string As { get; set; }
    public bool Unchanged { get; set; }
}
