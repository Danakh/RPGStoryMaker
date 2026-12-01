using System.Security.Cryptography;
using System.Text;

namespace Rpg.AI.Configuration;

/// <summary>
/// Encrypts secrets kept on the user's machine (password remembered by "Remember me", bridge token, API keys).
/// Windows: DPAPI for the user's session (only this Windows account can decrypt). Elsewhere: AES-GCM with a random key kept in
/// the system keychain (<paramref name="keychain"/>: macOS Keychain, Linux Secret Service), else in a file of the application folder
/// readable by the user only (also the key of the installations made before the keychain).
/// Nothing is ever sent anywhere.
/// </summary>
public sealed class SecretProtector(string keyDirectory, IKeychain? keychain = null)
{
    private static readonly byte[] Entropy = "ORACLE desktop secrets v1"u8.ToArray();

    /// <summary>Base64 of the encrypted text (empty text → empty string).</summary>
    public string Protect(string secret)
    {
        if (secret.Length == 0)
            return "";
        var data = Encoding.UTF8.GetBytes(secret);
        if (OperatingSystem.IsWindows())
            return Convert.ToBase64String(ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser));
        var nonce = RandomNumberGenerator.GetBytes(AesGcm.NonceByteSizes.MaxSize);
        var tag = new byte[AesGcm.TagByteSizes.MaxSize];
        var cipher = new byte[data.Length];
        using (var aes = new AesGcm(Key(), tag.Length))
            aes.Encrypt(nonce, data, cipher, tag, Entropy);
        return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    /// <summary>The secret, or null when it cannot be decrypted (another user, another machine, damaged value).</summary>
    public string? Unprotect(string? protectedSecret)
    {
        if (string.IsNullOrEmpty(protectedSecret))
            return null;
        try
        {
            var bytes = Convert.FromBase64String(protectedSecret);
            if (OperatingSystem.IsWindows())
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser));
            int nonceSize = AesGcm.NonceByteSizes.MaxSize, tagSize = AesGcm.TagByteSizes.MaxSize;
            if (bytes.Length < nonceSize + tagSize)
                return null;
            var plain = new byte[bytes.Length - nonceSize - tagSize];
            using (var aes = new AesGcm(Key(), tagSize))
                aes.Decrypt(bytes.AsSpan(0, nonceSize), bytes.AsSpan(nonceSize + tagSize), bytes.AsSpan(nonceSize, tagSize), plain, Entropy);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    private byte[]? _key;

    /// <summary>The keychain entry: one per application folder ("bridge", "server", "local").</summary>
    private string KeychainAccount => Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(keyDirectory)));

    private byte[] Key() => _key ??= LoadKey();

    private byte[] LoadKey()
    {
        var path = Path.Combine(keyDirectory, "secret.key");
        if (File.Exists(path))
            return File.ReadAllBytes(path);
        if (keychain?.Read(KeychainAccount) is { Length: > 0 } stored)
        {
            try
            {
                if (Convert.FromBase64String(stored) is { Length: 32 } fromKeychain)
                    return fromKeychain;
            }
            catch (FormatException)
            {
                // Not ours: a new key replaces it.
            }
        }
        Directory.CreateDirectory(keyDirectory);
        var key = RandomNumberGenerator.GetBytes(32);
        if (keychain?.Write(KeychainAccount, Convert.ToBase64String(key)) == true)
            return key;
        File.WriteAllBytes(path, key);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return key;
    }
}
