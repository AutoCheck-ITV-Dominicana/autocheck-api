// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using System.Net;
using System.Text.Json;
using AutoCheck.Api.Infrastructure;
using Microsoft.Extensions.Configuration;

namespace AutoCheck.Tests.Infrastructure;

public sealed class SupabaseAvailabilityTests
{
    [Theory]
    [InlineData(null, false, "sb_secret_test")]
    [InlineData("true", true, "sb_secret_test")]
    [InlineData("true", true, "legacy-test-key")]
    public async Task PublishMatchesConfiguredChannelPrivacy(string? setting, bool expectedPrivate, string key)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Supabase:Url"] = "https://example.com",
            ["Supabase:SecretKey"] = key,
            ["Supabase:RealtimePrivate"] = setting
        }).Build();
        var centerId = Guid.NewGuid();
        using var client = new HttpClient(new RecordingHandler(async (request, cancellationToken) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://example.com/realtime/v1/api/broadcast", request.RequestUri!.AbsoluteUri);
            Assert.Equal(key, Assert.Single(request.Headers.GetValues("apikey")));
            if (key.StartsWith("sb_secret_", StringComparison.Ordinal))
            {
                Assert.Null(request.Headers.Authorization);
            }
            else
            {
                Assert.Equal("Bearer " + key, request.Headers.Authorization!.ToString());
            }
            using var content = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var message = Assert.Single(content.RootElement.GetProperty("messages").EnumerateArray());
            Assert.Equal("disponibilidad:" + centerId, message.GetProperty("topic").GetString());
            Assert.Equal("actualizada", message.GetProperty("event").GetString());
            Assert.Equal(expectedPrivate, message.GetProperty("private").GetBoolean());
            var payload = message.GetProperty("payload");
            Assert.Single(payload.EnumerateObject());
            Assert.Equal(centerId, payload.GetProperty("centroId").GetGuid());
            return new HttpResponseMessage(HttpStatusCode.Accepted);
        }));
        await new SupabaseAvailability(client, configuration).Publish(centerId, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublishPropagatesHttpFailure(bool privateChannel)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Supabase:Url"] = "https://example.com",
            ["Supabase:SecretKey"] = "sb_secret_test",
            ["Supabase:RealtimePrivate"] = privateChannel.ToString()
        }).Build();
        using var client = new HttpClient(new RecordingHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden))));
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            new SupabaseAvailability(client, configuration).Publish(Guid.NewGuid(), CancellationToken.None));
    }

    private sealed class RecordingHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }
}
