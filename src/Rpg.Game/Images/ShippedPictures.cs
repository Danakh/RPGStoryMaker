using System.Reflection;
using System.Text.Json;

namespace Rpg.Game.Images;

/// <summary>
/// The pictures shipped with a rule system: its creatures, and the named characters of its worlds, campaigns and adventures.
/// The files are static files of the system's project (<c>wwwroot/portraits</c>), which the page fetches one by one when it shows
/// them, never part of the assemblies; what exists is read from the prompts they were drawn from (<c>pictures/prompts.json</c>,
/// embedded; drawn by <c>tools/pictures.py</c>).
/// </summary>
public sealed class ShippedPictures
{
    public static ShippedPictures None { get; } = new("", new([], []));

    private readonly string _address;
    private readonly Prompts _prompts;

    private ShippedPictures(string address, Prompts prompts) => (_address, _prompts) = (address, prompts);

    /// <param name="Monsters">By creature id.</param>
    /// <param name="Npcs">By content id and NPC id: "willowford-shrine/bertha".</param>
    private sealed record Prompts(Dictionary<string, JsonElement> Monsters, Dictionary<string, JsonElement> Npcs);

    /// <summary>The pictures of the system in <paramref name="assembly"/>, whose prompts are embedded as <paramref name="resource"/>.</summary>
    public static ShippedPictures Load(Assembly assembly, string resource)
    {
        using var stream = assembly.GetManifestResourceStream(resource) ?? throw new InvalidOperationException($"Missing resource: {resource}.");
        return new($"_content/{assembly.GetName().Name}/portraits/", JsonSerializer.Deserialize<Prompts>(stream, JsonSerializerOptions.Web)!);
    }

    /// <summary>
    /// Address, relative to the page, of the picture of a creature; null: none. Those written once per level ("draconic-spirit-7")
    /// share the picture of their kind ("draconic-spirit").
    /// </summary>
    public string? Creature(string? id) => id is null ? null
        : _prompts.Monsters.ContainsKey(id) ? $"{_address}monsters/{id}.webp"
        : id.LastIndexOf('-') is > 0 and var dash && int.TryParse(id.AsSpan(dash + 1), out _) ? Creature(id[..dash])
        : null;

    /// <summary>The portrait of the NPC <paramref name="npc"/> of a world, a campaign or an adventure; null: none.</summary>
    public ShippedPicture? Person(string content, string npc) => _prompts.Npcs.TryGetValue($"{content}/{npc}", out var prompt)
        ? new($"{_address}npcs/{content}/{npc}.webp", prompt.ValueKind == JsonValueKind.String ? prompt.GetString()! : prompt.GetProperty("prompt").GetString()!)
        : null;

    /// <summary>Every picture, as its path under <c>wwwroot/portraits</c>.</summary>
    public IEnumerable<string> Files => _prompts.Monsters.Keys.Select(id => $"monsters/{id}.webp").Concat(_prompts.Npcs.Keys.Select(id => $"npcs/{id}.webp"));
}

/// <summary>A shipped portrait: its address relative to the page, and the prompt it was drawn from.</summary>
public sealed record ShippedPicture(string Address, string Prompt);
