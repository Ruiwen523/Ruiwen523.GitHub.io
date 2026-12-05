using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using StackExchange.Redis;

namespace RedisMultiAp;

internal sealed class RedisTicketStore(
    IDatabase database, IDataProtectionProvider provider, TimeProvider clock, string keyPrefix) : ITicketStore
{
    private readonly IDataProtector protector = provider.CreateProtector("RedisMultiAp.AuthenticationTicket.v1");

    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        string id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        byte[] value = protector.Protect(TicketSerializer.Default.Serialize(ticket));
        bool stored = await database.StringSetAsync(keyPrefix + id, value, RemainingLifetime(ticket), When.NotExists);
        return stored ? id : throw new InvalidOperationException("Could not allocate a unique authentication ticket.");
    }

    public async Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        byte[] value = protector.Protect(TicketSerializer.Default.Serialize(ticket));
        // A renew cannot recreate a ticket already deleted by logout or Redis expiry.
        await database.StringSetAsync(keyPrefix + key, value, RemainingLifetime(ticket), When.Exists);
    }

    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        byte[]? value = (byte[]?)await database.StringGetAsync(keyPrefix + key);
        if (value is null)
        {
            return null;
        }

        try
        {
            var ticket = TicketSerializer.Default.Deserialize(protector.Unprotect(value));
            return ticket?.Properties.ExpiresUtc > clock.GetUtcNow() ? ticket : null;
        }
        catch (CryptographicException error) when (error.InnerException is not RedisException)
        {
            // An unreadable ticket cannot establish a user identity.
            return null;
        }
    }

    public async Task RemoveAsync(string key) => await database.KeyDeleteAsync(keyPrefix + key);

    private TimeSpan RemainingLifetime(AuthenticationTicket ticket)
    {
        DateTimeOffset expires = ticket.Properties.ExpiresUtc
            ?? throw new InvalidOperationException("Authentication tickets must have an expiration.");
        TimeSpan ttl = expires - clock.GetUtcNow();
        return ttl > TimeSpan.Zero ? ttl : throw new InvalidOperationException("Authentication ticket already expired.");
    }
}
