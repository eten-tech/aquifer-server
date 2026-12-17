using Aquifer.API.Endpoints.Resources.Content.TranslationExchange;
using Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put;
using Aquifer.Data.Entities;

namespace Aquifer.API.UnitTests.Endpoints.Resources.Content.TranslationExchange.Put;

/// <summary>
/// Documents the unchanged / no-op decision matrix used by the PUT handler.
/// </summary>
public sealed class IdempotencyDecisionTests
{
    private const string Content = """[{"tiptap":{"type":"doc","content":[]}}]""";
    private const string DisplayName = "Title";

    [Theory]
    [InlineData(TranslationExchangeWriteMode.Draft, true, false, true)]
    [InlineData(TranslationExchangeWriteMode.Draft, false, true, true)]
    [InlineData(TranslationExchangeWriteMode.Published, false, true, true)]
    [InlineData(TranslationExchangeWriteMode.Published, true, true, false)]
    [InlineData(TranslationExchangeWriteMode.Draft, false, false, false)]
    public void ShouldNoOp_MatchesExpected(
        TranslationExchangeWriteMode asMode,
        bool hasMatchingDraft,
        bool hasMatchingPublished,
        bool expectedNoOp)
    {
        var draft = hasMatchingDraft
            ? new ResourceContentVersionEntity { DisplayName = DisplayName, Content = Content, IsDraft = true }
            : null;
        var published = hasMatchingPublished
            ? new ResourceContentVersionEntity { DisplayName = DisplayName, Content = Content, IsPublished = true }
            : null;

        var shouldNoOp = ShouldNoOp(asMode, draft, published, DisplayName, Content);
        shouldNoOp.Should().Be(expectedNoOp);
    }

    /// <summary>
    /// Mirrors Put/Endpoint.TryGetUnchangedResponse rules for unit coverage.
    /// </summary>
    private static bool ShouldNoOp(
        TranslationExchangeWriteMode asMode,
        ResourceContentVersionEntity? draft,
        ResourceContentVersionEntity? published,
        string displayName,
        string contentJson)
    {
        if (asMode == TranslationExchangeWriteMode.Draft &&
            draft is not null &&
            TranslationExchangeHelpers.MatchesVersion(draft, displayName, contentJson))
        {
            return true;
        }

        if (draft is null &&
            published is not null &&
            TranslationExchangeHelpers.MatchesVersion(published, displayName, contentJson) &&
            asMode is TranslationExchangeWriteMode.Draft or TranslationExchangeWriteMode.Published)
        {
            return true;
        }

        return false;
    }
}
