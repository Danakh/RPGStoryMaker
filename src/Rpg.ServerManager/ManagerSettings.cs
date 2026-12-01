using Rpg.AI.Configuration;
using System.Text.Json.Serialization;
using Rpg.Desktop;

namespace Rpg.ServerManager;

/// <summary>
/// Settings of Soroto Server (%APPDATA%\Soroto\server\server.json): where the repository, the database and the saves are, the
/// port, and the commit last published. Defaults follow the repository's layout: server published in publish\server, its data
/// (database, LLM and admin settings) in publish\data, saves in saves\.
/// </summary>
public sealed class ManagerSettings
{
    public string RepositoryRoot { get; set; } = "";
    public string DatabasePath { get; set; } = "";
    public string SavesPath { get; set; } = "";
    public int Port { get; set; } = 7019;
    public string LastPublishedCommit { get; set; } = "";
    public string Language { get; set; } = "";
    /// <summary>Address given in invitation links (e.g. http://soroto.example.com:7019); empty = this machine's name and the port.</summary>
    public string PublicAddress { get; set; } = "";
    /// <summary>HTTPS port (0 = no HTTPS); needs <see cref="CertificatePath"/> (a .pfx file). HTTP then redirects to HTTPS.</summary>
    public int HttpsPort { get; set; }
    public string CertificatePath { get; set; } = "";
    /// <summary>The certificate's password, encrypted (<see cref="SecretProtector"/>).</summary>
    public string ProtectedCertificatePassword { get; set; } = "";
    /// <summary>Addresses of a reverse proxy in front of the server (IIS, Caddy…), comma-separated; empty = none.</summary>
    public string KnownProxies { get; set; } = "";
    /// <summary>Publishes the bridge again (every platform) when an update of the sources arrives.</summary>
    public bool PublishBridgeOnUpdate { get; set; } = true;
    /// <summary>The commit the bridge's builds were last published from (empty = never by Soroto Server).</summary>
    public string LastBridgeCommit { get; set; } = "";

    [JsonIgnore]
    public bool UsesHttps => HttpsPort > 0 && CertificatePath.Trim().Length > 0;

    [JsonIgnore]
    public string LogFolder => Path.Combine(DataFolder, "logs");

    [JsonIgnore]
    public string PublishFolder => Path.Combine(RepositoryRoot, "publish", "server");
    /// <summary>The bridge's builds, one folder per platform, offered for download by the server (publishBridge.bat writes there too).</summary>
    [JsonIgnore]
    public string BridgeFolder => Path.Combine(RepositoryRoot, "publish", "bridge");
    [JsonIgnore]
    public string DataFolder => Path.Combine(RepositoryRoot, "publish", "data");
    [JsonIgnore]
    public string ServerExecutable => Path.Combine(PublishFolder, OperatingSystem.IsWindows() ? "Rpg.Server.exe" : "Rpg.Server");

    [JsonIgnore]
    public string InvitationBase => (PublicAddress.Trim().Length > 0 ? PublicAddress.Trim() : $"http://{Environment.MachineName.ToLowerInvariant()}:{Port}").TrimEnd('/');

    /// <summary>The settings file; the SOROTO_SERVER_SETTINGS variable points elsewhere (a trial run that must not touch the real settings).</summary>
    public static JsonFile<ManagerSettings> File() => new(Environment.GetEnvironmentVariable("SOROTO_SERVER_SETTINGS") is { Length: > 0 } path
        ? path
        : Path.Combine(JsonFile<ManagerSettings>.ApplicationFolder("server"), "server.json"));

    /// <summary>Fills what is missing from the repository found above the application's folder (or the working directory).</summary>
    public ManagerSettings WithDefaults()
    {
        if (RepositoryRoot.Length == 0 || !System.IO.File.Exists(Path.Combine(RepositoryRoot, "Rpg.slnx")))
            RepositoryRoot = FindRepository(AppContext.BaseDirectory) ?? FindRepository(Environment.CurrentDirectory) ?? RepositoryRoot;
        if (DatabasePath.Length == 0)
            DatabasePath = Path.Combine(DataFolder, Rpg.Server.Data.SorotoDatabase.FileName);
        if (SavesPath.Length == 0)
            SavesPath = Path.Combine(RepositoryRoot, "saves");
        return this;
    }

    public static string? FindRepository(string start)
    {
        for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            if (System.IO.File.Exists(Path.Combine(directory.FullName, "Rpg.slnx")))
                return directory.FullName;
        return null;
    }
}
