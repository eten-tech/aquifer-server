using Aquifer.API.Endpoints.Resources.Content.TranslationExchange;
using Aquifer.Data.Entities;

namespace Aquifer.API.UnitTests.Endpoints.Resources.Content.TranslationExchange.Put;

public sealed class TranslationExchangeHelpersTests
{
    private const int ServiceUserId = 100;

    [Fact]
    public void IsHumanOwnedDraft_WhenAssignedUser_ReturnsTrue()
    {
        var draft = new ResourceContentVersionEntity
        {
            AssignedUserId = 5,
            ResourceContentVersionStatusHistories = [],
        };

        TranslationExchangeHelpers.IsHumanOwnedDraft(draft, ServiceUserId).Should().BeTrue();
    }

    [Fact]
    public void IsHumanOwnedDraft_WhenAssignedReviewer_ReturnsTrue()
    {
        var draft = new ResourceContentVersionEntity
        {
            AssignedReviewerUserId = 7,
            ResourceContentVersionStatusHistories = [],
        };

        TranslationExchangeHelpers.IsHumanOwnedDraft(draft, ServiceUserId).Should().BeTrue();
    }

    [Fact]
    public void IsHumanOwnedDraft_WhenStatusHistoryFromOtherUser_ReturnsTrue()
    {
        var draft = new ResourceContentVersionEntity
        {
            ResourceContentVersionStatusHistories =
            [
                new ResourceContentVersionStatusHistoryEntity { ChangedByUserId = 42 },
            ],
        };

        TranslationExchangeHelpers.IsHumanOwnedDraft(draft, ServiceUserId).Should().BeTrue();
    }

    [Fact]
    public void IsHumanOwnedDraft_WhenOnlyServiceUserHistory_ReturnsFalse()
    {
        var draft = new ResourceContentVersionEntity
        {
            ResourceContentVersionStatusHistories =
            [
                new ResourceContentVersionStatusHistoryEntity { ChangedByUserId = ServiceUserId },
            ],
        };

        TranslationExchangeHelpers.IsHumanOwnedDraft(draft, ServiceUserId).Should().BeFalse();
    }

    [Fact]
    public void ContentEquals_IdenticalJson_ReturnsTrue()
    {
        const string json = """[{"tiptap":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hi"}]}]}}]""";
        TranslationExchangeHelpers.ContentEquals(json, json).Should().BeTrue();
    }

    [Fact]
    public void MatchesVersion_WhenDisplayNameAndContentMatch_ReturnsTrue()
    {
        var version = new ResourceContentVersionEntity
        {
            DisplayName = "Title",
            Content = """[{"tiptap":{"type":"doc","content":[]}}]""",
        };

        TranslationExchangeHelpers
            .MatchesVersion(version, "Title", """[{"tiptap":{"type":"doc","content":[]}}]""")
            .Should()
            .BeTrue();
    }

    [Fact]
    public void MatchesVersion_WhenDisplayNameDiffers_ReturnsFalse()
    {
        var version = new ResourceContentVersionEntity
        {
            DisplayName = "Title",
            Content = "[]",
        };

        TranslationExchangeHelpers.MatchesVersion(version, "Other", "[]").Should().BeFalse();
    }

    [Fact]
    public void NormalizeTiptapJson_ReSerializesForStableCompare()
    {
        var normalized = TranslationExchangeHelpers.NormalizeTiptapJson("""[ { "a": 1 } ]""");
        normalized.Should().Be("""[{"a":1}]""");
    }
}
