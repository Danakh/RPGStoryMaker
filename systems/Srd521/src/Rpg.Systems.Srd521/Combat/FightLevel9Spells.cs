using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Spells of level 9 that need rules of their own: Foresight's Advantage (read directly from <c>ActiveSpells</c> in
/// <see cref="CharacterStats.BuildTest"/> and <see cref="Fight.BuildAttack"/>, so only its narration lives here), Mass Heal,
/// Power Word Heal, Power Word Kill, and Wish (handlers registered in <see cref="Fight.SpecialSpells"/> through
/// <see cref="Level9Specials"/>). True Resurrection reuses <c>Magic.Resurrection</c> (<see cref="FightResurrection"/>), not
/// rewritten here. Meteor Swarm and Weird are plain <c>save</c> data, no handler. Astral Projection, Gate, Imprisonment,
/// Prismatic Wall, Shapechange, Storm of Vengeance, Time Stop and True Polymorph are purely narrative (no <c>effect</c> field
/// at all), like the SRD's own Polymorph: too arbitrary (an improvised creature, an alternate plane, a GM-adjudicated ward or
/// reality-reshaping) for the engine to play, and the GM narrates them from the generic "casts &lt;spell&gt;" log line.
/// </summary>
public sealed partial class Fight
{
    // ───────────── Mass Heal ─────────────

    /// <summary>
    /// Mass Heal: up to 700 Hit Points divided among the party, Blinded/Deafened/Poisoned removed from whoever is healed. The
    /// game's rule: the engine distributes the pool itself (the player cannot be asked mid-cast), most wounded first.
    /// </summary>
    private void MassHeal(SpecialCast cast)
    {
        int pool = 700;
        var healed = new List<(Combatant Who, int Amount)>();
        foreach (var p in Party.Where(p => !p.Dead).OrderByDescending(p => p.MaxHitPoints - p.HitPoints))
        {
            if (pool <= 0)
                break;
            int missing = p.MaxHitPoints - p.HitPoints;
            if (missing <= 0)
                continue;
            int amount = Heal(p, Math.Min(missing, pool));
            if (amount <= 0)
                continue;
            pool -= amount;
            p.Conditions = p.Conditions.Without(Condition.Blinded).Without(Condition.Deafened).Without(Condition.Poisoned);
            healed.Add((p, amount));
        }
        Say(cast.Line(l => healed.Count == 0
            ? l.Pick("personne n’a besoin d’être soigné.", "nobody needs healing.")
            : string.Join(", ", healed.Select(h => l.Pick($"{h.Who.Name[l]} +{h.Amount} PV ({h.Who.HitPoints}/{h.Who.MaxHitPoints})", $"{h.Who.Name[l]} +{h.Amount} HP ({h.Who.HitPoints}/{h.Who.MaxHitPoints})"))) + "."));
    }

    // ───────────── Power Word Heal ─────────────

    private static readonly Condition[] PowerWordHealEnds = [Condition.Charmed, Condition.Frightened, Condition.Paralyzed, Condition.Poisoned, Condition.Stunned];

    /// <summary>Power Word Heal: the target regains all its Hit Points; Charmed/Frightened/Paralyzed/Poisoned/Stunned end, and it stands up from Prone.</summary>
    private void PowerWordHeal(SpecialCast cast)
    {
        var target = cast.Target ?? cast.Caster;
        int healed = Heal(target, target.MaxHitPoints);
        var ended = PowerWordHealEnds.Where(target.Conditions.Has).ToList();
        foreach (var condition in ended)
            target.Conditions = target.Conditions.Without(condition);
        bool stood = false;
        // The game's rule: standing up is strictly beneficial, so the engine always takes this optional Reaction for the target.
        if (target.Conditions.Has(Condition.Prone) && !target.ReactionUsed)
        {
            target.Conditions = target.Conditions.Without(Condition.Prone);
            target.ReactionUsed = true;
            stood = true;
        }
        Say(cast.Line(l => $"{target.Name[l]} +{healed} PV ({target.HitPoints}/{target.MaxHitPoints})"
            + (ended.Count == 0 ? "" : ", " + string.Join(", ", ended.Select(c => RulesText.Name(c)[l])))
            + (stood ? l.Pick(", se relève", ", stands up") : "") + "."));
    }

    // ───────────── Power Word Kill ─────────────

    /// <summary>Power Word Kill: no save — 100 Hit Points or fewer and the target dies outright; otherwise 12d12 Psychic damage.</summary>
    private void PowerWordKill(SpecialCast cast)
    {
        var target = cast.Target!;
        if (target.HitPoints <= 100)
        {
            Threaten(cast.Caster, target);
            target.Noticed = true;
            target.HitPoints = 0;
            target.Dead = true;
            Say(cast.Line(l => l.Pick($"{target.Name[l]} (100 points de vie ou moins) meurt sur-le-champ.", $"{target.Name[l]} (100 Hit Points or fewer) dies outright.")));
            CheckOutcome();
            return;
        }
        var (value, text) = RollDamage(DiceExpression.Parse("12d12"), critical: false, greatWeapon: false);
        Say(cast.Line(l => l.Pick($"{target.Name[l]} (plus de 100 points de vie) résiste à la mort : ", $"{target.Name[l]} (more than 100 Hit Points) resists death: ") + text));
        Damage(cast.Caster, SpellSource(cast.Spell, DamageType.Psychic), target, value, DamageType.Psychic, critical: false, LocalizedText.Invariant(text));
    }

    // ───────────── Wish ─────────────

    /// <summary>Wish's stress (<see cref="Magic.Wish.StressEffect"/>): 1d10 Necrotic damage per level of <paramref name="cast"/>, unavoidable.</summary>
    private void ApplyWishStress(Combatant pc, SpellDefinition cast)
    {
        if (cast.Level <= 0 || !Wish.IsStressed(pc.Sheet))
            return;
        var (value, text) = RollDamage(DiceExpression.Parse($"{cast.Level}d10"), critical: false, greatWeapon: false);
        Say(LocalizedText.Create(l => l.Pick($"  Le contrecoup de Souhait : {text} dégâts nécrotiques à {pc.Name[l]}.", $"  Wish’s stress: {text} Necrotic damage to {pc.Name[l]}.")));
        Damage(pc, SpellSource(cast, DamageType.Necrotic), pc, value, DamageType.Necrotic, critical: false, LocalizedText.Invariant(text));
    }

    /// <summary>
    /// Wish's "alter reality" uses (object creation, instant health, resistance, spell immunity, feat swap, roll redo, reshape
    /// reality): every one of them is narrated by the GM from here, since their scope is the GM's to adjudicate. The stress
    /// (<see cref="Magic.Wish"/>) is the one part the SRD gives numbers for, so the engine applies it: Strength 3 for 2d4 days,
    /// Necrotic damage per spell level on every later cast until the next Long Rest, and a 33 percent chance Wish can never be
    /// cast again.
    /// </summary>
    private void AlterReality(SpecialCast cast)
    {
        var pc = cast.Caster;
        int days = _random.NextInt(1, 4) + _random.NextInt(1, 4);
        pc.Sheet = pc.Sheet.WithEffect(new TimedEffect(Wish.WeaknessEffect, EffectEnd.Timer, days * 24 * 60))
            .WithEffect(new TimedEffect(Wish.StressEffect, EffectEnd.Long));
        bool burned = _random.NextInt(1, 100) <= 33;
        if (burned)
            pc.Sheet = pc.Sheet with { WishExhausted = true };
        Say(cast.Line(l => l.Pick(
            $"la réalité se plie à votre demande (racontée par le MJ) ; le contrecoup : Force 3 pendant {days} jours, dégâts nécrotiques par niveau de sort jusqu’au prochain Repos long"
                + (burned ? ", et vous ne pourrez plus jamais relancer Souhait." : "."),
            $"reality bends to your request (narrated by the GM); the stress: Strength 3 for {days} days, Necrotic damage per spell level until the next Long Rest"
                + (burned ? ", and you can never cast Wish again." : "."))));
    }

    /// <summary>
    /// Wish's basic use: duplicating <paramref name="innerSpellId"/> exactly as it would be cast, free of its normal
    /// requirements (SRD: "you don’t need to meet any requirements... including costly components"). The game's rule limits
    /// this to a spell of level 8 or lower with no costly component and a combat effect the engine plays (attack, save, heal,
    /// missiles, rays, or a special effect usable in this fight), cast with a spell slot's worth of Action — no stress, per
    /// the SRD's "simplest use". Every other use of Wish is cast plainly ("cast wish") and goes through <see cref="AlterReality"/>.
    /// </summary>
    public void CastWishSpell(string innerSpellId, string? targetId = null, bool scroll = false)
    {
        EnsureCanAct();
        var pc = Current;
        if (!pc.IsPlayer)
            throw new LocalizedException("Seul le personnage lance des sorts.", "Only the character casts spells.");
        if (!_catalog.Spells.TryGetValue(Wish.Id, out var wish))
            throw new LocalizedException("Sort inconnu : « wish ».", "Unknown spell: \"wish\".");
        if (ActorSheet.WishExhausted)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{pc.Name[l]} a subi le contrecoup de {wish.Name[l]} : il ne peut plus jamais le lancer.", $"{pc.Name[l]} suffered {wish.Name[l]}’s backlash: they can never cast it again.")));
        var inner = Spellcasting.Find(_catalog, innerSpellId)
            ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Sort inconnu : « {innerSpellId} ».", $"Unknown spell: \"{innerSpellId}\".")));
        if (inner.Id == wish.Id || inner.Level > 8)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{wish.Name[l]} ne peut dupliquer qu’un sort de niveau 8 ou moins : pas {inner.Name[l]}.", $"{wish.Name[l]} can duplicate only a spell of level 8 or lower, not {inner.Name[l]}.")));
        if (inner.MaterialCostGp is not null)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{inner.Name[l]} a une composante coûteuse : {wish.Name[l]} ne la duplique pas ainsi.", $"{inner.Name[l]} has a costly component: {wish.Name[l]} does not duplicate it this way.")));
        if (inner.Effect is null || inner.CastingTime is not (SpellCastingTime.Action or SpellCastingTime.BonusAction) || !UsableInThisFight(inner))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{inner.Name[l]} n’a pas d’effet que {wish.Name[l]} puisse jouer ainsi en combat.", $"{inner.Name[l]} has no effect {wish.Name[l]} can play this way in a fight.")));

        bool bonus = wish.CastingTime == SpellCastingTime.BonusAction;
        if (bonus ? pc.BonusActionUsed : pc.ActionUsed)
            throw new LocalizedException(bonus
                ? new LocalizedText("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.")
                : new LocalizedText("L’action de ce tour est déjà utilisée.", "This turn’s action is already used."));

        var wishPlan = scroll ? Spellcasting.PlanScroll(Stats(), wish) : Spellcasting.Plan(Stats(), wish, ritual: false);
        if (wishPlan.ScrollCheckDc is { } scrollDc)
        {
            var check = D20TestResolver.Resolve(Stats().BuildTest(D20TestSpec.Check(wishPlan.Spell.Ability, scrollDc)), _random);
            Say(LocalizedText.Create(l => $"{pc.Name[l]} — " + D20TestText.Describe(check, LocalizedText.Create(x => x.Pick(
                $"Test {RulesText.OfAbility(wishPlan.Spell.Ability)} (parchemin de {wish.Name[x]})", $"{RulesText.Name(wishPlan.Spell.Ability)[x]} check (scroll of {wish.Name[x]})")))[l]));
            if (check.Success != true)
            {
                ActorSheet = Equipment.Remove(ActorSheet, wishPlan.ScrollId!);
                pc.ActionUsed = true;
                pc.AttacksLeft = 0;
                Say(new("Le sort s’efface du parchemin sans effet.", "The spell vanishes from the scroll with no effect."));
                return;
            }
        }
        pc.ActionUsed = true;
        pc.AttacksLeft = 0;
        ActorSheet = Spellcasting.Cast(ActorSheet, wishPlan, Stats(), _random);
        Say(LocalizedText.Create(l => $"{pc.Name[l]} {l.Pick("lance", "casts")} {wish.Name[l]} ({wishPlan.CostText[l]}) {l.Pick("pour dupliquer", "to duplicate")} {inner.Name[l]}."));
        ApplyWishStress(pc, wish);

        // Target resolution: the game's simplification of PrepareCast for a spell not on the caster's own spell list.
        Combatant? target = null;
        if (TargetsAlly(inner))
        {
            target = targetId is not null && Find(targetId) is { IsPlayer: true } ally ? ally : null;
            if (target is not null && (!target.IsPlayer || target.Dead))
                throw new LocalizedException("Cible invalide : un membre du groupe.", "Invalid target: a member of the party.");
        }
        else if (NeedsTarget(inner))
        {
            if (targetId is null)
                throw new LocalizedException("Précisez l’adversaire visé (numéro).", "Specify the targeted enemy (number).");
            target = Find(targetId);
            if (target.Dead || target.IsPlayer)
                throw new LocalizedException("Cible invalide.", "Invalid target.");
        }

        var known = new CharacterSpell(inner, wishPlan.Spell.Ability, wish.Name);
        var innerPlan = new CastPlan(known, CastCost.AtWill, inner.Level);
        int dc = Stats().SpellSaveDc(wishPlan.Spell.Ability);
        switch (inner.Effect)
        {
            case SpellAttackEffect attack:
                SpellAttack(pc, innerPlan, attack, target!);
                break;
            case SpellMissilesEffect missiles:
                Missiles(pc, innerPlan, missiles, target!);
                break;
            case SpellRaysEffect rays:
                Rays(pc, innerPlan, rays, target!);
                break;
            case SpellHealEffect heal:
            {
                int ability = Stats().AbilityModifier(wishPlan.Spell.Ability);
                var roll = new DiceRoller(_random).Roll(DiceExpression.Parse(heal.Dice));
                int amount = Math.Max(0, roll.Total + (heal.AddModifier ? ability : 0));
                var healedOnes = heal.Mass && Companions.Count > 0
                    ? Party.Where(p => !p.Dead && p.HitPoints < p.MaxHitPoints).DefaultIfEmpty(pc).ToList()
                    : [target ?? pc];
                foreach (var who in healedOnes)
                {
                    int healed = Heal(who, amount);
                    Say(LocalizedText.Create(l => l.Pick($"  {who.Name[l]} +{healed} PV ({who.HitPoints}/{who.MaxHitPoints}).", $"  {who.Name[l]} +{healed} HP ({who.HitPoints}/{who.MaxHitPoints}).")));
                }
                break;
            }
            case SpellSaveEffect save:
                SaveSpell(pc, innerPlan, save, dc, target);
                break;
            case SpellSpecialEffect:
                SpecialOf(inner)?.Cast(this, new SpecialCast(pc, innerPlan, dc, target));
                break;
        }
        RefreshPlayerArmorClass();
        CheckOutcome();
    }

    /// <summary>The handlers of the level 9 special spells.</summary>
    internal static IReadOnlyList<SpecialSpell> Level9Specials { get; } =
    [
        new("foresight")
        {
            TargetsAlly = true,
            Cast = (fight, cast) => fight.Say(cast.Line("Avantage à tous les Tests d20 ; les adversaires ont le Désavantage à leurs jets d’attaque contre la cible (8 heures ; le sort prend fin prématurément si on le relance).",
                "Advantage on all D20 Tests; enemies have Disadvantage on attack rolls against the target (8 hours; the spell ends early if cast again).")),
        },
        new("mass-heal") { Cast = (fight, cast) => fight.MassHeal(cast) },
        new("power-word-heal") { TargetsAlly = true, Cast = (fight, cast) => fight.PowerWordHeal(cast) },
        new("power-word-kill") { NeedsEnemy = true, Cast = (fight, cast) => fight.PowerWordKill(cast) },
        new(Wish.Id)
        {
            // The duplicate-a-spell use goes through CastWishSpell (its own command), never through this handler: a plain
            // "cast wish" always means the narrated "alter reality" branch.
            Check = (fight, _, spell) => fight.ActorSheet.WishExhausted
                ? LocalizedText.Create(l => l.Pick($"{fight.Actor.Name[l]} a subi le contrecoup de {spell.Name[l]} : il ne peut plus jamais le lancer.", $"{fight.Actor.Name[l]} suffered {spell.Name[l]}’s backlash: they can never cast it again."))
                : null,
            Cast = (fight, cast) => fight.AlterReality(cast),
        },
    ];
}
