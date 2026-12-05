using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using StackExchange.Redis;

namespace RedisMultiAp;

internal sealed class RedisTicketStore(
    IDatabase database, IDataProtectionProvider provider, TimeProvider clock, string keyPrefix) : ITicketStore
{
    private const int HexLength = 64;
    private const int GenerationPrefixLength = HexLength + 1;
    private const string RenewCurrent = """
        local current = redis.call('GET', KEYS[1])
        if current and string.sub(current, 1, #ARGV[1]) == ARGV[1] then
            redis.call('SET', KEYS[1], ARGV[2], 'PX', ARGV[3])
            return 1
        end
        return 0
        """;
    private const string RemoveCurrent = """
        local current = redis.call('GET', KEYS[1])
        if current and string.sub(current, 1, #ARGV[1]) == ARGV[1] then
            return redis.call('DEL', KEYS[1])
        end
        return 0
        """;

    private readonly IDataProtector protector = provider.CreateProtector("RedisMultiAp.AccountTicket.v1");

    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        string accountHash = AccountHash(ticket)
            ?? throw new InvalidOperationException("Authentication tickets must identify a stable account.");
        string generation = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        byte[] value = ProtectTicket(generation, ticket);
        TimeSpan ttl = RemainingLifetime(ticket)
            ?? throw new InvalidOperationException("Authentication tickets must have a future expiration.");

        // A single write replaces the previous generation and sets the new TTL.
        if (!await database.StringSetAsync(keyPrefix + accountHash, value, ttl))
        {
            throw new InvalidOperationException("Could not store the authentication ticket.");
        }

        return $"{accountHash}:{generation}";
    }

    public async Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        if (!TryParseHandle(key, out string accountHash, out string generation)
            || AccountHash(ticket) != accountHash || RemainingLifetime(ticket) is not { } ttl)
        {
            return;
        }

        byte[] value = ProtectTicket(generation, ticket);
        long milliseconds = (long)Math.Ceiling(ttl.TotalMilliseconds);
        await database.ScriptEvaluateAsync(
            RenewCurrent, [keyPrefix + accountHash], [$"{generation}:", value, milliseconds]);
    }

    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        if (!TryParseHandle(key, out string accountHash, out string generation))
        {
            return null;
        }

        byte[]? value = (byte[]?)await database.StringGetAsync(keyPrefix + accountHash);
        if (value is null || value.Length <= GenerationPrefixLength
            || !value.AsSpan().StartsWith(Encoding.ASCII.GetBytes($"{generation}:")))
        {
            return null;
        }

        try
        {
            var ticket = TicketSerializer.Default.Deserialize(protector.Unprotect(value[GenerationPrefixLength..]));
            return ticket is not null && AccountHash(ticket) == accountHash && RemainingLifetime(ticket) is not null
                ? ticket
                : null;
        }
        catch (CryptographicException error) when (error.InnerException is not RedisException)
        {
            // An unreadable ticket cannot establish a user identity.
            return null;
        }
    }

    public async Task RemoveAsync(string key)
    {
        if (TryParseHandle(key, out string accountHash, out string generation))
        {
            await database.ScriptEvaluateAsync(RemoveCurrent, [keyPrefix + accountHash], [$"{generation}:"]);
        }
    }

    private byte[] ProtectTicket(string generation, AuthenticationTicket ticket)
    {
        byte[] prefix = Encoding.ASCII.GetBytes($"{generation}:");
        byte[] protectedTicket = protector.Protect(TicketSerializer.Default.Serialize(ticket));
        return [.. prefix, .. protectedTicket];
    }

    private static string? AccountHash(AuthenticationTicket ticket)
    {
        string? accountId = ticket.Principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return string.IsNullOrWhiteSpace(accountId)
            ? null
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(accountId)));
    }

    private static bool TryParseHandle(string handle, out string accountHash, out string generation)
    {
        accountHash = generation = string.Empty;
        if (handle.Length != 2 * HexLength + 1 || handle[HexLength] != ':')
        {
            return false;
        }

        accountHash = handle[..HexLength];
        generation = handle[GenerationPrefixLength..];
        return accountHash.All(char.IsAsciiHexDigitUpper) && generation.All(char.IsAsciiHexDigitUpper);
    }

    private TimeSpan? RemainingLifetime(AuthenticationTicket ticket)
    {
        TimeSpan? ttl = ticket.Properties.ExpiresUtc - clock.GetUtcNow();
        return ttl > TimeSpan.Zero ? ttl : null;
    }
}
