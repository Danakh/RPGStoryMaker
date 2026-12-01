using System.Security.Cryptography;
using System.Text;

namespace Rpg.AI.Configuration;

/// <summary>
/// Encrypts secrets kept on the user's machine (password remembered by "Remember me", bridge token, API keys).
/// Windows: DPAPI for the user's session (only this Windows account can decrypt). Elsewhere, until the system keychain is
/// used: AES-GCM with a random key in a file of the application folder readable by the user only.
/// Nothing is ever sent anywhere.
/// </summary>
public sealed class SecretProtector(string keyDirectory)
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

    private byte[] Key()
    {
        var path = Path.Combine(keyDirectory, "secret.key");
        if (File.Exists(path))
            return File.ReadAllBytes(path);
        Directory.CreateDirectory(keyDirectory);
        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(path, key);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return key;
    }
}
