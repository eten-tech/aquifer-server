using System.Net;
using Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put;
using Aquifer.Common.Tiptap;
using FastEndpoints;
using FastEndpoints.Testing;
using GetEndpoint = Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Get.Endpoint;
using GetRequest = Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Get.Request;
using GetResponse = Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Get.Response;
using PutEndpoint = Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put.Endpoint;
using PutRequest = Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put.Request;
using PutResponse = Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put.Response;

namespace Aquifer.API.IntegrationTests.Endpoints.Resources.Content.TranslationExchange;

public sealed class EndpointTests(App _app) : TestBase<App>
{
    /// <summary>
    /// Published English Tyndale Bible Dictionary article used across Internal API integration tests.
    /// </summary>
    private const int PublishedEnglishContentId = 1890;

    [Fact]
    public async Task Get_NoApiKey_ShouldReturnUnauthorized()
    {
        var (response, _) = await _app.Client.GETAsync<GetEndpoint, GetRequest, GetResponse>(
            new GetRequest { ContentId = PublishedEnglishContentId });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_InternalApiKeyOnly_ShouldReturnUnauthorized()
    {
        var (response, _) = await _app.AnonymousClient.GETAsync<GetEndpoint, GetRequest, GetResponse>(
            new GetRequest { ContentId = PublishedEnglishContentId });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Put_InternalApiKeyOnly_ShouldReturnUnauthorized()
    {
        var (response, _) = await _app.AnonymousClient.PUTAsync<PutEndpoint, PutRequest, PutResponse>(
            new PutRequest
            {
                BaseContentId = PublishedEnglishContentId,
                LanguageCode = "fra",
                DisplayName = "Test",
                TiptapJsonArrayString = "[]",
                As = TranslationExchangeWriteMode.Draft,
            });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_WithTranslationExchangeKey_ShouldReturnOkLoadShape()
    {
        Assert.SkipWhen(_app.TranslationExchangeClient is null, "No TranslationExchange/All/Admin API key in database.");

        var (response, result) = await _app.TranslationExchangeClient!
            .GETAsync<GetEndpoint, GetRequest, GetResponse>(
                new GetRequest { ContentId = PublishedEnglishContentId });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        result.Should().NotBeNull();
        result!.ContentId.Should().Be(PublishedEnglishContentId);
        result.LanguageCode.Should().NotBeNullOrWhiteSpace();
        result.TiptapJsonArrayString.Should().NotBeNullOrWhiteSpace();
        result.ParentResourceCode.Should().NotBeNullOrWhiteSpace();
        result.DisplayName.Should().NotBeNullOrWhiteSpace();
        result.Version.Should().NotBeNull();
    }

    [Fact]
    public async Task Get_NonexistentContent_ShouldReturnNotFound()
    {
        Assert.SkipWhen(_app.TranslationExchangeClient is null, "No TranslationExchange/All/Admin API key in database.");

        var (response, _) = await _app.TranslationExchangeClient!
            .GETAsync<GetEndpoint, GetRequest, GetResponse>(
                new GetRequest { ContentId = int.MaxValue });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Put_InvalidTiptapJson_ShouldReturnBadRequest()
    {
        Assert.SkipWhen(_app.TranslationExchangeClient is null, "No TranslationExchange/All/Admin API key in database.");

        var response = await _app.TranslationExchangeClient!.PUTAsync<PutEndpoint, PutRequest>(
            new PutRequest
            {
                BaseContentId = PublishedEnglishContentId,
                LanguageCode = "fra",
                DisplayName = "Invalid",
                TiptapJsonArrayString = "not-json",
                As = TranslationExchangeWriteMode.Draft,
            });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task RoundTrip_GetPutPublishedGet_PreservesTiptapIncludingReferenceMarks()
    {
        Assert.SkipWhen(_app.TranslationExchangeClient is null, "No TranslationExchange/All/Admin API key in database.");

        var client = _app.TranslationExchangeClient!;
        var (getResponse, original) = await client.GETAsync<GetEndpoint, GetRequest, GetResponse>(
            new GetRequest { ContentId = PublishedEnglishContentId });
        getResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        original.Should().NotBeNull();

        // Use an uncommon ISO 639-3 code so we do not collide with human drafts in shared QA data.
        const string targetLanguage = "tzm";
        var putBody = new PutRequest
        {
            BaseContentId = PublishedEnglishContentId,
            LanguageCode = targetLanguage,
            DisplayName = original!.DisplayName + " (tzm exchange test)",
            TiptapJsonArrayString = original.TiptapJsonArrayString,
            WordCount = original.WordCount,
            As = TranslationExchangeWriteMode.Published,
        };

        var (putResponse, putResult) = await client.PUTAsync<PutEndpoint, PutRequest, PutResponse>(putBody);
        putResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        putResult.Should().NotBeNull();
        putResult!.Unchanged.Should().BeFalse();

        var (getAgainResponse, published) = await client.GETAsync<GetEndpoint, GetRequest, GetResponse>(
            new GetRequest { ContentId = putResult.ContentId });
        getAgainResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        published.Should().NotBeNull();

        var originalModels = TiptapConverter.DeserializeForPublish(original.TiptapJsonArrayString);
        var publishedModels = TiptapConverter.DeserializeForPublish(published!.TiptapJsonArrayString);
        publishedModels.Should().BeEquivalentTo(originalModels);

        var originalHtml = TiptapConverter.ConvertJsonToHtmlItems(original.TiptapJsonArrayString);
        var publishedHtml = TiptapConverter.ConvertJsonToHtmlItems(published.TiptapJsonArrayString);
        publishedHtml.Should().Equal(originalHtml);

        // Repeat published write is a no-op.
        var (repeatResponse, repeatResult) = await client.PUTAsync<PutEndpoint, PutRequest, PutResponse>(putBody);
        repeatResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        repeatResult!.Unchanged.Should().BeTrue();
        repeatResult.VersionId.Should().Be(putResult.VersionId);

        // Draft matching published with no open draft is also a no-op.
        putBody.As = TranslationExchangeWriteMode.Draft;
        var (draftMatchResponse, draftMatchResult) =
            await client.PUTAsync<PutEndpoint, PutRequest, PutResponse>(putBody);
        draftMatchResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        draftMatchResult!.Unchanged.Should().BeTrue();
    }

    [Fact]
    public async Task Put_DraftThenRepeat_IsUnchanged()
    {
        Assert.SkipWhen(_app.TranslationExchangeClient is null, "No TranslationExchange/All/Admin API key in database.");

        var client = _app.TranslationExchangeClient!;
        var (getResponse, original) = await client.GETAsync<GetEndpoint, GetRequest, GetResponse>(
            new GetRequest { ContentId = PublishedEnglishContentId });
        getResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        const string targetLanguage = "tmh";
        var putBody = new PutRequest
        {
            BaseContentId = PublishedEnglishContentId,
            LanguageCode = targetLanguage,
            DisplayName = "Exchange draft idempotency",
            TiptapJsonArrayString = original!.TiptapJsonArrayString,
            WordCount = original.WordCount,
            As = TranslationExchangeWriteMode.Draft,
        };

        var (firstResponse, firstResult) = await client.PUTAsync<PutEndpoint, PutRequest, PutResponse>(putBody);
        firstResponse.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Conflict);
        if (firstResponse.StatusCode == HttpStatusCode.Conflict)
        {
            return;
        }

        firstResult!.Unchanged.Should().BeFalse();

        var (secondResponse, secondResult) = await client.PUTAsync<PutEndpoint, PutRequest, PutResponse>(putBody);
        secondResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        secondResult!.Unchanged.Should().BeTrue();
        secondResult.VersionId.Should().Be(firstResult.VersionId);
    }
}
