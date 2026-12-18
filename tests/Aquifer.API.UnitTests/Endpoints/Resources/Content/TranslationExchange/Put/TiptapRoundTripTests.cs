using Aquifer.API.Endpoints.Resources.Content.TranslationExchange;
using Aquifer.Common.Tiptap;
using Aquifer.Common.Utilities;
using Aquifer.Data.Entities;
using ContentHelpers = Aquifer.API.Endpoints.Resources.Content.Helpers;

namespace Aquifer.API.UnitTests.Endpoints.Resources.Content.TranslationExchange.Put;

/// <summary>
/// Fixture-based round trip: normalize + publish sanitize must preserve text,
/// formatting, bibleReference, and resourceReference marks (GAI-11824 AC).
/// </summary>
public sealed class TiptapRoundTripTests
{
    // lang=json
    private const string TyndaleFixtureWithMarks =
        """[{"tiptap":{"type":"doc","content":[{"type":"heading","attrs":{"level":1},"content":[{"type":"text","text":"AARON’S ROD*"}]},{"type":"paragraph","attrs":{},"content":[{"type":"text","text":"Staff belonging to Moses’ brother, Aaron ("},{"type":"text","marks":[{"type":"bibleReference","attrs":{"verses":[{"startVerse":1004016001,"endVerse":1004016040}]}}],"text":"Nm 16:1-40"},{"type":"text","text":"). "},{"type":"text","marks":[{"type":"italic"}],"text":"See also"},{"type":"text","text":" "},{"type":"text","marks":[{"type":"resourceReference","attrs":{"resourceId":"1242","resourceType":"TyndaleBibleDictionary"}}],"text":"Aaron"},{"type":"text","text":"."}]}]}}]""";

    [Fact]
    public void NormalizeThenSanitize_PreservesTextFormattingAndReferenceMarks()
    {
        var normalized = TranslationExchangeHelpers.NormalizeTiptapJson(TyndaleFixtureWithMarks);
        var version = new ResourceContentVersionEntity { Content = normalized };

        ContentHelpers.SanitizeTiptapContent(version);

        var beforeHtml = TiptapConverter.ConvertJsonToHtmlItems(normalized);
        var afterHtml = TiptapConverter.ConvertJsonToHtmlItems(version.Content);
        afterHtml.Should().Equal(beforeHtml);

        // Serialize sanitized models again — structure must stay a stable JSON array.
        var reserialized = JsonUtilities.DefaultSerialize(TiptapConverter.DeserializeForPublish(version.Content));
        var reserializedHtml = TiptapConverter.ConvertJsonToHtmlItems(reserialized);
        reserializedHtml.Should().Equal(beforeHtml);

        var html = afterHtml.Single();
        html.Should().Contain("data-bnType=\"bibleReference\"");
        html.Should().Contain("data-bnType=\"resourceReference\"");
        html.Should().Contain("Nm 16:1-40");
        html.Should().Contain(">Aaron<");
        html.Should().Contain("<em>See also</em>");
        html.Should().Contain("AARON’S ROD*");
    }

    [Fact]
    public void ContentEquals_AfterNormalizeAndSanitize_StillMatches()
    {
        var normalized = TranslationExchangeHelpers.NormalizeTiptapJson(TyndaleFixtureWithMarks);
        var version = new ResourceContentVersionEntity { Content = normalized };
        ContentHelpers.SanitizeTiptapContent(version);

        TranslationExchangeHelpers.ContentEquals(normalized, version.Content).Should().BeTrue();
    }
}
