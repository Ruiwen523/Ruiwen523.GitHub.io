using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;

namespace CSharpGuide.ReliabilityDemo;

// Teaching-only in-memory payload, not a storage or transport protocol.
public sealed record EncryptedMessage(byte[] Nonce, byte[] Tag, byte[] Ciphertext);

public static class SecurityExamples
{
    public static EncryptedMessage Encrypt(string plaintext, byte[] key)
    {
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] tag = new byte[16];
        byte[] input = Encoding.UTF8.GetBytes(plaintext);
        byte[] ciphertext = new byte[input.Length];
        using var aes = new AesGcm(key, tagSizeInBytes: 16);
        aes.Encrypt(nonce, input, ciphertext, tag);
        return new EncryptedMessage(nonce, tag, ciphertext);
    }

    public static string Decrypt(EncryptedMessage message, byte[] key)
    {
        byte[] plaintext = new byte[message.Ciphertext.Length];
        using var aes = new AesGcm(key, tagSizeInBytes: 16);
        aes.Decrypt(message.Nonce, message.Ciphertext, message.Tag, plaintext);
        return Encoding.UTF8.GetString(plaintext);
    }

    public static void RunChecks()
    {
        byte[] key = RandomNumberGenerator.GetBytes(32);
        try
        {
            const string original = "A private learning note.";
            EncryptedMessage message = Encrypt(original, key);
            Require(Decrypt(message, key) == original, "AES-GCM round trip");

            byte[] changedCiphertext = (byte[])message.Ciphertext.Clone();
            changedCiphertext[0] ^= 1;
            EncryptedMessage changed = message with { Ciphertext = changedCiphertext };
            bool tamperingRejected = false;
            try { Decrypt(changed, key); }
            catch (CryptographicException) { tamperingRejected = true; }
            Require(tamperingRejected, "AES-GCM must reject tampered ciphertext");
            Console.WriteLine("AES-GCM round trip and tamper rejection: passed.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        var user = new object();
        var hasher = new PasswordHasher<object>();
        const string demoPassword = "Demo-only password, not a real account secret.";
        string passwordHash = hasher.HashPassword(user, demoPassword);
        PasswordVerificationResult correct = hasher.VerifyHashedPassword(user, passwordHash, demoPassword);
        PasswordVerificationResult wrong = hasher.VerifyHashedPassword(user, passwordHash, "wrong password");
        Require(correct != PasswordVerificationResult.Failed, "Correct password");
        Require(wrong == PasswordVerificationResult.Failed, "Wrong password");
        Console.WriteLine("PasswordHasher correct and wrong password checks: passed.");

        byte[] document = Encoding.UTF8.GetBytes("report-v1");
        string checksum = Convert.ToHexString(SHA256.HashData(document));
        Require(checksum.Length == 64, "SHA-256 checksum length");
        Console.WriteLine("SHA-256 document checksum: computed; not used for password storage.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
