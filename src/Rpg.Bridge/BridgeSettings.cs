using Rpg.AI.Configuration;
using Rpg.Desktop;

namespace Rpg.Bridge;

/// <summary>
/// Settings of the bridge, in the user's folder (%APPDATA%\ORACLE\bridge\bridge.json). Secrets are encrypted
/// (<see cref="SecretProtector"/>): the password only with "Remember me", the token, the modules' API keys. The API keys and
/// local addresses never leave this machine.
/// </summary>
public sealed class BridgeSettings
{
    public string ServerUrl { get; set; } = "";
    public string Email { get; set; } = "";
    public bool Remember { get; set; }
    public string ProtectedPassword { get; set; } = "";
    public string ProtectedToken { get; set; } = "";
    public string Language { get; set; } = "";
    public List<ModelSettings> Modules { get; set; } = [];

    public static JsonFile<BridgeSettings> File() => new(Path.Combine(JsonFile<BridgeSettings>.ApplicationFolder("bridge"), "bridge.json"));

    public static SecretProtector Secrets() => new(JsonFile<BridgeSettings>.ApplicationFolder("bridge"), SystemKeychain.ForThisSystem());
}
