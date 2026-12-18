using Aquifer.Common.Services.Caching;
using Aquifer.Data.Entities;
using FastEndpoints;

namespace Aquifer.API.Endpoints.Resources.Content.TranslationExchange;

/// <summary>
/// Shared API-key gate for translation-exchange GET/PUT: admits
/// <see cref="ApiKeyScope.TranslationExchange"/>, <see cref="ApiKeyScope.All"/>,
/// and <see cref="ApiKeyScope.Admin"/> only (not plain <see cref="ApiKeyScope.InternalApi"/>).
/// </summary>
public sealed class TranslationExchangeApiKeyPreProcessor<TRequest> : IPreProcessor<TRequest>
{
    public async Task PreProcessAsync(IPreProcessorContext<TRequest> context, CancellationToken ct)
    {
        var apiKeyService = context.HttpContext.Resolve<ICachingApiKeyService>();
        if (!apiKeyService.CurrentApiKey.HasScope(ApiKeyScope.TranslationExchange))
        {
            await context.HttpContext.Response.SendUnauthorizedAsync(ct);
        }
    }
}
