using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>What each figure of the sheet is for and how this character's is worked out (RULES.md, 2), shown when it is pointed at.</summary>
internal static class SheetHelp
{
    /// <summary>What an attribute does in play (RULES.md, 2), and who needs it.</summary>
    public static LocalizedText Of(Stat stat) => stat switch
    {
        Stat.Str => T("Frapper plus fort avec une arme, soulever, forcer une porte. Pour qui se bat au corps à corps.",
            "Striking harder with a weapon, lifting, forcing a door. For whoever fights hand to hand."),
        Stat.Vit => T("Chaque point donne 3 PV ; aide aussi à résister au poison, à la maladie et à la fatigue. Utile à tous.",
            "Each point gives 3 HP; it also helps resist poison, disease and fatigue. Useful to everyone."),
        Stat.Agi => T("Éviter les coups, agir tôt dans un combat, se déplacer sans bruit, faire des acrobaties.",
            "Avoiding blows, acting early in a fight, moving silently, acrobatics."),
        Stat.Dex => T("Toucher sa cible, blesser avec un arc, fabriquer, ouvrir les serrures et désamorcer les pièges.",
            "Hitting the target, hurting with a bow, crafting, opening locks and disarming traps."),
        Stat.Int => T("Les dégâts de la magie, savoir, raisonner, remarquer ce qui cloche. Pour les mages et les curieux.",
            "Magic damage, knowledge, reasoning, noticing what is wrong. For mages and the curious."),
        _ => T("Les PM, qui paient sorts et compétences, les soins, la volonté, et les rapports avec les gens.",
            "MP, which pay for spells and skills, healing, willpower, and dealing with people."),
    };

    public static LocalizedText Attribute(CharacterStats stats, Stat stat)
    {
        int natural = stats.Sheet.Attributes[stat];
        return With(Of(stat), stats[stat], [(T("de base", "base"), natural), (T("classe, groupe, objets et état", "job, party, items and condition"), stats[stat] - natural)]);
    }

    public static LocalizedText HitPoints(CharacterStats stats) => With(
        T("Ce que le personnage encaisse avant de tomber.", "What the character can take before falling."), stats.MaxHitPoints,
        [(null, 10), (T("3 × Vitalité", "3 × Vitality"), 3 * stats[Stat.Vit]), (T("2 × niveau", "2 × level"), 2 * stats.Sheet.EarnedLevel)], Bonuses);

    public static LocalizedText MagicPoints(CharacterStats stats) => With(
        T("Ils paient les sorts et les compétences. À 0, le désespoir rend attaques et tests défavorables.", "They pay for spells and skills. At 0, despair makes attacks and checks unfavorable."), stats.MaxMagicPoints,
        [(null, 5), (T("2 × Esprit", "2 × Spirit"), 2 * stats[Stat.Spi]), (T("niveau", "level"), stats.Sheet.EarnedLevel)], Bonuses);

    public static LocalizedText Experience { get; } = T("Gagnés par la classe active ; la barre pleine, elle monte d'un niveau.", "Earned by the active job; when the bar is full, it gains a level.");

    public static LocalizedText Rank(CharacterStats stats) => LocalizedText.Create(l => l.Pick(
        $"La puissance de la classe : force des compétences, bonus d'aptitude (Rang + 2).\n{stats.Rank} = 1 + niveau {stats.Sheet.Level} ÷ 10, arrondi en dessous.\nRang de combat : {stats.CombatRank} (la moitié, arrondie au-dessus, pour une classe civile). Il compte dans la Précision, l'Esquive et les dés d'arme.",
        $"The power of the job: strength of skills, aptitude bonus (Rank + 2).\n{stats.Rank} = 1 + level {stats.Sheet.Level} ÷ 10, rounded down.\nCombat Rank: {stats.CombatRank} (half of it, rounded up, for a civilian job). It counts in Accuracy, Evasion and weapon dice."));

    public static LocalizedText Accuracy(CharacterStats stats) => With(
        T("Pour toucher avec une arme : 2d10 + Précision doit atteindre l'Esquive de la cible.", "To hit with a weapon: 2d10 + Accuracy must reach the target's Evasion."), stats.Accuracy,
        [(Terms.Name(Stat.Dex), stats[Stat.Dex]), (CombatRank, stats.CombatRank)], T("arme", "weapon"));

    public static LocalizedText Evasion(CharacterStats stats) => With(
        T("Ce qu'une attaque ennemie doit atteindre pour toucher. Se défendre donne +3 jusqu'au tour suivant.", "What an enemy attack must reach to hit. Defending gives +3 until the next turn."), stats.Evasion,
        [(null, 8), (Terms.Name(Stat.Agi), stats[Stat.Agi]), (CombatRank, stats.CombatRank)], T("équipement", "equipment"));

    public static LocalizedText Defense(CharacterStats stats) => LocalizedText.Create(l => l.Pick(
        "Ôtée aux dégâts de chaque coup reçu ; sans effet contre les sorts.\nSomme de l'armure portée : Palier × 1, 2 ou 3 au corps (légère, moyenne, lourde), + 1 avec une pièce à la tête, aux mains ou aux pieds, + Palier d'un pavois.",
        "Taken off the damage of every blow received; useless against spells.\nSum of the armor worn: Tier × 1, 2 or 3 on the body (light, medium, heavy), + 1 with a piece on the head, hands or feet, + the Tier of a tower shield."));

    private static readonly LocalizedText CombatRank = T("Rang de combat", "Combat Rank"), Bonuses = T("bonus", "bonuses");

    /// <summary>The purpose, then "12 = 8 + 3 (Agility) + 1 (Combat Rank)"; what the parts do not explain is under <paramref name="rest"/>.</summary>
    private static LocalizedText With(LocalizedText purpose, int total, IReadOnlyList<(LocalizedText? Name, int Value)> parts, LocalizedText? rest = null) => LocalizedText.Create(l =>
    {
        string text = "";
        foreach (var (name, value) in rest is null ? parts : [.. parts, (rest, total - parts.Sum(p => p.Value))])
        {
            // The first part is always written; a later one only when it changes something.
            if (text.Length > 0 && value == 0)
                continue;
            text += (text.Length > 0 ? value < 0 ? " − " : " + " : "") + (text.Length > 0 ? Math.Abs(value) : value) + (name is null ? "" : $" ({name[l]})");
        }
        return $"{purpose[l]}\n{total} = {text}";
    });

    private static LocalizedText T(string fr, string en) => new(fr, en);
}
