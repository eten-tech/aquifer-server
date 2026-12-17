using Aquifer.API.Configuration;
using Aquifer.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Aquifer.API.Services;

public interface ITranslationExchangeServiceUserValidator
{
    Task EnsureConfiguredAsync(CancellationToken ct);
}

public sealed class TranslationExchangeServiceUserValidator(
    AquiferDbContext dbContext,
    IOptions<ConfigurationOptions> configurationOptions,
    IMemoryCache memoryCache) : ITranslationExchangeServiceUserValidator
{
    private const string CacheKey = $"{nameof(TranslationExchangeServiceUserValidator)}:Validated";

    public async Task EnsureConfiguredAsync(CancellationToken ct)
    {
        if (memoryCache.TryGetValue(CacheKey, out int _))
        {
            return;
        }

        var serviceUserId = configurationOptions.Value.TranslationExchange?.ServiceUserId
            ?? throw new InvalidOperationException("TranslationExchange:ServiceUserId is not configured.");

        if (serviceUserId <= 0)
        {
            throw new InvalidOperationException(
                $"TranslationExchange:ServiceUserId must be a positive Users.Id; got {serviceUserId}.");
        }

        var exists = await dbContext.Users.AsNoTracking().AnyAsync(u => u.Id == serviceUserId, ct);
        if (!exists)
        {
            throw new InvalidOperationException(
                $"TranslationExchange:ServiceUserId {serviceUserId} does not exist in Users.");
        }

        memoryCache.Set(CacheKey, serviceUserId, TimeSpan.FromHours(1));
    }
}
