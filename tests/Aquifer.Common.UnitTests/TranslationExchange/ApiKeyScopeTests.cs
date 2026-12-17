using Aquifer.Common.Services.Caching;
using Aquifer.Data.Entities;

namespace Aquifer.Common.UnitTests.TranslationExchange;

public class ApiKeyScopeTests
{
    [Theory]
    [InlineData(ApiKeyScope.TranslationExchange, true)]
    [InlineData(ApiKeyScope.All, true)]
    [InlineData(ApiKeyScope.Admin, true)]
    [InlineData(ApiKeyScope.InternalApi, false)]
    [InlineData(ApiKeyScope.PublicApi, false)]
    public void HasScope_TranslationExchange_MatchesExpected(ApiKeyScope keyScope, bool expected)
    {
        var key = new ApiKey(1, "test", keyScope, null);
        Assert.Equal(expected, key.HasScope(ApiKeyScope.TranslationExchange));
    }

    [Fact]
    public void TranslationExchange_EnumValue_IsStable()
    {
        Assert.Equal(6, (int)ApiKeyScope.TranslationExchange);
    }
}
