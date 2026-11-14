using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Pipes calling creatures (<see cref="CallItemUse"/>, Pipes of the Sewers): playing them (Magic action) and calling swarms
/// with their charges (Bonus Action), the swarms swayed by the music fighting at the piper's side while the piper keeps
/// playing, and the rats Indifferent to the piper.
/// </summary>
public sealed partial class Fight
{
    /// <summary>The carried pipes <paramref name="item"/> names, or null.</summary>
    private GearDefinition? PipesOf(string item) => FindConsumable(item) is { Use: CallItemUse } gear ? gear : null;

    /// <summary>The creatures <paramref name="piper"/>'s pipes hold now (fighting at their side).</summary>
    private IEnumerable<Combatant> Swayed(Combatant piper) => Allies.Where(a => !a.Dead && a.SummonedBy == piper.Id && a.SummonItem is { } item
        && _catalog.Items.GetValueOrDefault(item) is GearDefinition { Use: CallItemUse });

    /// <summary>
    /// Checks playing <paramref name="gear"/> calling <paramref name="count"/> creatures (null: one, or none while some already
    /// follow the music); the number of creatures called.
    /// </summary>
    private int PreparePipes(GearDefinition gear, int? count)
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer)
            throw new InvalidOperationException("Only party characters use items.");
        if (WildShapeBeast is not null)
            throw new LocalizedException("Impossible en Forme sauvage.", "Impossible in Wild Shape.");
        var use = (CallItemUse)gear.Use!;
        if (gear.Attunement && !Stats().Attuned.Contains(gear))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{gear.Name[l]} demande d’être équipé et harmonisé.", $"{gear.Name[l]} must be equipped and attuned.")));
        if (c.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée (action Magie).", "This turn’s action is already used (Magic action).");
        bool holding = Swayed(c).Any();
        int called = count ?? (holding ? 0 : 1);
        if (called < 0 || called > use.MaxCharges)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"De 1 à {use.MaxCharges} charges : utiliser {gear.Id} <nombre>.", $"From 1 to {use.MaxCharges} charges: use {gear.Id} <number>.")));
        if (called == 0 && !holding)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Aucune créature ne suit la musique : utiliser {gear.Id} 1 pour en appeler une.",
                $"No creature follows the music: use {gear.Id} 1 to call one.")));
        int left = MagicItems.ChargesLeft(ActorSheet, gear);
        if (called > left)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{gear.Name[l]} n’a que {left} charge(s) (elles reviennent à l’aube).", $"{gear.Name[l]} has only {left} charge(s) (they return at dawn).")));
        if (called > 0 && c.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée (dépenser les charges).", "This turn’s Bonus Action is already used (spending the charges).");
        return called;
    }

    /// <summary>
    /// Plays the pipes (Magic action): the creatures they sway keep following the piper this round; <paramref name="count"/>
    /// charges spent (Bonus Action) call as many creatures, each saving against the music or joining the piper's side.
    /// </summary>
    private void PlayPipes(GearDefinition gear, int? count)
    {
        int called = PreparePipes(gear, count);
        var c = Current;
        var use = (CallItemUse)gear.Use!;
        UseAction();
        c.PlayedPipes = true;
        if (called == 0)
        {
            Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} joue de {gear.Name[l]} (action Magie) : ", $"{c.Name[l]} plays {gear.Name[l]} (Magic action): ")
                + string.Join(", ", Swayed(c).Select(a => a.Name[l])) + l.Pick(" lui obéit toujours.", " still obeys.")));
            return;
        }
        c.BonusActionUsed = true;
        for (int i = 0; i < called; i++)
            ActorSheet = MagicItems.SpendCharge(ActorSheet, gear.Id);
        var monster = _catalog.Monsters[use.Creature];
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} joue de {gear.Name[l]} (action Magie) et dépense {called} charge(s) (action Bonus) : {called} × {monster.Name[l]} accourt vers la musique",
                $"{c.Name[l]} plays {gear.Name[l]} (Magic action) and spends {called} charge(s) (Bonus Action): {called} × {monster.Name[l]} rush toward the music")
            + l.Pick($" — {MagicItems.ChargesLeft(ActorSheet, gear)} charge(s) restante(s).", $" — {MagicItems.ChargesLeft(ActorSheet, gear)} charge(s) left.")));
        for (int i = 0; i < called; i++)
        {
            var setup = new D20TestSetup(D20TestSpec.Save(use.Ability, use.Dc)).AddModifier(RulesText.Abbreviation(use.Ability), monster.SavingThrow(use.Ability));
            var result = D20TestResolver.Resolve(setup, _random);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, LocalizedText.Create(lang => lang.Pick(
                $"{monster.Name[lang]}, jet de sauvegarde {RulesText.OfAbility(use.Ability)}", $"{monster.Name[lang]}, {RulesText.Name(use.Ability)[lang]} saving throw")))[l]));
            if (result.Success == true)
                Say(LocalizedText.Create(l => l.Pick($"  {monster.Name[l]} résiste à la mélodie et s’en va.", $"  {monster.Name[l]} resists the tune and goes its way.")));
            else
                AddAlly(monster.Name, monster, c, $"item:{gear.Id}:{_order.Count}", item: gear.Id);
        }
    }

    /// <summary>The end of a piper's turn: without the pipes played this turn, the swarms they swayed go their way.</summary>
    private void PipesAtTurnEnd(Combatant c)
    {
        if (!c.IsPlayer || c.PlayedPipes)
            return;
        foreach (var swarm in Swayed(c).ToList())
        {
            Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} ne joue plus de la flûte : {swarm.Name[l]} n’obéit plus et s’en va.",
                $"{c.Name[l]} no longer plays the pipes: {swarm.Name[l]} stops obeying and goes its way.")));
            Vanish(swarm);
        }
    }

    /// <summary>
    /// Whether <paramref name="monster"/> leaves <paramref name="target"/> alone: an Indifferent creature (rats) toward a party
    /// character attuned to pipes swaying them (<see cref="CallItemUse.Indifferent"/>) who has not attacked nor harmed it.
    /// </summary>
    public bool IndifferentTo(Combatant monster, Combatant target) =>
        monster.IsEnemy && monster.Monster is { } m && target.IsPlayer && !monster.ThreatenedBy.Contains(target.Id)
        && StatsOf(target).Attuned.Any(i => i is GearDefinition { Use: CallItemUse call } && call.Indifferent.Contains(m.Id));

    /// <summary>A party member attacked or harmed an enemy: it is no longer Indifferent to them.</summary>
    private static void Threaten(Combatant attacker, Combatant target)
    {
        if (attacker.OnPartySide && target.IsEnemy && !target.ThreatenedBy.Contains(attacker.Id))
            target.ThreatenedBy = [.. target.ThreatenedBy, attacker.Id];
    }
}
