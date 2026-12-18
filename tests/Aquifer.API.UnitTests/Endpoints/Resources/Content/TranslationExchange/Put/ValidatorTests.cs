using Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put;
using FluentValidation.TestHelper;

namespace Aquifer.API.UnitTests.Endpoints.Resources.Content.TranslationExchange.Put;

public sealed class ValidatorTests
{
    private readonly Validator _validator = new();

    private static Request ValidRequest()
    {
        return new Request
        {
            BaseContentId = 1,
            LanguageCode = "fra",
            DisplayName = "Titre",
            TiptapJsonArrayString = """[{"tiptap":{"type":"doc","content":[]}}]""",
            WordCount = 10,
            As = TranslationExchangeWriteMode.Draft,
        };
    }

    [Fact]
    public void Validator_ValidRequest_ShouldPass()
    {
        _validator.TestValidate(ValidRequest()).ShouldNotHaveAnyValidationErrors();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validator_InvalidBaseContentId_ShouldFail(int baseContentId)
    {
        var request = ValidRequest();
        request.BaseContentId = baseContentId;
        _validator.TestValidate(request).ShouldHaveValidationErrorFor(x => x.BaseContentId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("fr")]
    [InlineData("fraa")]
    public void Validator_InvalidLanguageCode_ShouldFail(string languageCode)
    {
        var request = ValidRequest();
        request.LanguageCode = languageCode;
        _validator.TestValidate(request).ShouldHaveValidationErrorFor(x => x.LanguageCode);
    }

    [Fact]
    public void Validator_EmptyDisplayName_ShouldFail()
    {
        var request = ValidRequest();
        request.DisplayName = "";
        _validator.TestValidate(request).ShouldHaveValidationErrorFor(x => x.DisplayName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("""{"tiptap":{}}""")]
    public void Validator_InvalidTiptapJson_ShouldFail(string tiptap)
    {
        var request = ValidRequest();
        request.TiptapJsonArrayString = tiptap;
        _validator.TestValidate(request).ShouldHaveValidationErrorFor(x => x.TiptapJsonArrayString);
    }

    [Fact]
    public void Validator_NegativeWordCount_ShouldFail()
    {
        var request = ValidRequest();
        request.WordCount = -1;
        _validator.TestValidate(request).ShouldHaveValidationErrorFor(x => x.WordCount);
    }

    [Fact]
    public void Validator_AsNone_ShouldFail()
    {
        var request = ValidRequest();
        request.As = TranslationExchangeWriteMode.None;
        _validator.TestValidate(request).ShouldHaveValidationErrorFor(x => x.As);
    }
}
