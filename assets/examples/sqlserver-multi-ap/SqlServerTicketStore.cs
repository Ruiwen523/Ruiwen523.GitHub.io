using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;

namespace SqlServerMultiAp;

internal sealed class SqlServerTicketStore(LoginDatabase database, IDataProtectionProvider provider, TimeProvider clock)
    : ITicketStore
{
    private const int HexLength = 64;
    private readonly IDataProtector protector = provider.CreateProtector("SqlServerMultiAp.AccountTicket.v1");

    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        string accountHash = AccountHash(ticket)
            ?? throw new InvalidOperationException("Authentication tickets must identify a stable account.");
        DateTimeOffset expires = ActiveExpiration(ticket)
            ?? throw new InvalidOperationException("Authentication tickets must have a future expiration.");
        string generation = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        await using var db = database.CreateConnection();
        await db.OpenAsync();
        await using var command = TicketCommand(db, """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            UPDATE dbo.AccountTickets WITH (UPDLOCK, HOLDLOCK)
            SET Generation = @generation, ProtectedTicket = @ticket, ExpiresUtc = @expires
            WHERE AccountHash = @account;
            IF @@ROWCOUNT = 0
                INSERT dbo.AccountTickets (AccountHash, Generation, ProtectedTicket, ExpiresUtc)
                VALUES (@account, @generation, @ticket, @expires);
            COMMIT TRANSACTION;
            """, accountHash, generation);
        AddTicket(command, expires, ticket);
        await command.ExecuteNonQueryAsync();
        return $"{accountHash}:{generation}";
    }

    public async Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        if (!TryParseHandle(key, out string accountHash, out string generation)
            || AccountHash(ticket) != accountHash || ActiveExpiration(ticket) is not { } expires)
        {
            return;
        }

        await using var db = database.CreateConnection();
        await db.OpenAsync();
        await using var command = TicketCommand(db, """
            UPDATE dbo.AccountTickets SET ProtectedTicket = @ticket, ExpiresUtc = @expires
            WHERE AccountHash = @account AND Generation = @generation AND ExpiresUtc > SYSUTCDATETIME();
            """, accountHash, generation);
        AddTicket(command, expires, ticket);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        if (!TryParseHandle(key, out string accountHash, out string generation))
        {
            return null;
        }

        await using var db = database.CreateConnection();
        await db.OpenAsync();
        await using var command = TicketCommand(db, """
            SELECT ProtectedTicket FROM dbo.AccountTickets
            WHERE AccountHash = @account AND Generation = @generation AND ExpiresUtc > SYSUTCDATETIME();
            """, accountHash, generation);
        if (await command.ExecuteScalarAsync() is not byte[] protectedTicket)
        {
            return null;
        }

        try
        {
            var ticket = TicketSerializer.Default.Deserialize(protector.Unprotect(protectedTicket));
            return ticket is not null && AccountHash(ticket) == accountHash && ActiveExpiration(ticket) is not null
                ? ticket
                : null;
        }
        catch (CryptographicException error) when (!LoginDatabase.IsSqlFailure(error))
        {
            return null;
        }
    }

    public async Task RemoveAsync(string key)
    {
        if (!TryParseHandle(key, out string accountHash, out string generation))
        {
            return;
        }

        await using var db = database.CreateConnection();
        await db.OpenAsync();
        await using var command = TicketCommand(db, """
            DELETE dbo.AccountTickets WHERE AccountHash = @account AND Generation = @generation;
            """, accountHash, generation);
        await command.ExecuteNonQueryAsync();
    }

    private static SqlCommand TicketCommand(SqlConnection db, string sql, string accountHash, string generation)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 5;
        command.Parameters.Add("@account", SqlDbType.Binary, 32).Value = Convert.FromHexString(accountHash);
        command.Parameters.Add("@generation", SqlDbType.Binary, 32).Value = Convert.FromHexString(generation);
        return command;
    }

    private void AddTicket(SqlCommand command, DateTimeOffset expires, AuthenticationTicket ticket)
    {
        command.Parameters.Add("@ticket", SqlDbType.VarBinary, -1).Value =
            protector.Protect(TicketSerializer.Default.Serialize(ticket));
        command.Parameters.Add("@expires", SqlDbType.DateTime2).Value = expires.UtcDateTime;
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
        generation = handle[(HexLength + 1)..];
        return accountHash.All(char.IsAsciiHexDigitUpper) && generation.All(char.IsAsciiHexDigitUpper);
    }

    private DateTimeOffset? ActiveExpiration(AuthenticationTicket ticket) =>
        ticket.Properties.ExpiresUtc is { } expires && expires > clock.GetUtcNow() ? expires : null;
}
