using Rpg.AI.Configuration;

namespace Rpg.Desktop.Tests;

/// <summary>The secrets' key outside Windows: in the system keychain when there is one, else in a file of the folder.</summary>
public sealed class SecretProtectorTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rpg-secrets-" + Guid.NewGuid().ToString("N"), "local");

    public void Dispose()
    {
        var root = Path.GetDirectoryName(_folder)!;
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    private sealed class FakeKeychain(bool works) : IKeychain
    {
        public Dictionary<string, string> Entries { get; } = [];

        public string? Read(string account) => Entries.GetValueOrDefault(account);

        public bool Write(string account, string secret)
        {
            if (works)
                Entries[account] = secret;
            return works;
        }
    }

    [Fact]
    public void TheKey_GoesToTheKeychain_AndComesBackFromIt()
    {
        var keychain = new FakeKeychain(works: true);
        var secret = new SecretProtector(_folder, keychain).Protect("sk-test");
        Assert.Equal("sk-test", new SecretProtector(_folder, keychain).Unprotect(secret));
        if (OperatingSystem.IsWindows())
            return; // DPAPI: no key at all.
        Assert.True(keychain.Entries.ContainsKey("local"));
        Assert.False(File.Exists(Path.Combine(_folder, "secret.key")));
    }

    [Fact]
    public void WithoutKeychain_TheKeyIsAFileReadableByTheUserOnly()
    {
        var secret = new SecretProtector(_folder, new FakeKeychain(works: false)).Protect("sk-test");
        Assert.Equal("sk-test", new SecretProtector(_folder).Unprotect(secret));
        if (OperatingSystem.IsWindows())
            return;
        var key = Path.Combine(_folder, "secret.key");
        Assert.True(File.Exists(key));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(key));
    }
}
