// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using System.Net.Mail;
using DnsClient;

namespace AutoCheck.Api.Features.Auth.Common;

public interface IEmailDeliverabilityValidator
{
    Task<bool> IsDeliverable(string email, CancellationToken ct);
}

public sealed class EmailDeliverabilityValidator(IConfiguration configuration) : IEmailDeliverabilityValidator
{
    private readonly LookupClient dns = new(new LookupClientOptions
    {
        Timeout = TimeSpan.FromSeconds(2),
        Retries = 0,
        ThrowDnsErrors = false
    });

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
                return records.All(x => !string.IsNullOrEmpty(x.Exchange.Value.TrimEnd('.')));
            }

            if ((int)mx.Header.ResponseCode == 3)
            {
                return false;
            }

            if (mx.Header.ResponseCode != DnsHeaderResponseCode.NoError)
            {
                throw ApiContract.Unavailable();
            }
            var ipv4 = await dns.QueryAsync(domain, QueryType.A, cancellationToken: ct);
            if (ipv4.Answers.ARecords().Any())
            {
                return true;
            }

            var ipv6 = await dns.QueryAsync(domain, QueryType.AAAA, cancellationToken: ct);
            return ipv6.Answers.AaaaRecords().Any();
        }
        catch (DnsResponseException)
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
