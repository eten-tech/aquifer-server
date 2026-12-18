using System.Text.Json;
using FastEndpoints;
using FluentValidation;

namespace Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put;

public class Validator : Validator<Request>
{
    public Validator()
    {
        RuleFor(x => x.BaseContentId).GreaterThan(0);
        RuleFor(x => x.LanguageCode)
            .NotEmpty()
            .Length(3);
        RuleFor(x => x.DisplayName).NotEmpty();
        RuleFor(x => x.TiptapJsonArrayString)
            .NotEmpty()
            .Must(BeValidJsonArray)
            .WithMessage("tiptapJsonArrayString must be a valid JSON array.");
        RuleFor(x => x.WordCount)
            .GreaterThanOrEqualTo(0)
            .When(x => x.WordCount.HasValue);
        RuleFor(x => x.As)
            .Must(asMode => asMode is TranslationExchangeWriteMode.Draft or TranslationExchangeWriteMode.Published)
            .WithMessage("as must be \"draft\" or \"published\"");
    }

    private static bool BeValidJsonArray(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.ValueKind == JsonValueKind.Array;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
