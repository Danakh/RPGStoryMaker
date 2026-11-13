using Rpg.Localization;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Creatures summoned during a fight (<see cref="Fight.AddAlly"/>): they join the party's side, act after their summoner, and
/// vanish with the Concentration that holds them; those no Concentration holds stay with the party afterwards
/// (<see cref="Fight.Summoned"/> → <see cref="Rpg.Game.Rules.IEncounter.Summoned"/>).
/// </summary>
public sealed partial class Fight
{
    /// <summary>The key of the steed a party character summons with Find Steed (the same out of fights).</summary>
    public static string SteedKey(Characters.CharacterSheet caster) => "find-steed:" + caster.Id;

    /// <summary>"Monture de Thorin" / "Thorin’s Steed".</summary>
    public static LocalizedText SteedName(string caster) => LocalizedText.Create(l => l.Pick($"Monture de {caster}", $"{caster}’s Steed"));

    /// <summary>Find Steed cast in the fight: the Otherworldly Steed of the slot's level, replacing the caster's previous steed.</summary>
    internal void SummonSteed(SpecialCast cast)
    {
        if (_catalog.Monsters.GetValueOrDefault(Summons.SteedId(Math.Max(cast.Plan.SlotLevel, cast.Spell.Level))) is not { } steed)
            return;
        AddAlly(SteedName(cast.Caster.Sheet.Name), steed, cast.Caster, SteedKey(cast.Caster.Sheet));
    }
}
