using Rpg.Contracts;

namespace Rpg.Web;

/// <summary>The practice fight's settings and course while the page is open in the tab: leaving it (to read the glossary) and coming back finds them as they were.</summary>
public sealed class FightDraft
{
    public string SystemId { get; set; } = "";
    /// <summary>Id of the chosen game; empty: none.</summary>
    public string Game { get; set; } = "";
    /// <summary>Who can fight in the chosen game.</summary>
    public List<DraftFighter> Cast { get; set; } = [];
    public List<DraftFighter> Party { get; } = [];
    public List<DraftFoe> Foes { get; } = [];
    /// <summary><see cref="PracticeModeDto.Id"/>; null: the first the system proposes.</summary>
    public string? Mode { get; set; }
    public string Terrain { get; set; } = "";
    public bool Rested { get; set; } = true;
    /// <summary>The settings column is folded: the fight takes the whole width.</summary>
    public bool SettingsHidden { get; set; }

    /// <summary>The fight as last seen; null: none.</summary>
    public PracticeFightDto? Fight { get; set; }
    public List<GameOutputDto> Lines { get; } = [];

    /// <summary>Another rule system: nothing of the previous one holds.</summary>
    public void Reset(string systemId)
    {
        SystemId = systemId;
        Game = Terrain = "";
        Mode = null;
        Cast = [];
        Party.Clear();
        Foes.Clear();
        Fight = null;
        Lines.Clear();
    }
}

/// <param name="GameId">The game they come from; null: a character of the library.</param>
/// <param name="Kind">hero, companion, follower, or character (of the library).</param>
public sealed record DraftFighter(string Id, string? GameId, string Name, string Summary, string Kind);

public sealed record DraftFoe(string Creature, string Name, int Count);
