using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Martial features of levels 16 to 20 in fights: the Barbarian's Indomitable Might (added to <c>CharacterStats.BuildTest</c>
/// and <c>D20TestResolver</c>, next to Reliable Talent, which it mirrors on the total instead of the natural die) and
/// Improved Brutal Strike, greater (two effects at once, <c>FightMartial.cs</c>'s <c>TakeBrutalStrike</c>); the Champion's
/// Survivor (Defy Death added to <see cref="Fight.DeathSave"/>, Heroic Rally below); the Warrior of the Open Hand's
/// Quivering Palm (its hit trigger added to <c>FightMonk.cs</c>'s <c>MonkOnHit</c>, its ending below) and the Monk's
/// Superior Defense (resistance read by <c>Fight.PlayerResists</c>); the Thief's Reflexes (the player's extra round 1 turn,
/// inserted into and removed from <c>Fight.cs</c>'s <c>_order</c>, next to the ally and lycanthrope insertions it mirrors)
/// and Elusive (no Advantage against the character, added to <c>Fight.cs</c>'s <c>BuildAttackCore</c>); the Rogue's Stroke
/// of Luck (a missed attack roll becomes a hit next to <see cref="Fight.PeerlessAim"/>, a failed save is forced to succeed
/// next to <c>Fight.LegendaryResistance</c>). Indomitable Might and the ability score increases (Primal Champion, Body and
/// Mind) need no activated ability; Three Extra Attacks and Stroke of Luck (not Rogue checks) are plain data.
/// </summary>
public sealed partial class Fight
{
    // ───────────── Champion: Survivor ─────────────

    /// <summary>Heroic Rally (Champion level 18): at the start of a Bloodied turn with at least 1 Hit Point, heal 5 plus the Constitution modifier.</summary>
    private void HeroicRally(Combatant c)
    {
        if (!c.IsPlayer || c.IsDown || !c.Bloodied || StatsOf(c).SurvivorSource is not { } survivor)
            return;
        int amount = 5 + StatsOf(c).AbilityModifier(Ability.Constitution);
        int before = c.HitPoints;
        Heal(c, amount);
        if (c.HitPoints > before)
            Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — {survivor[l]}, Résilience héroïque : {c.HitPoints - before} point(s) de vie récupéré(s).",
                $"{c.Name[l]} — {survivor[l]}, Heroic Rally: {c.HitPoints - before} Hit Point(s) regained.")));
    }

    // ───────────── Warrior of the Open Hand: Quivering Palm ─────────────

    /// <summary>Null when Quivering Palm can be planned now (not already planned, no other target under its vibrations, 4 Focus Points available).</summary>
    public LocalizedText? CanQuiveringPalm() => Try(() => PrepareQuiveringPalm());

    private void PrepareQuiveringPalm()
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || Stats().QuiveringPalmSource is null)
            throw new LocalizedException("Aptitude Paume vibratoire absente.", "No Quivering Palm feature.");
        if (c.QuiveringPalmTargetId is not null)
            throw new LocalizedException("Une créature subit déjà les vibrations de Paume vibratoire.", "A creature already carries Quivering Palm's vibrations.");
        if (c.QuiveringPalmPending)
            throw new LocalizedException("Paume vibratoire est déjà prévue.", "Quivering Palm is already planned.");
        if (RemainingFocus < 4)
            throw new LocalizedException("Paume vibratoire exige 4 points de Credo.", "Quivering Palm requires 4 Focus Points.");
    }

    /// <summary>Quivering Palm (Warrior of the Open Hand level 17): 4 Focus Points will be spent on the next Unarmed Strike hit (<c>FightMonk.cs</c>'s <c>MonkOnHit</c>).</summary>
    public void QuiveringPalm()
    {
        PrepareQuiveringPalm();
        var c = Current;
        c.QuiveringPalmPending = true;
        var source = Stats().QuiveringPalmSource!;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — {source[l]} : au prochain coup à mains nues qui touche (4 points de Credo).",
            $"{c.Name[l]} — {source[l]}: on the next Unarmed Strike hit (4 Focus Points).")));
    }

    /// <summary>Null when the vibrations of Quivering Palm can be ended now (a creature carries them, the action of this turn is free).</summary>
    public LocalizedText? CanEndQuiveringPalm() => Try(() => PrepareEndQuiveringPalm());

    private Combatant PrepareEndQuiveringPalm()
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || Stats().QuiveringPalmSource is null)
            throw new LocalizedException("Aptitude Paume vibratoire absente.", "No Quivering Palm feature.");
        if (c.QuiveringPalmTargetId is not { } id || _order.FirstOrDefault(o => o.Id == id) is not { Dead: false } target)
            throw new LocalizedException("Aucune créature ne subit les vibrations de Paume vibratoire.", "No creature carries Quivering Palm's vibrations.");
        if (c.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        return target;
    }

    /// <summary>Quivering Palm, ending the vibrations (an action): a Constitution save, 10d12 Force damage on a failure, half on a success.</summary>
    public void EndQuiveringPalm()
    {
        var target = PrepareEndQuiveringPalm();
        var c = Current;
        c.ActionUsed = true;
        c.AttacksLeft = 0;
        c.QuiveringPalmTargetId = null;
        var source = Stats().QuiveringPalmSource!;
        int dc = MonkDc();
        var save = RollSave(target, Ability.Constitution, dc, null);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — {source[l]} : les vibrations prennent fin. ", $"{c.Name[l]} — {source[l]}: the vibrations end. ")
            + D20TestText.Describe(save, SaveLabel(target, Ability.Constitution))[l]));
        bool failed = save.Success != true;
        var (value, text) = RollDamage(DiceExpression.Parse("10d12"), critical: false, greatWeapon: false);
        int amount = failed ? value : value / 2;
        if (amount > 0)
        {
            var option = new AttackOption
            {
                Id = "quivering-palm",
                Name = source,
                Melee = false,
                BuildTest = () => new D20TestSetup(new D20TestSpec(D20TestKind.AttackRoll, Ability.Wisdom)),
                DamageBonus = 0,
                DamageType = DamageType.Force,
            };
            Damage(c, option, target, amount, DamageType.Force, critical: false, LocalizedText.Invariant(text + (failed ? "" : " / 2")));
        }
        CheckOutcome();
    }

    // ───────────── Monk: Superior Defense ─────────────

    /// <summary>Null when Superior Defense can be used now (3 Focus Points available).</summary>
    public LocalizedText? CanSuperiorDefense() => Try(() => PrepareSuperiorDefense());

    private void PrepareSuperiorDefense()
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || Stats().SuperiorDefenseSource is null)
            throw new LocalizedException("Aptitude Défense supérieure absente.", "No Superior Defense feature.");
        if (RemainingFocus < 3)
            throw new LocalizedException("Défense supérieure exige 3 points de Credo.", "Superior Defense requires 3 Focus Points.");
    }

    /// <summary>Superior Defense (Monk level 18): 3 Focus Points for Resistance to all damage but Force, 1 minute or until Incapacitated (<c>Fight.PlayerResists</c>).</summary>
    public void SuperiorDefense()
    {
        PrepareSuperiorDefense();
        var c = Current;
        ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.FocusId, 3);
        c.MonkSuperiorDefenseUntilRound = Round + 10;
        var source = Stats().SuperiorDefenseSource!;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — {source[l]} (3 points de Credo) : Résistance à tous les dégâts hormis ceux de force, 1 minute.",
            $"{c.Name[l]} — {source[l]} (3 Focus Points): Resistance to all damage but Force, 1 minute.")));
    }

    // ───────────── Thief: Thief's Reflexes ─────────────

    /// <summary>Inserts the player character's extra round 1 turn (Thief's Reflexes) into <see cref="_order"/> at Initiative minus 10; returns its index.</summary>
    private int InsertThiefsReflexesTurn(LocalizedText source)
    {
        int extra = Player.Initiative - 10;
        int at = _order.FindIndex(c => c != Player && c.Initiative < extra);
        if (at < 0)
            at = _order.Count;
        _order.Insert(at, Player);
        Say(LocalizedText.Create(l => l.Pick($"{Player.Name[l]} — {source[l]} : un second tour ce round, à l’Initiative {extra}.",
            $"{Player.Name[l]} — {source[l]}: a second turn this round, at Initiative {extra}.")));
        return at;
    }

    // ───────────── Rogue: Stroke of Luck ─────────────

    /// <summary>Stroke of Luck, attack rolls: once per Short or Long Rest, a missed attack roll becomes a hit.</summary>
    private bool StrokeOfLuckAttack(Combatant attacker)
    {
        if (StatsOf(attacker).StrokeOfLuck is not { } feature || StatsOf(attacker).RemainingUses(feature) == 0)
            return false;
        attacker.Sheet = attacker.Sheet.WithExpendedUse(feature.Id);
        Say(LocalizedText.Create(l => $"  {attacker.Name[l]}" + l.Pick(" — Coup de chance : le jet d’attaque devient un 20.", " — Stroke of Luck: the attack roll becomes a 20.")));
        return true;
    }

    /// <summary>Stroke of Luck, saving throws: once per Short or Long Rest, a failed save is turned into a success.</summary>
    private D20TestResult StrokeOfLuckSave(Combatant c, D20TestResult result)
    {
        if (!c.IsPlayer || result.Success != false || Stats().StrokeOfLuck is not { } feature || Stats().RemainingUses(feature) == 0)
            return result;
        ActorSheet = ActorSheet.WithExpendedUse(feature.Id);
        Say(LocalizedText.Create(l => $"  {c.Name[l]}" + l.Pick(" — Coup de chance : le jet de sauvegarde devient un 20.", " — Stroke of Luck: the saving throw becomes a 20.")));
        return result with { ForcedSuccess = true };
    }
}
