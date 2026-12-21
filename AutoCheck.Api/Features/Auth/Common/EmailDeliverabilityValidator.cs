// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using System.Net.Mail;
using System.Net.Sockets;
using DnsClient;

namespace AutoCheck.Api.Features.Auth.Common;

public interface IEmailDeliverabilityValidator
{
    Task<bool> IsDeliverable(string email, CancellationToken ct);
}

public sealed class EmailDeliverabilityValidator(IConfiguration configuration, IDnsQuery dns) : IEmailDeliverabilityValidator
{
    public static IDnsQuery CreateDnsQuery(IConfiguration configuration)
    {
        var configured = configuration["EmailValidation:DnsServer"];
        var options = string.IsNullOrWhiteSpace(configured)
            ? new LookupClientOptions()
            : new LookupClientOptions(System.Net.IPEndPoint.Parse(configured));
        options.Timeout = TimeSpan.FromSeconds(2);
        options.Retries = 0;
        options.ThrowDnsErrors = false;
        options.UseCache = true;
        options.MaximumCacheTimeout = TimeSpan.FromMinutes(2);
        return new LookupClient(options);
    }

    public async Task<bool> IsDeliverable(string email, CancellationToken ct)
    {
        var domain = email[(email.LastIndexOf('@') + 1)..];
        var blocked = configuration.GetSection("EmailValidation:DisposableDomains").Get<string[]>()
            ?? ["mailinator.com", "guerrillamail.com", "10minutemail.com", "tempmail.com"];
        if (blocked.Any(x => domain.Equals(x, StringComparison.OrdinalIgnoreCase) || domain.EndsWith("." + x, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        try
        {
            var mx = await dns.QueryAsync(domain, QueryType.MX, cancellationToken: ct);
            var records = mx.Answers.MxRecords().ToArray();
            if (records.Length > 0)
            {
                return records.Any(x => !string.IsNullOrEmpty(x.Exchange.Value.TrimEnd('.')));
            }

            if (mx.Header.ResponseCode == DnsHeaderResponseCode.NotExistentDomain)
            {
                return false;
            }

            if (mx.Header.ResponseCode != DnsHeaderResponseCode.NoError)
            {
                throw ApiContract.Unavailable();
            }
            var ipv4 = await dns.QueryAsync(domain, QueryType.A, cancellationToken: ct);
            EnsureDnsAvailable(ipv4);
            if (ipv4.Answers.ARecords().Any())
            {
                return true;
            }

            var ipv6 = await dns.QueryAsync(domain, QueryType.AAAA, cancellationToken: ct);
            EnsureDnsAvailable(ipv6);
            return ipv6.Answers.AaaaRecords().Any();
        }
        catch (Exception exception) when (exception is DnsResponseException or TimeoutException or SocketException || exception is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw ApiContract.Unavailable();
        }
    }

    private static void EnsureDnsAvailable(IDnsQueryResponse response)
    {
        if (response.Header.ResponseCode is not (DnsHeaderResponseCode.NoError or DnsHeaderResponseCode.NotExistentDomain))
        {
            throw ApiContract.Unavailable();
        }
    }

    public static bool IsValidSyntax(string? email)
    {
        return email is { Length: <= 254 } && !email.Any(char.IsWhiteSpace)
            && MailAddress.TryCreate(email, out var address)
            && address.Address == email
            && address.User.Length <= 64
            && (address.User.StartsWith('"') || (!address.User.StartsWith('.') && !address.User.EndsWith('.') && !address.User.Contains("..")))
            && address.Host.Contains('.')
            && Uri.CheckHostName(address.Host) == UriHostNameType.Dns;
    }
}
