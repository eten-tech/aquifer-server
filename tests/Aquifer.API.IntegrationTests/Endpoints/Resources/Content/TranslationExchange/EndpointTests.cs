using System.Net;
using Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put;
using Aquifer.Common.Tiptap;
using FastEndpoints;
using FastEndpoints.Testing;
using GetEndpoint = Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Get.Endpoint;
using GetRequest = Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Get.Request;
using GetResponse = Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Get.Response;
using PublishEndpoint = Aquifer.API.Endpoints.Resources.Content.Publish.Endpoint;
using PublishRequest = Aquifer.API.Endpoints.Resources.Content.Publish.Request;
using PutEndpoint = Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put.Endpoint;
using PutRequest = Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put.Request;
using PutResponse = Aquifer.API.Endpoints.Resources.Content.TranslationExchange.Put.Response;

namespace Aquifer.API.IntegrationTests.Endpoints.Resources.Content.TranslationExchange;

public sealed class EndpointTests(App _app) : TestBase<App>
{
    /// <summary>
    /// Published English Tyndale Bible Dictionary article used as a translation base.
    /// </summary>
    private const int PublishedEnglishContentId = 1890;

    // Parallel tests must not claim the same unused language.
    private static readonly SemaphoreSlim s_languageGate = new(1, 1);
    private static Queue<string>? s_unusedLanguageCodes;

    // Small fixture with bibleReference + resourceReference marks (avoids GETting the large 1890 blob).
    // lang=json
    private const string FixtureTiptap =
        """[{"tiptap":{"type":"doc","content":[{"type":"paragraph","attrs":{},"content":[{"type":"text","text":"Hello ("},{"type":"text","marks":[{"type":"bibleReference","attrs":{"verses":[{"startVerse":1004016001,"endVerse":1004016040}]}}],"text":"Nm 16:1-40"},{"type":"text","text":"). See "},{"type":"text","marks":[{"type":"resourceReference","attrs":{"resourceId":"1242","resourceType":"TyndaleBibleDictionary"}}],"text":"Aaron"},{"type":"text","text":"."}]}]}}]""";

    private async Task<string> TakeUnusedTargetLanguageAsync()
    {
        await s_languageGate.WaitAsync();
        try
        {
            if (s_unusedLanguageCodes is null || s_unusedLanguageCodes.Count == 0)
            {
                var codes = await _app.GetUnusedTranslationTargetLanguageCodesAsync(PublishedEnglishContentId, 8);
                s_unusedLanguageCodes = new Queue<string>(codes);
            }

            return s_unusedLanguageCodes.Dequeue();
        }
        finally
        {
            s_languageGate.Release();
        }
    }

    private static string TestDisplayName(string suffix)
    {
        return $"{App.TestTranslationDisplayNamePrefix}{suffix}";
    }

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
                DisplayName = TestDisplayName("auth"),
                TiptapJsonArrayString = "[]",
                As = TranslationExchangeWriteMode.Draft,
            });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_WithTranslationExchangeKey_ShouldReturnOkLoadShape()
    {
        Assert.SkipWhen(_app.TranslationExchangeClient is null, "No TranslationExchange/All/Admin API key in database.");

        var client = _app.TranslationExchangeClient!;
        var targetLanguage = await TakeUnusedTargetLanguageAsync();
        try
        {
            var (putResponse, putResult) = await client.PUTAsync<PutEndpoint, PutRequest, PutResponse>(
                new PutRequest
                {
                    BaseContentId = PublishedEnglishContentId,
                    LanguageCode = targetLanguage,
                    DisplayName = TestDisplayName("get shape fixture"),
                    TiptapJsonArrayString = FixtureTiptap,
                    As = TranslationExchangeWriteMode.Published,
                });
            putResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            putResult.Should().NotBeNull();

            var (response, result) = await client.GETAsync<GetEndpoint, GetRequest, GetResponse>(
                new GetRequest { ContentId = putResult!.ContentId });

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            result.Should().NotBeNull();
            result!.ContentId.Should().Be(putResult.ContentId);
            result.LanguageCode.Should().Be(targetLanguage);
            result.TiptapJsonArrayString.Should().NotBeNullOrWhiteSpace();
            result.ParentResourceCode.Should().NotBeNullOrWhiteSpace();
            result.DisplayName.Should().Be(TestDisplayName("get shape fixture"));
            result.Version.Should().NotBeNull();
        }
        finally
        {
            await _app.DeleteTestTranslationAsync(
                PublishedEnglishContentId,
                targetLanguage,
                TestContext.Current.CancellationToken);
        }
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
                DisplayName = TestDisplayName("invalid"),
                TiptapJsonArrayString = "not-json",
                As = TranslationExchangeWriteMode.Draft,
            });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task RoundTrip_PutPublishedGet_PreservesTiptapIncludingReferenceMarks()
    {
        Assert.SkipWhen(_app.TranslationExchangeClient is null, "No TranslationExchange/All/Admin API key in database.");

        var client = _app.TranslationExchangeClient!;
        var targetLanguage = await TakeUnusedTargetLanguageAsync();
        try
        {
            var putBody = new PutRequest
            {
                BaseContentId = PublishedEnglishContentId,
                LanguageCode = targetLanguage,
                DisplayName = TestDisplayName($"round-trip fixture ({targetLanguage})"),
                TiptapJsonArrayString = FixtureTiptap,
                As = TranslationExchangeWriteMode.Published,
            };

            var (putResponse, putResult) = await client.PUTAsync<PutEndpoint, PutRequest, PutResponse>(putBody);
            putResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            putResult.Should().NotBeNull();

            var (getResponse, published) = await client.GETAsync<GetEndpoint, GetRequest, GetResponse>(
                new GetRequest { ContentId = putResult!.ContentId });
            getResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            published.Should().NotBeNull();

            var expectedHtml = TiptapConverter.ConvertJsonToHtmlItems(FixtureTiptap);
            var publishedHtml = TiptapConverter.ConvertJsonToHtmlItems(published!.TiptapJsonArrayString);
            publishedHtml.Should().Equal(expectedHtml);
            publishedHtml.Single().Should().Contain("data-bnType=\"bibleReference\"");
            publishedHtml.Single().Should().Contain("data-bnType=\"resourceReference\"");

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
        finally
        {
            await _app.DeleteTestTranslationAsync(
                PublishedEnglishContentId,
                targetLanguage,
                TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Put_DraftThenRepeat_IsUnchanged()
    {
        Assert.SkipWhen(_app.TranslationExchangeClient is null, "No TranslationExchange/All/Admin API key in database.");

        var client = _app.TranslationExchangeClient!;
        var targetLanguage = await TakeUnusedTargetLanguageAsync();
        try
        {
            var putBody = new PutRequest
            {
                BaseContentId = PublishedEnglishContentId,
                LanguageCode = targetLanguage,
                DisplayName = TestDisplayName("draft idempotency"),
                TiptapJsonArrayString = FixtureTiptap,
                As = TranslationExchangeWriteMode.Draft,
            };

            var (firstResponse, firstResult) = await client.PUTAsync<PutEndpoint, PutRequest, PutResponse>(putBody);
            firstResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            firstResult!.Unchanged.Should().BeFalse();

            var (secondResponse, secondResult) = await client.PUTAsync<PutEndpoint, PutRequest, PutResponse>(putBody);
            secondResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            secondResult!.Unchanged.Should().BeTrue();
            secondResult.VersionId.Should().Be(firstResult.VersionId);
        }
        finally
        {
            await _app.DeleteTestTranslationAsync(
                PublishedEnglishContentId,
                targetLanguage,
                TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// Pins human publish with CreateDraft=true: must not write a second Complete history row
    /// (master behavior restored after the shared PublishHelper extract).
    /// </summary>
    [Fact]
    public async Task Publish_CreateDraftTrue_DoesNotAddCompleteHistoryRow()
    {
        Assert.SkipWhen(_app.TranslationExchangeClient is null, "No TranslationExchange/All/Admin API key in database.");

        var client = _app.TranslationExchangeClient!;
        var targetLanguage = await TakeUnusedTargetLanguageAsync();
        try
        {
            var (putResponse, putResult) = await client.PUTAsync<PutEndpoint, PutRequest, PutResponse>(
                new PutRequest
                {
                    BaseContentId = PublishedEnglishContentId,
                    LanguageCode = targetLanguage,
                    DisplayName = TestDisplayName("publish create-draft guard"),
                    TiptapJsonArrayString = FixtureTiptap,
                    As = TranslationExchangeWriteMode.Published,
                });
            putResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            putResult.Should().NotBeNull();

            var completeBefore = await _app.CountCompleteStatusHistoryAsync(
                putResult!.VersionId,
                TestContext.Current.CancellationToken);
            completeBefore.Should().Be(1);

            var publishResponse = await _app.PublisherClient.POSTAsync<PublishEndpoint, PublishRequest>(
                new PublishRequest
                {
                    ContentId = putResult.ContentId,
                    CreateDraft = true,
                });
            publishResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var completeAfter = await _app.CountCompleteStatusHistoryAsync(
                putResult.VersionId,
                TestContext.Current.CancellationToken);
            completeAfter.Should().Be(1);

            // Tear down also removes the draft CreateDraft opened on the published version.
            // DeleteTestTranslationAsync removes the whole ResourceContent (all versions).
        }
        finally
        {
            await _app.DeleteTestTranslationAsync(
                PublishedEnglishContentId,
                targetLanguage,
                TestContext.Current.CancellationToken);
        }
    }
}
