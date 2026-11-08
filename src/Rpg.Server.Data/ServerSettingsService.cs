using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;

namespace Rpg.Server.Data;

/// <summary>Server Test Model as set in ORACLE Server: offered to every player or not, LM Studio's URL, the preferred model.</summary>
/// <param name="Url">LM Studio's OpenAI-compatible URL on the server's machine; empty = the server's default.</param>
/// <param name="Model">Model to use when it is loaded; empty = whatever model is loaded.</param>
public sealed record ServerTestModelSettings(bool Enabled = true, string Url = "", string Model = "");

/// <summary>
/// Settings of the server kept in the database (table ServerSettings), written by ORACLE Server and read by the server on every
/// use: a change applies without restarting.
/// </summary>
public sealed class ServerSettingsService(OracleDatabase database)
{
    private const string TestEnabled = "ServerTestModel.Enabled";
    private const string TestUrl = "ServerTestModel.Url";
    private const string TestModel = "ServerTestModel.Model";
    private const string ManagerKey = "Manager.Key";

    private Dictionary<string, string> All()
    {
        using var context = database.CreateContext();
        return context.ServerSettings.AsNoTracking().ToDictionary(s => s.Key, s => s.Value);
    }

    private void Set(params (string Key, string Value)[] values)
    {
        using var context = database.CreateContext();
        foreach (var (key, value) in values)
        {
            var setting = context.ServerSettings.SingleOrDefault(s => s.Key == key);
            if (setting is null)
                context.ServerSettings.Add(new ServerSetting { Key = key, Value = value });
            else
                setting.Value = value;
        }
        context.SaveChanges();
    }

    public ServerTestModelSettings ServerTestModel()
    {
        var all = All();
        return new ServerTestModelSettings(
            !all.TryGetValue(TestEnabled, out var enabled) || enabled != "false",
            all.GetValueOrDefault(TestUrl, ""),
            all.GetValueOrDefault(TestModel, ""));
    }

    public void SetServerTestModel(ServerTestModelSettings settings) =>
        Set((TestEnabled, settings.Enabled ? "true" : "false"), (TestUrl, settings.Url.Trim()), (TestModel, settings.Model.Trim()));

    /// <summary>
    /// The secret ORACLE Server sends to the server's local management routes (header <c>X-Oracle-Manager</c>); created on first use.
    /// </summary>
    public string ManagementKey()
    {
        if (All().TryGetValue(ManagerKey, out var key) && key.Length > 0)
            return key;
        key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        Set((ManagerKey, key));
        return key;
    }
}
