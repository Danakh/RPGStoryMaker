using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Spells of level 8 that need rules of their own: Earthquake's tremor, Maze's banishment, Power Word Stun's automatic
/// Stun, Antimagic Field, Holy Aura, Mind Blank and Animal Shapes told by the GM (handlers registered in
/// <see cref="Fight.SpecialSpells"/> through <see cref="Level8Specials"/>).
/// </summary>
public sealed partial class Fight
{
    // ───────────── Earthquake ─────────────

    /// <summary>
    /// Earthquake: every enemy saves against Dexterity or has the Prone condition. The game's rule: resolved once at cast
    /// (not repeated at the end of every one of the caster's turns), and the Fissures/Structures options are not played.
    /// </summary>
    private void TremorEveryEnemy(SpecialCast cast)
    {
        foreach (var enemy in cast.Caught ?? Enemies.Where(e => !e.Dead).ToList())
        {
            var result = RollSave(enemy, Ability.Dexterity, cast.Dc, Condition.Prone, magical: true);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(enemy, Ability.Dexterity))[l]));
            if (result.Success != true)
                Inflict(enemy, Condition.Prone, cast.Spell.Name);
        }
    }

    // ───────────── Power Word Stun ─────────────

    /// <summary>Power Word Stun: "If the target has 150 Hit Points or fewer, it has the Stunned condition".</summary>
    private const int PowerWordStunMaximum = 150;

    /// <summary>
    /// Power Word Stun: no saving throw on the cast itself. At 150 Hit Points or fewer the target is Stunned (its own
    /// Constitution save, repeated at the end of its turns, ends it: <see cref="Hold"/>); otherwise its Speed drops to 0
    /// until the caster's next turn, which the game only tells (no 1-round Speed tracking).
    /// </summary>
    private void PowerWordStun(SpecialCast cast)
    {
        var target = cast.Target!;
        if (target.HitPoints <= PowerWordStunMaximum)
        {
            Inflict(target, Condition.Stunned, cast.Spell.Name);
            Hold(target, cast.Dc, Condition.Stunned, Ability.Constitution);
            Say(cast.Line(l => l.Pick($"{target.Name[l]} est Étourdi (JS de Constitution à la fin de ses tours pour y mettre fin).",
                $"{target.Name[l]} has the Stunned condition (a Constitution save at the end of its turns ends it).")));
        }
        else
            Say(cast.Line(l => l.Pick($"{target.Name[l]} a plus de 150 points de vie : sa Vitesse tombe à 0 jusqu’au début de votre prochain tour.",
                $"{target.Name[l]} has more than 150 Hit Points: its Speed drops to 0 until the start of your next turn.")));
    }

    /// <summary>The handlers of the level 8 special spells.</summary>
    internal static IReadOnlyList<SpecialSpell> Level8Specials { get; } =
    [
        new("animal-shapes")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("chaque créature consentante que vous voyez à portée se transforme en Bête de taille G ou inférieure, FP 4 ou moins, de votre choix (24 heures) ; points de vie, dés de vie, type, alignement et Intelligence/Sagesse/Charisme restent les siens.",
                "each willing creature you can see within range shape-shifts into a Large or smaller Beast of your choice, Challenge Rating 4 or lower (24 hours); Hit Points, Hit Point Dice, creature type, alignment and Intelligence/Wisdom/Charisma stay its own.")),
        },
        new("antimagic-field")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("une Émanation de 3 m où nul ne peut lancer de sort, entreprendre l’action Magie ni produire d’effet magique ; les sorts en cours y sont réprimés (Concentration, jusqu’à 1 heure).",
                "a 10-foot Emanation where no one can cast spells, take Magic actions or create other magical effects; ongoing spells are suppressed there (Concentration, up to 1 hour).")),
        },
        // Advantage on saving throws and Disadvantage on attack rolls against the caster: RollSaveCore and the attack setup (Fight.cs), by HasEffect("holy-aura").
        new("holy-aura")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("vous avez l’Avantage aux jets de sauvegarde et les adversaires ont le Désavantage aux jets d’attaque contre vous (le jeu se limite à vous-même, pas à toute l’Émanation de 9 m) ; un Fiélon ou un Mort-vivant qui vous touche au corps à corps risque d’être Aveuglé — raconté par le MJ (Concentration, jusqu’à 1 minute).",
                "you have Advantage on saving throws and enemies have Disadvantage on attack rolls against you (the game is limited to yourself, not the whole 30-foot Emanation); a Fiend or an Undead hitting you in melee risks the Blinded condition — told by the GM (Concentration, up to 1 minute).")),
        },
        // Immunity to the Charmed condition is real (CharacterEvaluator, by ActiveSpells); the Psychic damage immunity and the anti-scrying/thought-reading effects are told.
        new("mind-blank")
        {
            TargetsAlly = true,
            Cast = (fight, cast) =>
            {
                var who = cast.Target ?? cast.Caster;
                fight.Say(cast.Line(l => l.Pick($"{who.Name[l]} a l’Immunité contre l’état Charmé (réellement jouée) et contre les dégâts psychiques (racontée), et échappe à toute détection ou lecture de pensée, même par le sort souhait (24 heures).",
                    $"{who.Name[l]} has Immunity to the Charmed condition (really played) and to Psychic damage (told), and is unaffected by any detection or thought-reading, even the Wish spell (24 hours).")));
            },
        },
        new("earthquake") { Cast = (fight, cast) => fight.TremorEveryEnemy(cast) },
        new("maze")
        {
            NeedsEnemy = true,
            Cast = (fight, cast) =>
            {
                var target = cast.Target!;
                target.ConcentrationBy = cast.Caster.Id;
                fight.Inflict(target, Condition.Incapacitated, cast.Spell.Name);
                target.SpellConditions = [.. target.SpellConditions, nameof(Condition.Incapacitated)];
                fight.Say(cast.Line(l => l.Pick(
                    $"{target.Name[l]} est banni dans un demi-plan labyrinthique et ne peut rien faire (Concentration, jusqu’à 10 minutes) ; le jeu ignore sa tentative d’évasion (test d’Intelligence (Investigation) DD 20).",
                    $"{target.Name[l]} is banished into a labyrinthine demiplane and can do nothing (Concentration, up to 10 minutes); the game does not play its escape attempt (DC 20 Intelligence (Investigation) check).")));
            },
        },
        new("power-word-stun") { NeedsEnemy = true, ForMonsters = true, Cast = (fight, cast) => fight.PowerWordStun(cast) },
    ];
}
