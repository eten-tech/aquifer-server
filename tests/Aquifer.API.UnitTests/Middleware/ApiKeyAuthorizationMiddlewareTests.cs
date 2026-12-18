using Aquifer.Common.Middleware;
using Aquifer.Common.Services.Caching;
using Aquifer.Data.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Aquifer.API.UnitTests.Middleware;

public sealed class ApiKeyAuthorizationMiddlewareTests
{
    private static ApiKeyAuthorizationMiddlewareOptions CreateOptions()
    {
        return new ApiKeyAuthorizationMiddlewareOptions
        {
            Scope = ApiKeyScope.InternalApi,
            RouteScopeOverrides =
            [
                new RouteScopeOverride
                {
                    Matches = path =>
                    {
                        var value = path.Value;
                        return value is not null &&
                            value.StartsWith("/resources/content/", StringComparison.OrdinalIgnoreCase) &&
                            value.EndsWith("/translation-exchange", StringComparison.OrdinalIgnoreCase);
                    },
                    Scope = ApiKeyScope.TranslationExchange,
                },
            ],
        };
    }

    [Theory]
    [InlineData(ApiKeyScope.TranslationExchange, StatusCodes.Status200OK)]
    [InlineData(ApiKeyScope.All, StatusCodes.Status200OK)]
    [InlineData(ApiKeyScope.Admin, StatusCodes.Status200OK)]
    [InlineData(ApiKeyScope.InternalApi, StatusCodes.Status401Unauthorized)]
    [InlineData(ApiKeyScope.PublicApi, StatusCodes.Status401Unauthorized)]
    public async Task InvokeAsync_TranslationExchangeRoute_RequiresTranslationExchangeScope(
        ApiKeyScope keyScope,
        int expectedStatus)
    {
        var context = CreateContext("/resources/content/123/translation-exchange", "test-key");
        var middleware = new ApiKeyAuthorizationMiddleware(_ => Task.CompletedTask, Options.Create(CreateOptions()));
        var apiKeyService = new FakeCachingApiKeyService(new ApiKey(1, "test-key", keyScope, null));

        await middleware.InvokeAsync(context, apiKeyService);

        context.Response.StatusCode.Should().Be(expectedStatus);
    }

    [Fact]
    public async Task InvokeAsync_TranslationExchangeRoute_MissingKey_Returns401()
    {
        var context = CreateContext("/resources/content/123/translation-exchange", apiKey: null);
        var middleware = new ApiKeyAuthorizationMiddleware(_ => Task.CompletedTask, Options.Create(CreateOptions()));
        var apiKeyService = new FakeCachingApiKeyService(null);

        await middleware.InvokeAsync(context, apiKeyService);

        context.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }

    [Fact]
    public async Task InvokeAsync_OtherRoute_UsesInternalApiScope()
    {
        var context = CreateContext("/resources/content/123", "test-key");
        var nextCalled = false;
        var middleware = new ApiKeyAuthorizationMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            Options.Create(CreateOptions()));
        var apiKeyService = new FakeCachingApiKeyService(new ApiKey(1, "test-key", ApiKeyScope.InternalApi, null));

        await middleware.InvokeAsync(context, apiKeyService);

        nextCalled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task InvokeAsync_OtherRoute_TranslationExchangeKey_Returns401()
    {
        var context = CreateContext("/resources/content/123", "test-key");
        var middleware = new ApiKeyAuthorizationMiddleware(_ => Task.CompletedTask, Options.Create(CreateOptions()));
        var apiKeyService = new FakeCachingApiKeyService(new ApiKey(1, "test-key", ApiKeyScope.TranslationExchange, null));

        await middleware.InvokeAsync(context, apiKeyService);

        context.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }

    private static DefaultHttpContext CreateContext(string path, string? apiKey)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        if (apiKey is not null)
        {
            context.Request.Headers["api-key"] = apiKey;
        }

        return context;
    }

    private sealed class FakeCachingApiKeyService(ApiKey? key) : ICachingApiKeyService
    {
        public ApiKey CurrentApiKey { get; set; } = key ?? new ApiKey(0, "", ApiKeyScope.None, null);

        public Task<ApiKey?> GetApiKeyAsync(string apiKey, CancellationToken ct)
        {
            return Task.FromResult(key is not null && key.Key == apiKey ? key : null);
        }

        public Task<ApiKey?> GetApiKeyAsync(string apiKey, ApiKeyScope scope, CancellationToken ct)
        {
            return Task.FromResult(key is not null && key.Key == apiKey && key.HasScope(scope) ? key : null);
        }

        public Task<bool> IsValidApiKeyAsync(string apiKey, ApiKeyScope scope, CancellationToken ct)
        {
            return Task.FromResult(key is not null && key.Key == apiKey && key.HasScope(scope));
        }
    }
}
