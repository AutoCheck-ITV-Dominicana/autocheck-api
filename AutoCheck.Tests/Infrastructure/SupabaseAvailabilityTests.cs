// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using System.Net;
using System.Text.Json;
using AutoCheck.Api.Infrastructure;
using Microsoft.Extensions.Configuration;

namespace AutoCheck.Tests.Infrastructure;

public sealed class SupabaseAvailabilityTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("true", true)]
    public async Task PublishMatchesConfiguredChannelPrivacy(string? setting, bool expectedPrivate)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Supabase:Url"] = "https://example.com",
            ["Supabase:SecretKey"] = "sb_secret_test",
            ["Supabase:RealtimePrivate"] = setting
        }).Build();
        var centerId = Guid.NewGuid();
        using var client = new HttpClient(new RecordingHandler(async (request, cancellationToken) =>
        {
            using var content = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var message = Assert.Single(content.RootElement.GetProperty("messages").EnumerateArray());
            Assert.Equal("disponibilidad:" + centerId, message.GetProperty("topic").GetString());
            Assert.Equal("actualizada", message.GetProperty("event").GetString());
            Assert.Equal(expectedPrivate, message.GetProperty("private").GetBoolean());
            Assert.Equal(centerId, message.GetProperty("payload").GetProperty("centroId").GetGuid());
            return new HttpResponseMessage(HttpStatusCode.Accepted);
        }));
        await new SupabaseAvailability(client, configuration).Publish(centerId, CancellationToken.None);
    }

    private sealed class RecordingHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }
}
