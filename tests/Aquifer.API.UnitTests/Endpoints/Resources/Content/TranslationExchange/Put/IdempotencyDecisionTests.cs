using Aquifer.API.Endpoints.Resources.Content.TranslationExchange;
using Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put;
using Aquifer.Data.Entities;

namespace Aquifer.API.UnitTests.Endpoints.Resources.Content.TranslationExchange.Put;

/// <summary>
/// Covers <see cref="TranslationExchangeHelpers.FindUnchangedVersion"/> decision matrix.
/// </summary>
public sealed class IdempotencyDecisionTests
{
    private const string Content = """[{"tiptap":{"type":"doc","content":[]}}]""";
    private const string OtherContent = """[{"tiptap":{"type":"doc","content":[{"type":"paragraph"}]}}]""";
    private const string DisplayName = "Title";

    [Theory]
    [InlineData(TranslationExchangeWriteMode.Draft, true, false, true)]
    [InlineData(TranslationExchangeWriteMode.Draft, false, true, true)]
    [InlineData(TranslationExchangeWriteMode.Published, false, true, true)]
    [InlineData(TranslationExchangeWriteMode.Published, true, true, false)]
    [InlineData(TranslationExchangeWriteMode.Draft, false, false, false)]
    public void FindUnchangedVersion_MatchesExpected(
        TranslationExchangeWriteMode asMode,
        bool hasMatchingDraft,
        bool hasMatchingPublished,
        bool expectedNoOp)
    {
        var draft = hasMatchingDraft
            ? new ResourceContentVersionEntity { Id = 11, DisplayName = DisplayName, Content = Content, IsDraft = true }
            : null;
        var published = hasMatchingPublished
            ? new ResourceContentVersionEntity { Id = 22, DisplayName = DisplayName, Content = Content, IsPublished = true }
            : null;

        var unchanged = TranslationExchangeHelpers.FindUnchangedVersion(
            asMode,
            draft,
            published,
            DisplayName,
            Content);

        if (expectedNoOp)
        {
            unchanged.Should().NotBeNull();
            if (hasMatchingDraft && asMode == TranslationExchangeWriteMode.Draft)
            {
                unchanged!.Id.Should().Be(11);
            }
            else
            {
                unchanged!.Id.Should().Be(22);
            }
        }
        else
        {
            unchanged.Should().BeNull();
        }
    }

    [Fact]
    public void FindUnchangedVersion_DraftDiffers_ReturnsNull()
    {
        var draft = new ResourceContentVersionEntity
        {
            Id = 11,
            DisplayName = DisplayName,
            Content = OtherContent,
            IsDraft = true,
        };

        TranslationExchangeHelpers
            .FindUnchangedVersion(
                TranslationExchangeWriteMode.Draft,
                draft,
                published: null,
                DisplayName,
                Content)
            .Should()
            .BeNull();
    }

    [Fact]
    public void FindUnchangedVersion_PublishedMode_WithMatchingDraft_ReturnsNull()
    {
        var draft = new ResourceContentVersionEntity
        {
            Id = 11,
            DisplayName = DisplayName,
            Content = Content,
            IsDraft = true,
        };
        var published = new ResourceContentVersionEntity
        {
            Id = 22,
            DisplayName = DisplayName,
            Content = Content,
            IsPublished = true,
        };

        TranslationExchangeHelpers
            .FindUnchangedVersion(
                TranslationExchangeWriteMode.Published,
                draft,
                published,
                DisplayName,
                Content)
            .Should()
            .BeNull();
    }
}
