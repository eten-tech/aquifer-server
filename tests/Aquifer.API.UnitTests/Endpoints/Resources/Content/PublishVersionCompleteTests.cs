using ContentHelpers = Aquifer.API.Endpoints.Resources.Content.Helpers;

namespace Aquifer.API.UnitTests.Endpoints.Resources.Content;

/// <summary>
/// Pins human publish CreateDraft behavior restored for GAI-11824:
/// Complete status + history only when not immediately creating a new draft.
/// </summary>
public sealed class PublishVersionCompleteTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ShouldMarkContentComplete_MatchesMasterCreateDraftBranch(
        bool createDraftAfterPublish,
        bool expectedMarkComplete)
    {
        ContentHelpers.ShouldMarkContentComplete(createDraftAfterPublish)
            .Should()
            .Be(expectedMarkComplete);
    }
}
