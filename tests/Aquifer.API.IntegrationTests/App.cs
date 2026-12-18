using System.Collections.ObjectModel;
using System.Net.Http.Headers;
using Aquifer.API.Endpoints.Users.Create;
using Aquifer.API.Endpoints.Users.List;
using Aquifer.API.Services;
using Aquifer.Common.Clients;
using Aquifer.Common.Services;
using Aquifer.Data;
using Aquifer.Data.Entities;
using FastEndpoints;
using FastEndpoints.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Endpoint = Aquifer.API.Endpoints.Users.List.Endpoint;

namespace Aquifer.API.IntegrationTests;

/// <summary>
/// This is a FastEndpoints <see cref="App" /> that sits on top of a <see cref="WebApplicationFactory{TEntryPoint}" />
/// which allows for in-memory web requests to be sent and received without actual network traffic.
/// Details:
/// * https://fast-endpoints.com/docs/integration-unit-testing
/// * https://learn.microsoft.com/en-us/aspnet/core/test/integration-tests
/// This class configures both the internal API (so it can be spun up in-memory to test against) *and* this integration test project, each
/// of which use separate configuration files. The internal API is configured via the override methods below.  The integration test
/// configuration is only used for creating/authenticating test users.
/// </summary>
public sealed class App : AppFixture<Program>
{
    private const int AquiferApiIntegrationTestsCompanyId = 26;

    /// <summary>
    /// Display-name prefix for translations created by TranslationExchange integration tests.
    /// Delete helpers only remove rows whose every version uses this prefix.
    /// </summary>
    public const string TestTranslationDisplayNamePrefix = "[integration-test] ";

    private const int PublishedEnglishContentIdForCleanup = 1890;
    private static readonly TimeSpan s_staleTestTranslationAge = TimeSpan.FromHours(1);

    /// <summary>
    /// FastEndpoints caches the WAF per fixture type, so <see cref="PreSetupAsync"/> /
    /// <see cref="ConfigureApp"/> run once, while <see cref="SetupAsync"/> runs per instance.
    /// Service user id must therefore be static for config binding.
    /// </summary>
    private static int? s_resolvedTranslationExchangeServiceUserId;

    public HttpClient AnonymousClient { get; private set; } = null!;
    public HttpClient PublisherClient { get; private set; } = null!;
    public HttpClient ManagerClient { get; private set; } = null!;
    public HttpClient EditorClient { get; private set; } = null!;
    public HttpClient ReviewerClient { get; private set; } = null!;
    public HttpClient CommunityReviewerClient { get; private set; } = null!;

    /// <summary>
    /// Client authenticated with a TranslationExchange / All / Admin API key when one exists in the DB.
    /// Null when no such key is available (happy-path translation-exchange tests should skip).
    /// </summary>
    public HttpClient? TranslationExchangeClient { get; private set; }

    /// <summary>
    /// Only use this <see cref="IHost" />> for integration test specific configuration outside the internal API's config.
    /// </summary>
    private IHost Host { get; set; } = null!;

    /// <summary>
    /// Resolve a real Users.Id before the cached WAF binds TranslationExchange options,
    /// so ServiceUserId can stay init-only on the options class.
    /// </summary>
    protected override async ValueTask PreSetupAsync()
    {
        if (s_resolvedTranslationExchangeServiceUserId is > 0)
        {
            return;
        }

        var envOverride = Environment.GetEnvironmentVariable("TranslationExchange__ServiceUserId");
        if (!string.IsNullOrWhiteSpace(envOverride) &&
            int.TryParse(envOverride, out var envUserId) &&
            envUserId > 0)
        {
            s_resolvedTranslationExchangeServiceUserId = envUserId;
            return;
        }

        // Temporary host only for the Users lookup; SetupAsync builds the per-instance Host.
        var lookupHost = CreateIntegrationTestAppHost();
        try
        {
            using var scope = lookupHost.Services.GetRequiredService<IServiceScopeFactory>().CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<AquiferDbContext>();

            var publisherEmail = GetTestUserEmail(UserRole.Publisher);
            s_resolvedTranslationExchangeServiceUserId = await dbContext.Users
                    .AsNoTracking()
                    .Where(u => u.Email == publisherEmail)
                    .Select(u => (int?)u.Id)
                    .FirstOrDefaultAsync(CancellationToken.None)
                ?? await dbContext.Users
                    .AsNoTracking()
                    .OrderBy(u => u.Id)
                    .Select(u => (int?)u.Id)
                    .FirstOrDefaultAsync(CancellationToken.None)
                ?? throw new InvalidOperationException(
                    "No Users row available to use as TranslationExchange:ServiceUserId.");
        }
        finally
        {
            lookupHost.Dispose();
        }
    }

    /// <summary>
    /// The app is configured in <see cref="Program" /> before this method is called.
    /// Only use this method to override or extend existing host configuration.
    /// </summary>
    protected override void ConfigureApp(IWebHostBuilder builder)
    {
        // The environment must be explicitly set as it will not default to "Development".
        // On the build server this environment variable should be explicitly populated.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")))
        {
            builder.UseEnvironment(Environments.Development);
        }

        // Resolved in PreSetupAsync (or env override) so options bind read-only after startup.
        var serviceUserId = s_resolvedTranslationExchangeServiceUserId?.ToString()
            ?? Environment.GetEnvironmentVariable("TranslationExchange__ServiceUserId")
            ?? "0";

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["TranslationExchange:ServiceUserId"] = serviceUserId,
                });
        });
    }

    /// <summary>
    /// The service registrations in <see cref="Program" /> run before this method is called.
    /// Only use this method to add additional services or to override existing registrations from the API.
    /// </summary>
    protected override void ConfigureServices(IServiceCollection services)
    {
        // Turn off API output caching for testing.  See https://github.com/FastEndpoints/FastEndpoints/issues/892 for reasoning.
        services.AddSingleton<IOutputCacheStore, DevNullOutputCacheStore>();
    }

    /// <summary>
    /// Configure Clients here.
    /// Various authenticated client with different roles/permissions are needed.
    /// </summary>
    protected override async ValueTask SetupAsync()
    {
        try
        {
            // Per fixture instance (WAF is cached; PreSetupAsync only runs on cache miss).
            InitializeIntegrationTestAppHost();

            // Get an auth service using the API's configuration (NOT the integration test project's configuration) in order to
            // use the management API to set the test user password.
            var apiScopeFactory = Services.GetRequiredService<IServiceScopeFactory>();
            using var apiSetupScope = apiScopeFactory.CreateScope();
            var apiAuth0Service = apiSetupScope.ServiceProvider.GetRequiredService<IAuth0Service>();

            // Get an auth service using the Integration Test project's configuration (NOT the API's configuration) in order to
            // create/authenticate users using auth0 settings which allow passing a password directly for authentication.
            var integrationTestScopeFactory = Host.Services.GetRequiredService<IServiceScopeFactory>();
            using var integrationTestSetupScope = integrationTestScopeFactory.CreateScope();

            var integrationTestConfiguration =
                integrationTestSetupScope.ServiceProvider.GetRequiredService<IOptions<ConfigurationOptions>>().Value;
            var integrationTestAuth0Service = integrationTestSetupScope.ServiceProvider.GetRequiredService<IAuth0Service>();
            var integrationTestUserSettings =
                integrationTestSetupScope.ServiceProvider.GetRequiredService<ConfigurationOptions.UserSettings>();
            var integrationTestAquiferDbContext = integrationTestSetupScope.ServiceProvider.GetRequiredService<AquiferDbContext>();

            var publisherBearerToken = await integrationTestAuth0Service.GetAccessTokenUsingResourceOwnerPasswordFlowAsync(
                GetTestUserEmail(UserRole.Publisher),
                integrationTestUserSettings.TestUserPassword,
                CancellationToken.None);

            AnonymousClient = CreateClient(integrationTestConfiguration.InternalApiKey, shouldBypassCaching: true);

            // Note: The Publisher client user must be manually created so that we have a user to create the other test users.
            PublisherClient = CreateClient(integrationTestConfiguration.InternalApiKey, publisherBearerToken, true);

            var testUserBearerTokenByRoleMap = await CreateTestUsersAsync(
                PublisherClient,
                integrationTestAquiferDbContext,
                apiAuth0Service,
                integrationTestAuth0Service,
                [UserRole.Manager, UserRole.Editor, UserRole.Reviewer, UserRole.CommunityReviewer],
                integrationTestUserSettings.TestUserPassword,
                CancellationToken.None);

            ManagerClient = CreateClient(
                integrationTestConfiguration.InternalApiKey,
                testUserBearerTokenByRoleMap[UserRole.Manager],
                true);
            EditorClient = CreateClient(
                integrationTestConfiguration.InternalApiKey,
                testUserBearerTokenByRoleMap[UserRole.Editor],
                true);
            ReviewerClient = CreateClient(
                integrationTestConfiguration.InternalApiKey,
                testUserBearerTokenByRoleMap[UserRole.Reviewer],
                true);
            CommunityReviewerClient = CreateClient(
                integrationTestConfiguration.InternalApiKey,
                testUserBearerTokenByRoleMap[UserRole.CommunityReviewer],
                true);

            var translationExchangeApiKey = await integrationTestAquiferDbContext.ApiKeys
                .AsNoTracking()
                .Where(k => k.Scope == ApiKeyScope.TranslationExchange ||
                    k.Scope == ApiKeyScope.All ||
                    k.Scope == ApiKeyScope.Admin)
                .Select(k => k.ApiKey)
                .FirstOrDefaultAsync(CancellationToken.None);

            if (translationExchangeApiKey is not null)
            {
                TranslationExchangeClient = CreateClient(translationExchangeApiKey, shouldBypassCaching: true);
            }

            // Remove leftovers from cancelled/crashed runs; age gate avoids racing a concurrent CI run.
            await SweepStaleTestTranslationsAsync(PublishedEnglishContentIdForCleanup, CancellationToken.None);
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
            throw;
        }
    }

    protected override ValueTask TearDownAsync()
    {
        Host.Dispose();

        AnonymousClient.Dispose();
        PublisherClient.Dispose();
        ManagerClient.Dispose();
        EditorClient.Dispose();
        ReviewerClient.Dispose();
        CommunityReviewerClient.Dispose();
        TranslationExchangeClient?.Dispose();

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// ISO 639-3 codes that exist in Languages and have no Text ResourceContent yet for
    /// the resource behind <paramref name="baseContentId"/> (avoids 400 unknown language
    /// and reduces 409 collisions with human drafts). Codes are shuffled so concurrent
    /// CI runs are less likely to claim the same language.
    /// </summary>
    public async Task<IReadOnlyList<string>> GetUnusedTranslationTargetLanguageCodesAsync(
        int baseContentId,
        int count,
        CancellationToken ct = default)
    {
        using var scope = Services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AquiferDbContext>();

        var resourceId = await dbContext.ResourceContents
            .AsNoTracking()
            .Where(rc => rc.Id == baseContentId)
            .Select(rc => (int?)rc.ResourceId)
            .SingleOrDefaultAsync(ct)
            ?? throw new InvalidOperationException($"ResourceContent {baseContentId} not found.");

        var occupiedLanguageIds = await dbContext.ResourceContents
            .AsNoTracking()
            .Where(rc => rc.ResourceId == resourceId && rc.MediaType == ResourceContentMediaType.Text)
            .Select(rc => rc.LanguageId)
            .Distinct()
            .ToListAsync(ct);

        var codes = await dbContext.Languages
            .AsNoTracking()
            .Where(l => !occupiedLanguageIds.Contains(l.Id))
            .Select(l => l.ISO6393Code)
            .ToListAsync(ct);

        // Random order so parallel CI runs do not always take the same lowest ids.
        var selected = codes
            .OrderBy(_ => Random.Shared.Next())
            .Take(count)
            .ToList();

        if (selected.Count < count)
        {
            throw new InvalidOperationException(
                $"Need {count} unused target languages for ResourceContent {baseContentId}, found {selected.Count}.");
        }

        return selected;
    }

    /// <summary>
    /// Deletes a Text translation for <paramref name="baseContentId"/> + language when every
    /// version display name uses <see cref="TestTranslationDisplayNamePrefix"/>. Cascades to
    /// versions and history via EF delete behaviors.
    /// </summary>
    public async Task DeleteTestTranslationAsync(
        int baseContentId,
        string languageCode,
        CancellationToken ct = default)
    {
        using var scope = Services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AquiferDbContext>();

        var resourceId = await ResolveResourceIdAsync(dbContext, baseContentId, ct);
        var normalizedLanguage = languageCode.Trim().ToLowerInvariant();

        var ids = await FindPrefixedTestTranslationIdsAsync(
            dbContext,
            resourceId,
            normalizedLanguage,
            olderThan: null,
            ct);

        if (ids.Count == 0)
        {
            // Already gone (idempotent teardown) or never created — both fine for finally blocks.
            return;
        }

        await dbContext.ResourceContents
            .Where(rc => ids.Contains(rc.Id))
            .ExecuteDeleteAsync(ct);
    }

    /// <summary>
    /// Count Complete status-history rows for a version (used by Publish CreateDraft guards).
    /// </summary>
    public async Task<int> CountCompleteStatusHistoryAsync(int versionId, CancellationToken ct = default)
    {
        using var scope = Services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AquiferDbContext>();

        return await dbContext.ResourceContentVersionStatusHistory
            .AsNoTracking()
            .CountAsync(
                h => h.ResourceContentVersionId == versionId && h.Status == ResourceContentStatus.Complete,
                ct);
    }

    private async Task SweepStaleTestTranslationsAsync(int baseContentId, CancellationToken ct)
    {
        using var scope = Services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AquiferDbContext>();

        var resourceId = await dbContext.ResourceContents
            .AsNoTracking()
            .Where(rc => rc.Id == baseContentId)
            .Select(rc => (int?)rc.ResourceId)
            .SingleOrDefaultAsync(ct);

        if (resourceId is null)
        {
            return;
        }

        var cutoff = DateTime.UtcNow - s_staleTestTranslationAge;
        var ids = await FindPrefixedTestTranslationIdsAsync(
            dbContext,
            resourceId.Value,
            languageCode: null,
            olderThan: cutoff,
            ct);

        if (ids.Count == 0)
        {
            return;
        }

        await dbContext.ResourceContents
            .Where(rc => ids.Contains(rc.Id))
            .ExecuteDeleteAsync(ct);
    }

    private static async Task<int> ResolveResourceIdAsync(
        AquiferDbContext dbContext,
        int baseContentId,
        CancellationToken ct)
    {
        return await dbContext.ResourceContents
                .AsNoTracking()
                .Where(rc => rc.Id == baseContentId)
                .Select(rc => (int?)rc.ResourceId)
                .SingleOrDefaultAsync(ct)
            ?? throw new InvalidOperationException($"ResourceContent {baseContentId} not found.");
    }

    private static async Task<List<int>> FindPrefixedTestTranslationIdsAsync(
        AquiferDbContext dbContext,
        int resourceId,
        string? languageCode,
        DateTime? olderThan,
        CancellationToken ct)
    {
        var query = dbContext.ResourceContents
            .AsNoTracking()
            .Where(rc =>
                rc.ResourceId == resourceId &&
                rc.MediaType == ResourceContentMediaType.Text &&
                rc.Versions.Any() &&
                rc.Versions.All(v => v.DisplayName.StartsWith(TestTranslationDisplayNamePrefix)));

        if (languageCode is not null)
        {
            query = query.Where(rc => rc.Language.ISO6393Code == languageCode);
        }

        if (olderThan is not null)
        {
            query = query.Where(rc => rc.Created < olderThan);
        }

        return await query.Select(rc => rc.Id).ToListAsync(ct);
    }

    private HttpClient CreateClient(string? apiKey = null, string? bearerToken = null, bool shouldBypassCaching = false)
    {
        var client = CreateClient(new ClientOptions { BypassCaching = shouldBypassCaching });

        if (apiKey is not null)
        {
            client.DefaultRequestHeaders.Add("api-key", apiKey);
        }

        if (bearerToken is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }

        return client;
    }

    private static string GetTestUserEmail(UserRole testUserRole)
    {
        return $"integration.test.user+{testUserRole.ToString().ToLower()}@example.com";
    }

    /// <summary>
    /// Test users are all in the "Aquifer.API.IntegrationTests" company.
    /// A PublisherClient must already be set up before calling this method as it will be used to create any missing users.
    /// If a test user for a given role already exists then the existing user will be used instead of creating a new one.
    /// </summary>
    /// <returns>A map of bearer token for the created/existing user by role.</returns>
    private static async Task<ReadOnlyDictionary<UserRole, string>> CreateTestUsersAsync(
        HttpClient publisherClient,
        AquiferDbContext dbContext,
        IAuth0Service apiAuth0Service,
        IAuth0Service integrationTestingAuth0Service,
        IReadOnlyList<UserRole> testUserRoles,
        string testUserPassword,
        CancellationToken ct)
    {
        var testUserBearerTokenByRoleMap = new Dictionary<UserRole, string>();

        // find existing users using API endpoint
        var getAllUsersResponse = await publisherClient.GETAsync<Endpoint, IReadOnlyList<Response>>();

        getAllUsersResponse.Response.EnsureSuccessStatusCode();

        var usersForIntegrationTestCompanyByEmailMap = getAllUsersResponse.Result
            .Where(x => x.Company.Id == AquiferApiIntegrationTestsCompanyId)
            .ToDictionary(u => u.Email);

        foreach (var testUserRole in testUserRoles)
        {
            var testUserEmail = GetTestUserEmail(testUserRole);

            var testUser = usersForIntegrationTestCompanyByEmailMap.GetValueOrDefault(testUserEmail);
            if (testUser is null)
            {
                await CreateTestUserAsync(
                    apiAuth0Service,
                    dbContext,
                    publisherClient,
                    testUserEmail,
                    testUserPassword,
                    "Integration Test",
                    $"User ({testUserRole})",
                    testUserRole,
                    ct);
            }

            // get user's bearer token using username/password (all integration test users share the same password)
            var testUserBearerToken = await integrationTestingAuth0Service.GetAccessTokenUsingResourceOwnerPasswordFlowAsync(
                testUserEmail,
                testUserPassword,
                CancellationToken.None);

            testUserBearerTokenByRoleMap[testUserRole] = testUserBearerToken;
        }

        return testUserBearerTokenByRoleMap.AsReadOnly();
    }

    private static async Task CreateTestUserAsync(
        IAuth0Service apiAuth0Service,
        AquiferDbContext dbContext,
        HttpClient publisherClient,
        string testUserEmail,
        string testUserPassword,
        string testUserFirstName,
        string testUserLastName,
        UserRole testUserRole,
        CancellationToken ct)
    {
        // create user using API endpoint
        var createUserResponse = await publisherClient.POSTAsync<API.Endpoints.Users.Create.Endpoint, Request>(
            new Request
            {
                Email = testUserEmail,
                CompanyId = AquiferApiIntegrationTestsCompanyId,
                FirstName = testUserFirstName,
                LastName = testUserLastName,
                Role = testUserRole,
            });

        createUserResponse.EnsureSuccessStatusCode();

        // The created user will have a random password and got a password reset email (that we will ignore).
        // Therefore, we need to manually set the password.
        var createdUser = await dbContext.Users.Where(u => u.Email == testUserEmail).FirstOrDefaultAsync(ct) ??
            throw new InvalidOperationException($"Failed to create user with email \"{testUserEmail}\".");

        var managementApiAccessToken = await apiAuth0Service.GetAccessTokenAsync(ct);
        await apiAuth0Service.SetUserPasswordAsync(managementApiAccessToken, createdUser.ProviderId, testUserPassword, ct);
    }

    private void InitializeIntegrationTestAppHost()
    {
        Host = CreateIntegrationTestAppHost();
    }

    private static IHost CreateIntegrationTestAppHost()
    {
        return Microsoft.Extensions
            .Hosting
            .Host
            .CreateDefaultBuilder()
            .UseEnvironment(Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? Environments.Development)
            .ConfigureServices((context, services) =>
            {
                var isDevelopment = context.HostingEnvironment.EnvironmentName == Environments.Development;

                services.AddOptions<ConfigurationOptions>().Bind(context.Configuration);

                var configuration = context.Configuration.Get<ConfigurationOptions>() ??
                    throw new InvalidOperationException($"Unable to bind {nameof(ConfigurationOptions)}.");

                services.AddDbContext<AquiferDbContext>(options => options
                        .UseAzureSql(
                            configuration.ConnectionStrings.AquiferDb,
                            providerOptions => providerOptions.EnableRetryOnFailure(3))
                        .EnableSensitiveDataLogging(isDevelopment)
                        .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking))
                    .AddAzureClient(true)
                    .AddSingleton<IAzureKeyVaultClient, AzureKeyVaultClient>()
                    .AddScoped<IAuth0Service, Auth0Service>()
                    .AddSingleton(cfg => cfg.GetService<IOptions<ConfigurationOptions>>()!.Value.IntegrationTestAuth0Settings)
                    .AddSingleton(cfg => cfg.GetService<IOptions<ConfigurationOptions>>()!.Value.IntegrationTestUserSettings);
            })
            .ConfigureLogging(loggingBuilder => loggingBuilder.AddConsole())
            .Build();

        // There's no need to start/stop the host; we're only using it to build configuration and services.
    }

    public sealed class DevNullOutputCacheStore : IOutputCacheStore
    {
        private static readonly ValueTask<byte[]?> s_emptyGetValueTask = new();

        public ValueTask EvictByTagAsync(string tag, CancellationToken cancellationToken)
        {
            return ValueTask.CompletedTask;
        }

        public ValueTask<byte[]?> GetAsync(string key, CancellationToken cancellationToken)
        {
            return s_emptyGetValueTask;
        }

        public ValueTask SetAsync(string key, byte[] value, string[]? tags, TimeSpan validFor, CancellationToken cancellationToken)
        {
            return ValueTask.CompletedTask;
        }
    }
}