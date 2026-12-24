using Api.Tests.Infrastructure;

namespace Api.Tests;

[Collection("api")]
public class HealthEndpointTests(ApiFactory factory)
{
    [Fact]
    public async Task Health_ReturnsHealthy()
    {
        var response = await factory.CreateApiClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
