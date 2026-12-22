using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PermissionManager.Entities;
using PermissionManager.Options;

namespace PermissionManager.Security;

/// <summary>
/// Stores email addresses encrypted in the database (AES-256-GCM) and produces an HMAC-SHA256 based
/// lookup index so they can be searched while encrypted. When off, emails are left as they are.
/// </summary>
public interface IPmEmailProtector
{
    /// <summary>Are new emails written encrypted?</summary>
    bool IsEnabled { get; }

    /// <summary>Turns a normalized (lower-case, trimmed) email into the value stored in the database.</summary>
    string? Protect(string? email);

    /// <summary>Turns a stored value back into a readable email (returned as is when not encrypted).</summary>
    string? Unprotect(string? stored);

    /// <summary>Is the value encrypted?</summary>
    bool IsProtected(string? stored);

    /// <summary>Filters a user query by email (using the index when encrypted).</summary>
    IQueryable<PmUser> WhereEmail(IQueryable<PmUser> users, string email);

    /// <summary>Shortened email for logs: "a***@company.com". Returned as is when encryption is off.</summary>
    string? ForLog(string? email);
}

internal sealed class PmEmailProtector : IPmEmailProtector
{
    /// <summary>Prefix of encrypted values. Format: pm1:&lt;32 hex index&gt;:&lt;base64(nonce|tag|ciphertext)&gt;</summary>
    internal const string Prefix = "pm1:";

    /// <summary>The encrypted value must fit in the 256-character column.</summary>
    internal const int MaxEncryptableLength = 128;

    private static readonly byte[] AssociatedData = Encoding.ASCII.GetBytes("pm-email-v1");

    private readonly byte[]? _encKey;
    private readonly byte[]? _indexKey;

    /// <summary>Old keys during a key change: used only for decrypting.</summary>
    private readonly List<byte[]> _oldEncKeys = new();

    public PmEmailProtector(PermissionManagerOptions options)
    {
        var settings = options.EmailEncryption;
        IsEnabled = settings.Enabled;
        if (string.IsNullOrEmpty(settings.Key))
            return;

        (_encKey, _indexKey) = DeriveKeys(settings.Key);
        foreach (var old in settings.OldKeys.Where(k => !string.IsNullOrWhiteSpace(k) && k != settings.Key).Distinct())
            _oldEncKeys.Add(DeriveKeys(old).Enc);
    }

    private static (byte[] Enc, byte[] Index) DeriveKeys(string key)
    {
        var master = KeyBytes(key);
        return (HKDF.DeriveKey(HashAlgorithmName.SHA256, master, 32, info: Encoding.ASCII.GetBytes("pm-email-encryption")),
                HKDF.DeriveKey(HashAlgorithmName.SHA256, master, 32, info: Encoding.ASCII.GetBytes("pm-email-index")));
    }

    public bool IsEnabled { get; }

    internal bool HasKey => _encKey is not null;

    /// <summary>Is a key change in progress (were old keys given)?</summary>
    internal bool HasOldKeys => _oldEncKeys.Count > 0;

    public bool IsProtected(string? stored) => stored is not null && stored.StartsWith(Prefix, StringComparison.Ordinal);

    public string? Protect(string? email)
    {
        if (email is null || !IsEnabled)
            return email;
        if (IsProtected(email))
            return email;
        if (email.Length > MaxEncryptableLength)
            throw new InvalidOperationException($"With email encryption on, an email can be at most {MaxEncryptableLength} characters.");

        var plain = Encoding.UTF8.GetBytes(email);
        var nonce = RandomNumberGenerator.GetBytes(AesGcm.NonceByteSizes.MaxSize);
        var tag = new byte[AesGcm.TagByteSizes.MaxSize];
        var cipher = new byte[plain.Length];
        using (var aes = new AesGcm(_encKey!, tag.Length))
            aes.Encrypt(nonce, plain, cipher, tag, AssociatedData);

        var payload = new byte[nonce.Length + tag.Length + cipher.Length];
        nonce.CopyTo(payload, 0);
        tag.CopyTo(payload, nonce.Length);
        cipher.CopyTo(payload, nonce.Length + tag.Length);

        return Prefix + Index(email) + ":" + Convert.ToBase64String(payload);
    }

    public string? Unprotect(string? stored)
    {
        if (!IsProtected(stored))
            return stored;
        if (_encKey is null)
            throw new InvalidOperationException(
                "PermissionManager: emails in the database are encrypted but no key was given (o.UseEmailEncryption(key)).");

        return TryUnprotect(stored!, out var plain, out _)
            ? plain
            : throw new InvalidOperationException(
                "PermissionManager: an email couldn't be decrypted. The encryption key may have changed or be wrong " +
                "(if you changed the key, pass the old one too: o.UseEmailEncryption(newKey, oldKeys: oldKey)).");
    }

    /// <summary>Tries the current key, then the old ones. usedOldKey: decrypted with an old key (should be re-encrypted).</summary>
    internal bool TryUnprotect(string stored, out string? plain, out bool usedOldKey)
    {
        plain = null;
        usedOldKey = false;
        if (_encKey is null) return false;

        byte[] payload;
        try { payload = Convert.FromBase64String(stored[(Prefix.Length + 33)..]); }
        catch (Exception ex) when (ex is FormatException or ArgumentException) { return false; }

        if (Decrypt(_encKey, payload) is { } current)
        {
            plain = current;
            return true;
        }

        foreach (var old in _oldEncKeys)
        {
            if (Decrypt(old, payload) is { } value)
            {
                plain = value;
                usedOldKey = true;
                return true;
            }
        }
        return false;
    }

    private static string? Decrypt(byte[] key, byte[] payload)
    {
        var nonceSize = AesGcm.NonceByteSizes.MaxSize;
        var tagSize = AesGcm.TagByteSizes.MaxSize;
        if (payload.Length < nonceSize + tagSize) return null;
        try
        {
            var plain = new byte[payload.Length - nonceSize - tagSize];
            using var aes = new AesGcm(key, tagSize);
            aes.Decrypt(payload.AsSpan(0, nonceSize), payload.AsSpan(nonceSize + tagSize), payload.AsSpan(nonceSize, tagSize),
                plain, AssociatedData);
            return Encoding.UTF8.GetString(plain);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public IQueryable<PmUser> WhereEmail(IQueryable<PmUser> users, string email)
    {
        if (!IsEnabled)
            return users.Where(u => u.Email == email);

        var prefix = Prefix + Index(email) + ":";
        return users.Where(u => u.Email != null && u.Email.StartsWith(prefix));
    }

    public string? ForLog(string? email) => IsEnabled ? Mask(email) : email;

    internal static string? Mask(string? email)
    {
        if (string.IsNullOrEmpty(email))
            return email;
        var at = email.IndexOf('@');
        return at <= 0 ? "***" : email[0] + "***" + email[at..];
    }

    private string Index(string email)
    {
        var hash = HMACSHA256.HashData(_indexKey!, Encoding.UTF8.GetBytes(email));
        return Convert.ToHexString(hash, 0, 16).ToLowerInvariant();
    }

    /// <summary>Key: 32 bytes of base64, or text of at least 32 characters.</summary>
    internal static byte[] KeyBytes(string key)
    {
        try
        {
            var bytes = Convert.FromBase64String(key);
            if (bytes.Length >= 32)
                return bytes;
        }
        catch (FormatException)
        {
        }

        var text = Encoding.UTF8.GetBytes(key);
        if (text.Length < 32)
            throw new InvalidOperationException(
                "PermissionManager: the email encryption key must be at least 32 characters (or 32 bytes of base64). " +
                "Generate one with: openssl rand -base64 32");
        return text;
    }
}

/// <summary>At startup, encrypts existing emails (or decrypts them when encryption is being turned off).</summary>
internal static class EmailEncryptionMigrator
{
    public static async Task RunAsync(Data.PermissionDbContext db, PmEmailProtector protector, EmailEncryptionSettings settings,
        Microsoft.Extensions.Logging.ILogger logger, CancellationToken ct)
    {
        const string prefix = PmEmailProtector.Prefix;

        if (!protector.HasKey)
        {
            var encryptedCount = await db.Users.CountAsync(u => u.Email != null && u.Email.StartsWith(prefix), ct);
            if (encryptedCount > 0)
                throw new InvalidOperationException(
                    $"PermissionManager: the database has {encryptedCount} encrypted email(s) but no key was given. " +
                    "Pass the key with o.UseEmailEncryption(key) (to turn encryption off use o.DisableEmailEncryption(key)).");
            return;
        }

        var changed = 0;
        var rotated = 0;

        if (protector.HasOldKeys)
        {
            // Key change: every encrypted email is decrypted; those encrypted with an old key are re-encrypted with the new key.
            // If any record can't be decrypted with any key, the app doesn't start (wrong key).
            var encrypted = await db.Users.Where(u => u.Email != null && u.Email.StartsWith(prefix)).ToListAsync(ct);
            foreach (var user in encrypted)
            {
                if (!protector.TryUnprotect(user.Email!, out var plain, out var usedOldKey))
                    throw new InvalidOperationException(
                        $"PermissionManager: the email of user {user.Id} couldn't be decrypted with any of the given keys. Check the keys.");

                if (!settings.Enabled)
                {
                    user.Email = plain;   // encryption is being turned off
                    changed++;
                }
                else if (usedOldKey)
                {
                    user.Email = protector.Protect(plain);
                    rotated++;
                }
            }
        }
        else
        {
            // Is the key right? (if not, don't start, so no data gets damaged)
            var sample = await db.Users.AsNoTracking()
                .Where(u => u.Email != null && u.Email.StartsWith(prefix))
                .Select(u => u.Email)
                .FirstOrDefaultAsync(ct);
            if (sample is not null)
                protector.Unprotect(sample);

            if (!settings.Enabled)
            {
                foreach (var user in await db.Users.Where(u => u.Email != null && u.Email.StartsWith(prefix)).ToListAsync(ct))
                {
                    user.Email = protector.Unprotect(user.Email);
                    changed++;
                }
            }
        }

        if (settings.Enabled)
        {
            // Encrypt emails that are still in plain text
            foreach (var user in await db.Users.Where(u => u.Email != null && !u.Email.StartsWith(prefix)).ToListAsync(ct))
            {
                if (user.Email!.Length > PmEmailProtector.MaxEncryptableLength)
                {
                    Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(logger,
                        "PermissionManager: the email of user {UserId} is too long ({Length} characters) and was left unencrypted.",
                        user.Id, user.Email.Length);
                    continue;
                }
                user.Email = protector.Protect(user.Email);
                changed++;
            }
        }

        if (rotated > 0)
        {
            await db.SaveChangesAsync(ct);
            Microsoft.Extensions.Logging.LoggerExtensions.LogInformation(logger,
                "PermissionManager: re-encrypted the email of {Count} user(s) with the new key. " +
                "The switch is complete; you can remove oldKeys from the settings.", rotated);
        }

        if (changed == 0)
            return;

        await db.SaveChangesAsync(ct);
        Microsoft.Extensions.Logging.LoggerExtensions.LogInformation(logger, settings.Enabled
                ? "PermissionManager: encrypted the email of {Count} user(s)."
                : "PermissionManager: decrypted the email of {Count} user(s) back to plain text.",
            changed);
    }
}
