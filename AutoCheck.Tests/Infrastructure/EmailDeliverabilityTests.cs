// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using System.Net.Sockets;
using AutoCheck.Api.Features.Auth.Common;
using AutoCheck.Api.Infrastructure;
using DnsClient;
using Microsoft.Extensions.Configuration;
using NSubstitute;

namespace AutoCheck.Tests.Infrastructure;

public sealed class EmailDeliverabilityTests
{
    [Theory]
    [InlineData("timeout")]
    [InlineData("socket")]
    [InlineData("internal-cancellation")]
    public async Task TransientDnsErrorsReturn503(string failure)
    {
        var dns = Substitute.For<IDnsQuery>();
        Exception error = failure switch
        {
            "timeout" => new TimeoutException(),
            "socket" => new SocketException(),
            _ => new OperationCanceledException()
        };
        dns.QueryAsync(Arg.Any<string>(), QueryType.MX, QueryClass.IN, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IDnsQueryResponse>(error));
        var validator = new EmailDeliverabilityValidator(new ConfigurationBuilder().Build(), dns);
        var unavailable = await Assert.ThrowsAsync<ApiException>(() => validator.IsDeliverable("owner@example.test", default));
        Assert.Equal(503, unavailable.Status);
    }

    [Fact]
    public async Task RequestCancellationIsPreserved()
    {
        var dns = Substitute.For<IDnsQuery>();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        dns.QueryAsync(Arg.Any<string>(), QueryType.MX, QueryClass.IN, cancellation.Token)
            .Returns(Task.FromCanceled<IDnsQueryResponse>(cancellation.Token));
        var validator = new EmailDeliverabilityValidator(new ConfigurationBuilder().Build(), dns);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => validator.IsDeliverable("owner@example.test", cancellation.Token));
    }
}
