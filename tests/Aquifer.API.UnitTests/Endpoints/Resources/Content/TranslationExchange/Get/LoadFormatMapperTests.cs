using Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Get;

namespace Aquifer.API.UnitTests.Endpoints.Resources.Content.TranslationExchange.Get;

public sealed class LoadFormatMapperTests
{
    [Fact]
    public void Map_MapsLoadFormatFields()
    {
        var response = LoadFormatMapper.Map(
            contentId: 42,
            parentResourceCode: "TyndaleBibleDictionary",
            externalId: "aaron-rod",
            languageCode: "eng",
            displayName: "Aaron's Rod",
            englishLabel: "Aaron's Rod",
            tiptapJsonArrayString: """[{"tiptap":{"type":"doc","content":[]}}]""",
            wordCount: 12,
            version: 3,
            passages: [(1001001001, 1001001005)],
            verses: [1001001001],
            associatedResources: [("TyndaleBibleDictionary", "aaron")]);

        response.ContentId.Should().Be(42);
        response.ParentResourceCode.Should().Be("TyndaleBibleDictionary");
        response.ExternalId.Should().Be("aaron-rod");
        response.LanguageCode.Should().Be("eng");
        response.DisplayName.Should().Be("Aaron's Rod");
        response.EnglishLabel.Should().Be("Aaron's Rod");
        response.TiptapJsonArrayString.Should().Contain("tiptap");
        response.WordCount.Should().Be(12);
        response.Version.Should().Be(3);
        response.Passages.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new PassageDto { StartVerseId = 1001001001, EndVerseId = 1001001005 });
        response.Verses.Should().ContainSingle().Which.VerseId.Should().Be(1001001001);
        response.AssociatedResources.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(
                new AssociatedResourceDto
                {
                    ParentResourceCode = "TyndaleBibleDictionary",
                    ExternalId = "aaron",
                });
    }

    [Fact]
    public void Map_WhenExternalIdNull_FallsBackToContentId()
    {
        var response = LoadFormatMapper.Map(
            contentId: 99,
            parentResourceCode: "Code",
            externalId: null,
            languageCode: "fra",
            displayName: "Name",
            englishLabel: "Label",
            tiptapJsonArrayString: "[]",
            wordCount: null,
            version: 1,
            passages: [],
            verses: [],
            associatedResources: [("Code", null)]);

        response.ExternalId.Should().Be("99");
        response.AssociatedResources.Single().ExternalId.Should().BeEmpty();
    }
}
