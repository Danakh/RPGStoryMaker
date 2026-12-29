using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>A <see cref="Fight"/> inside a game: player commands, and the character updated when the fight ends.</summary>
public sealed class Srd521Encounter : IEncounter
{
    private readonly Srd521PlayerCharacter _character;
    private int _shown;
    private bool _applied;

    /// <summary>What each party member picked up after the fight (ammunition, thrown weapons), for the report.</summary>
    private IReadOnlyList<LocalizedText> _recovered = [];
    /// <summary>The level gained with the victory's XP, shown once after the fight's last lines.</summary>
    private LocalizedText? _levelUp;
    private bool _levelUpShown;

    /// <param name="dice">The dice <paramref name="fight"/> rolls: taken back when a command stops at a question.</param>
    /// <param name="saved">What it was restored from, with the command stopped at a question if there was one.</param>
    internal Srd521Encounter(Srd521PlayerCharacter character, RewindableDice dice, Fight fight, FightState? saved = null)
    {
        _character = character;
        _dice = dice;
        Fight = fight;
        if (saved?.Pending is { } pending)
        {
            (_before, _command) = (saved with { Pending = null }, pending.Command);
            _answers.AddRange(pending.Answers);
            _dice.Begin(pending.Rolls);
            Play();
        }
        if (_question is null)
            ApplyIfOver();
    }

    public Fight Fight { get; private set; }

    // ───────────── Reactions asked live ─────────────

    private readonly RewindableDice _dice;

    /// <summary>While a Reaction is asked: the fight before the command, the command, the answers so far and the question. <see cref="Fight"/> is then the one stopped there.</summary>
    private FightState? _before;
    private string _command = "";
    private readonly List<bool> _answers = [];
    private ReactionQuestion? _question;

    /// <summary>
    /// Plays the command from <see cref="_before"/> with the answers given, up to its end or to the next question. The same dice come again, so
    /// that everything told until then happens the same way.
    /// </summary>
    private bool Play()
    {
        _question = null;
        _dice.Rewind();
        Fight = Fight.Restore(_character.Catalog, _before!, _dice);
        int asked = 0;
        Fight.Asker = question => asked < _answers.Count ? _answers[asked++] : throw new ReactionPending(question);
        bool acted = true;
        try
        {
            acted = FightCommands.Execute(Fight, _command);
        }
        catch (ReactionPending pending)
        {
            _question = pending.Question;
            return true;
        }
        finally
        {
            Fight.Asker = null;
            if (_question is null)
            {
                _before = null;
                _dice.End();
            }
        }
        return acted;
    }

    private bool? Answer(string command) => RulesText.Normalize(command.Trim()) switch
    {
        "yes" or "y" or "oui" or "o" or "react" or "reagir" or "auto" => true,
        "no" or "n" or "non" or "decline" or "refuser" => false,
        _ => null,
    };

    private LocalizedText Asked => LocalizedText.Create(l => _question!.Text[l] + l.Pick(" La prendre ? (oui, non)", " Take it? (yes, no)"));

    public bool IsOver => Fight.IsOver;

    /// <summary>
    /// Buttons casting <paramref name="known"/> (at enemy number <paramref name="enemyNumber"/> if it needs one): the usual
    /// cast — "Trait de feu" for a cantrip, "Projectile magique (niv. 1)" with the lowest slot left, "(gratuit)" for a free
    /// cast —, then one per higher spell slot level that strengthens the spell ("Soins (niv. 2)").
    /// </summary>
    private IEnumerable<EncounterCommand> SpellCommands(CharacterSpell known, string? enemyId, int? enemyNumber)
    {
        var spell = known.Spell;
        var target = enemyNumber is null ? "" : $" {enemyNumber}";
        // On a map, an area is aimed at a square; in an enemy's group it is laid to catch that enemy, with the lowest slot only.
        var aimed = enemyId is null && spell.Effect?.Shape is { } shape ? Fight.AreaOf(shape, spell.RangeFeet ?? 0) : null;
        var cell = aimed is null ? null : Fight.AnyAim(aimed);
        if (Fight.Aiming(cell, () => Fight.PlanCast(spell.Id, enemyId)) is not { } plan)
            yield break;
        yield return new(LocalizedText.Create(l => spell.Name[l] + plan.Cost switch
        {
            CastCost.Cantrip => "",
            CastCost.FreeCast => l.Pick(" (gratuit)", " (free)"),
            _ => l.Pick($" (niv. {plan.SlotLevel})", $" (lvl {plan.SlotLevel})"),
        }), $"cast {spell.Id}{target}", Hint(plan)) { Area = Area(plan) };
        if (spell.Upcast is null || spell.IsCantrip || enemyId is not null && Fight.Grid is not null && spell.Effect?.Shape is not null)
            yield break;
        int from = plan.Cost == CastCost.Slot ? plan.SlotLevel + 1 : spell.Level + 1;
        for (int level = from; level <= Fight.Stats().SpellSlots.Count; level++)
        {
            int lvl = level;
            if (Fight.Aiming(cell, () => Fight.PlanCast(spell.Id, enemyId, lvl)) is { } stronger)
                yield return new(LocalizedText.Create(l => spell.Name[l] + l.Pick($" (niv. {lvl})", $" (lvl {lvl})")),
                    $"cast {spell.Id}{target} level {level}", Text.SpellText.Summary(spell)) { Area = Area(stronger) };
        }

        EncounterArea? Area(CastPlan cast) => cell is null || Fight.AreaOf(cast) is not { } area ? null : ToAim(area);

        LocalizedText Hint(CastPlan cast) => enemyId is null || Fight.CaughtWith(cast, enemyId) is not { Count: > 1 } caught ? Text.SpellText.Summary(spell)
            : LocalizedText.Create(l => Text.SpellText.Summary(spell)[l] + l.Pick(" — dans la zone : ", " — in the area: ") + string.Join(", ", caught.Select(c => c.DisplayName[l])));
    }

    /// <summary>Whether an item can be used now, and on a map the area it is aimed with.</summary>
    private (EncounterArea? Area, bool Usable) AimItem(Definitions.ItemDefinition item, bool cone)
    {
        var area = Fight.AreaOfItem(item, cone);
        return (area is null ? null : ToAim(area), Fight.Aiming(area is null ? null : Fight.AnyAim(area), () => Fight.CanUseItem(item.Id, cone: cone)) is null);
    }

    private EncounterArea ToAim(Fight.AimedArea area)
    {
        var shape = area.Shape.OnGrid;
        var from = Fight.SpaceOf(Fight.Current)!.Value;
        return new(shape.Shape.ToString().ToLowerInvariant(), shape.Size, shape.Width, shape.FromSelf, area.RangeFeet / GridField.Feet, from.Anchor.ToString(), from.Side,
            [.. area.Untouched.Where(Fight.Spotted).Select(c => c.Id)], area.Spared);
    }

    /// <summary>
    /// What a button command spends: <see cref="CommandColor.Red"/> action and movement (fleeing), <see cref="CommandColor.Orange"/>
    /// the action (Attack — every attack of it —, Dash, Magic…), <see cref="CommandColor.Yellow"/> movement,
    /// <see cref="CommandColor.Green"/> the Bonus Action; none for what costs nothing by itself (Action Surge, Reckless Attack,
    /// riders of the next hit, end of turn).
    /// </summary>
    private CommandColor ColorOf(string command)
    {
        var words = command.Split(' ');
        switch (words[0])
        {
            case "flee":
                return CommandColor.Red;
            case "approach" or "retreat" or "move" or "mount" or "dismount":
                return CommandColor.Yellow;
            case "attack" or "dodge" or "wake" or "touch" or "spark" or "turn" or "lands" or "breath" or "preserve" or "throw"
                or "grapple" or "shove" or "help" or "influence" or "study" or "ready" or "search" or "escape" or "pull":
                return CommandColor.Orange;
            case "dash" or "disengage" or "hide":
                return words[^1] == "bonus" ? CommandColor.Green : CommandColor.Orange;
            case "bonus":
            {
                // The Nick mastery makes the Light weapon's extra attack part of the Attack action.
                var attacks = Fight.AttacksOf(Fight.Active);
                bool nick = int.TryParse(words.ElementAtOrDefault(2), out int j) && j >= 1 && j <= attacks.Count
                    && attacks[j - 1].Mastery == Definitions.WeaponMastery.Nick && !Fight.Active.NickUsed;
                return nick ? CommandColor.Orange : CommandColor.Green;
            }
            case "cast":
                return words.Contains("quickened") || (Fight.Catalog.Spells.TryGetValue(words[1], out var spell) && spell.CastingTime == Definitions.SpellCastingTime.BonusAction)
                    ? CommandColor.Green : CommandColor.Orange;
            case "weapon" or "flurry" or "unarmed" or "second" or "wild" or "revert" or "innate" or "patient" or "step" or "lay"
                or "rage" or "extend" or "aim":
                return CommandColor.Green;
            case "use":
                // Healer's Kit, Pearl of Power, Pipes of Haunting…: the action; potions: a Bonus Action.
                return Fight.FindConsumable(words.ElementAtOrDefault(1) ?? "") is { } used && Fight.TakesAction(used) ? CommandColor.Orange : CommandColor.Green;
            default:
                return CommandColor.None;
        }
    }

    public LocalizedText Status => _question is null ? FightCommands.Status(Fight) : Asked;

    public LocalizedText Help => FightCommands.Help;

    /// <summary>"auto": <see cref="Combat.CombatTactics.PlayPlayerTurn"/> (the "Automatic turn" button).</summary>
    public string? AutoCommand => _question is null ? "auto" : "yes";

    /// <summary>Participants in initiative order and, on the player's turn, buttons sending the text commands of <see cref="FightCommands"/>.</summary>
    public EncounterView View
    {
        get
        {
            var pc = Fight.Active;
            bool playerTurn = !Fight.IsOver && Fight.Current == pc && !pc.IsDown;
            var title = LocalizedText.Create(l => $"Round {Fight.Round}" + (!playerTurn ? "" : Fight.Grid is null ? l.Pick(" — à vous de jouer", " — your turn")
                : l.Pick($" — à vous de jouer : {pc.Name[l]}", $" — your turn: {pc.Name[l]}")));

            var participants = Fight.Order.Select(c => new EncounterParticipant(
                c.DisplayName, c.OnPartySide, c.HitPoints, c.MaxHitPoints,
                LocalizedText.Create(l =>
                {
                    if (c.Dead)
                        return c.IsPlayer ? l.Pick("mort", "dead") : Fight.OutOfFightName(c)[l];
                    var parts = new List<string>();
                    if (c.HideDc > 0)
                        parts.Add(l.Pick($"caché (DD {c.HideDc})", $"hidden (DC {c.HideDc})"));
                    if (c.IsCompanion)
                        parts.Add(l.Pick("compagnon", "companion") + (c.Tactics is { } tactics && !Fight.Commanded(c) ? $" ({tactics.Describe()[l]})" : ""));
                    if (c.IsAlly)
                        parts.Add(l.Pick("accompagnant", "follower"));
                    if (c.IsEnemy)
                        parts.Add(Fight.WhereFrom(pc, c)[l]);
                    // Gone ahead of the party: how far from the character, and who it is in melee with.
                    if (Fight.Apart(c))
                    {
                        var engaged = Fight.Enemies.Where(e => !e.Dead && Fight.InMelee(c, e)).Select(e => e.Name[l]).ToList();
                        parts.Add(l.Pick($"en avant ({Fight.Field.Describe(pc, c)[l]} du personnage)", $"ahead ({Fight.Field.Describe(pc, c)[l]} from the character)")
                            + (engaged.Count == 0 ? "" : l.Pick(", au contact de ", ", in melee with ") + string.Join(", ", engaged)));
                    }
                    if (c.IsEnemy && Fight.InSight(pc, c) && !Fight.CanSee(pc, c))
                        parts.Add(l.Pick("invisible dans les Ténèbres", "unseen in Darkness"));
                    if (c.IsEnemy && Fight.InSight(pc, c) && !Fight.CanSee(c, pc))
                        parts.Add(l.Pick("ne vous voit pas", "can't see you"));
                    parts.Add(l.Pick($"CA {c.ArmorClass}", $"AC {c.ArmorClass}"));
                    if (c.TemporaryHitPoints > 0)
                        parts.Add(l.Pick($"+{c.TemporaryHitPoints} PV temp.", $"+{c.TemporaryHitPoints} temp. HP"));
                    parts.AddRange(c.Conditions.Active.Select(condition => RulesText.Name(condition)[l]));
                    if (c.IsPlayer && c.HitPoints == 0)
                        parts.Add(c.Stable ? l.Pick("Stabilisé", "Stable")
                            : l.Pick($"sauvegardes contre la mort {c.DeathSaveSuccesses}✓ {c.DeathSaveFailures}✗", $"death saves {c.DeathSaveSuccesses}✓ {c.DeathSaveFailures}✗"));
                    return string.Join(", ", parts);
                }),
                IsActive: !Fight.IsOver && Fight.Current == c,
                IsDown: c.IsDown) { Picture = Srd521GameRules.PictureOf(c.Monster?.Id) }).ToList();

            if (_question is not null)
                return new EncounterView(title, participants, [], [new(_question.Text,
                [
                    new(new("Prendre la Réaction", "Take the Reaction"), "yes", null, CommandColor.Orange),
                    new(new("La garder", "Keep it"), "no"),
                ])], Map: MapView(pc, false));

            if (!playerTurn)
                return new EncounterView(title, participants, [], [], Map: MapView(pc, playerTurn));

            static LocalizedText T(string fr, string en) => new(fr, en);
            // Every hint starts with what the command spends.
            static LocalizedText Costs(LocalizedText cost, LocalizedText hint) => LocalizedText.Create(l => cost[l] + l.Pick(" : ", ": ") + hint[l]);
            static LocalizedText Available(bool available) => available ? T("disponible", "available") : T("utilisée", "used");
            bool action = !pc.ActionUsed || pc.AttacksLeft > 0;
            bool haste = Fight.CanUseHasteAction;
            var resources = new List<SheetEntry>
            {
                new(T("Action", "Action"), pc.AttacksLeft > 0 && pc.ActionUsed
                    ? LocalizedText.Create(l => l.Pick($"{pc.AttacksLeft} attaque(s) restante(s)", $"{pc.AttacksLeft} attack(s) left"))
                    : Available(action)),
                new(T("Action Bonus", "Bonus Action"), Available(!pc.BonusActionUsed)),
                new(T("Réaction", "Reaction"), Available(!pc.ReactionUsed)),
                new(T("Déplacement", "Movement"), LocalizedText.Create(l => RulesText.Distance(pc.MovementLeft, l))),
            };

            if (pc.IsAlly)
                return new EncounterView(title, participants, resources, AllyCommands(pc), Map: MapView(pc, playerTurn));

            var groups = new List<EncounterCommandGroup>();
            var attacks = Fight.AttacksOf(pc);
            var living = Fight.Enemies.Where(e => !e.Dead).ToList();
            bool canRetreat = Fight.Grid is null && pc.MovementLeft > 0 && pc.MovementLeft >= Fight.RetreatCost && Fight.PartySide.All(p => (p.Dead || p.SwallowedBy is null) && (p.IsDown || Fight.GrapplerOf(p) is null));
            bool allFar = living.All(e => Fight.Distance(pc, e) >= Fight.Far);
            LocalizedText MoveHint(int feet) => LocalizedText.Create(l => l.Pick($"Déplacement : {RulesText.Distance(feet, l)}", $"Movement: {RulesText.Distance(feet, l)}"));
            // Retreating moves away from every enemy: offered next to each of them, before or after attacking.
            var retreat = new EncounterCommand(allFar ? T("S’échapper", "Get away") : T("Reculer", "Retreat"), "retreat",
                LocalizedText.Create(l => (allFar
                    ? l.Pick("Tous sont loin : quitter le combat", "All are far: leave the fight")
                    : living.Count > 1
                        ? l.Pick("S’éloigner d’un cran de tous les adversaires", "Move one step away from every enemy")
                        : l.Pick("S’éloigner d’un cran", "Move one step away"))
                    + " — " + MoveHint(Fight.RetreatCost)[l]));
            for (int i = 0; i < Fight.Enemies.Count; i++)
            {
                var enemy = Fight.Enemies[i];
                if (enemy.Dead || Fight.Absent(enemy) || !Fight.Spotted(enemy))
                    continue;
                var commands = new List<EncounterCommand>();
                for (int j = 0; j < attacks.Count; j++)
                {
                    var option = attacks[j];
                    if (Fight.CheckAttack(pc, option, enemy) is not null)
                        continue;
                    if (action)
                        commands.Add(new(option.Name, $"attack {i + 1} {j + 1}", Costs(T("Action", "Action"), option.Describe())));
                    else if (haste)
                        commands.Add(new(LocalizedText.Create(l => l.Pick("Hâte : ", "Haste: ") + option.Name[l]), $"attack {i + 1} {j + 1}",
                            Costs(T("Action de Hâte", "Haste action"), option.Describe())));
                    else if (Fight.CanLightExtraAttack(pc, option) is null)
                        commands.Add(new(LocalizedText.Create(l => l.Pick("Bonus : ", "Bonus: ") + option.Name[l]), $"bonus {i + 1} {j + 1}",
                            Costs(ColorOf($"bonus {i + 1} {j + 1}") == CommandColor.Orange ? T("Action (Coup double)", "Action (Nick)") : T("Action Bonus", "Bonus Action"), option.Describe())));
                }
                // Weapons put away that fit in a free hand: drawn as part of the attack (no manipulation spent).
                foreach (var option in Fight.DrawableAttacksOf(pc))
                {
                    if (Fight.CheckAttack(pc, option, enemy) is not null)
                        continue;
                    var cost = action ? T("Action", "Action") : T("Action de Hâte", "Haste action");
                    commands.Add(new(LocalizedText.Create(l => l.Pick("Dégainer et attaquer : ", "Draw and attack: ") + option.Name[l]), $"attack {i + 1} draw {option.Id}",
                        LocalizedText.Create(l => Costs(cost, option.Describe())[l] + l.Pick(" — l’arme est dégainée avec l’attaque", " — the weapon is drawn with the attack"))));
                }
                // Flasks thrown in place of one attack (a free hand takes the flask).
                foreach (var (item, quantity) in Fight.CarriedConsumables.Where(c => c.Item.Use is Definitions.ThrownItemUse))
                    if (Fight.CanThrowItem(item.Id, enemy.Id) is null)
                        commands.Add(new(LocalizedText.Create(l => l.Pick("Lancer : ", "Throw: ") + item.Name[l] + $" (×{quantity})"), $"throw {item.Id} {i + 1}",
                            LocalizedText.Create(l => (action ? T("Action", "Action") : T("Action de Hâte", "Haste action"))[l] + l.Pick(" : ", ": ") + Consumables.Summary(item)[l])));
                // Magic items aimed at one creature (the Gem of Brightness's beam).
                foreach (var (item, _) in Fight.CarriedConsumables.Where(c => c.Item.Use is Definitions.SaveItemUse { SingleTarget: true }))
                    if (Fight.CanUseItem(item.Id, enemy.Id) is null)
                        commands.Add(new(LocalizedText.Create(l => Consumables.Verb(item)[l] + l.Pick(" : ", ": ") + item.Name[l]), $"use {item.Id} {i + 1}", Consumables.Summary(item)));
                foreach (var known in Fight.CombatSpells().Where(s => Fight.NeedsTarget(s.Spell) || Fight.Grid is not null && s.Spell.Effect?.Shape is { AllAround: false }))
                    commands.AddRange(SpellCommands(known, enemy.Id, i + 1));
                // Class abilities aimed at this enemy: label, command and hint come from the registry (Features.ActivatedAbilities).
                foreach (var usable in Fight.UsableAbilitiesOn(enemy.Id, i + 1))
                    commands.Add(new(usable.Label, usable.Command, usable.Hint));
                // Unarmed Strike options, Help, Influence.
                int dc = Fight.ManeuverDc(pc);
                var attackCost = action ? T("Action", "Action") : T("Action de Hâte", "Haste action");
                if (Fight.CanGrapple(enemy.Id) is null)
                    commands.Add(new(T("Lutte", "Grapple"), $"grapple {i + 1}", LocalizedText.Create(l => Costs(attackCost, LocalizedText.Create(lang => lang.Pick(
                        $"à la place d’une attaque, JS de Force ou de Dextérité DD {dc} ou Agrippé (Vitesse 0) ; une main libre", $"in place of one attack, Strength or Dexterity save DC {dc} or Grappled (Speed 0); a free hand")))[l])));
                if (Fight.CanShove(enemy.Id, prone: true) is null)
                    commands.Add(new(T("Bousculade : à terre", "Shove: Prone"), $"shove {i + 1}", LocalizedText.Create(l => Costs(attackCost, LocalizedText.Create(lang => lang.Pick(
                        $"à la place d’une attaque, JS de Force ou de Dextérité DD {dc} ou À terre", $"in place of one attack, Strength or Dexterity save DC {dc} or Prone")))[l])));
                if (Fight.CanShove(enemy.Id, prone: false) is null)
                    commands.Add(new(T("Bousculade : repousser", "Shove: push"), $"shove {i + 1} push", LocalizedText.Create(l => Costs(attackCost, LocalizedText.Create(lang => lang.Pick(
                        $"à la place d’une attaque, JS de Force ou de Dextérité DD {dc} ou repoussé hors d’allonge", $"in place of one attack, Strength or Dexterity save DC {dc} or pushed out of reach")))[l])));
                if (Fight.Party.Any(m => m != pc && !m.IsDown) && Fight.CanHelp(enemy.Id) is null)
                    commands.Add(new(T("Soutien", "Help"), $"help {i + 1}",
                        T("Action : la prochaine attaque d’un compagnon contre lui a l’Avantage", "Action: a companion’s next attack against it has Advantage")));
                if (Fight.CanInfluence(enemy.Id) is null)
                {
                    var skill = Fight.InfluenceSkill(pc, enemy);
                    int influenceDc = Fight.InfluenceDc(enemy);
                    commands.Add(new(T("Influence : reddition", "Influence: surrender"), $"influence {i + 1}", LocalizedText.Create(l => l.Pick(
                        $"Action : test de {RulesText.Name(skill)[l]} DD {influenceDc}, il cesse le combat (vivant)", $"Action: {RulesText.Name(skill)[l]} check DC {influenceDc}, it stops fighting (alive)"))));
                }
                if (Fight.CanStudy(enemy.Id) is null && enemy.Monster is { } studied)
                    commands.Add(new(T("Étude", "Study"), $"study {i + 1}", LocalizedText.Create(l => l.Pick(
                        $"Action : test de {RulesText.Name(Fight.StudySkill(studied))[l]} DD {Fight.StudyDc(studied)}, ce qu’on sait de la créature (défenses, aptitudes)",
                        $"Action: {RulesText.Name(Fight.StudySkill(studied))[l]} check DC {Fight.StudyDc(studied)}, what is known of the creature (defenses, traits)"))));
                if (Fight.CanReady(targetId: enemy.Id) is null)
                    commands.Add(new(T("Intention : contre lui", "Ready: against it"), $"ready {i + 1}",
                        T("Action : une attaque tenue prête (Réaction) s’il s’approche ou attaque avant votre prochain tour", "Action: an attack held ready (Reaction) if it comes close or attacks before your next turn")));
                // Cantrips held ready (spells with a slot: the "intention sort" command).
                foreach (var known in Fight.CombatSpells().Where(s => s.Spell.IsCantrip && Fight.CanBeReadied(s.Spell)))
                    if (Fight.CanReadySpell(known.Spell.Id, enemy.Id) is null)
                        commands.Add(new(LocalizedText.Create(l => l.Pick("Intention : ", "Ready: ") + known.Spell.Name[l]), $"ready cast {known.Spell.Id} {i + 1}",
                            T("Action : le sort est retenu (Concentration) et libéré par la Réaction s’il s’approche ou attaque", "Action: the spell is held (Concentration) and released by the Reaction if it comes close or attacks")));
                if (!Fight.InMelee(pc, enemy) && Fight.ApproachCost(enemy) is var approach && (Fight.Grid is null || approach > 0) && pc.MovementLeft >= approach)
                    commands.Add(new(T("S’approcher", "Approach"), $"approach {i + 1}", MoveHint(approach)));
                if (canRetreat)
                    commands.Add(retreat);
                if (commands.Count > 0)
                    groups.Add(new(LocalizedText.Create(l => $"{enemy.DisplayName[l]} ({Fight.Field.Describe(pc, enemy)[l]})"), commands, Fight.Grid is null ? null : enemy.Id));
            }

            // A member of the party a ghost possesses: struck down to 0 Hit Points to free them.
            foreach (var body in Fight.PartySide.Where(p => p.PossessedBy is not null && p != pc && !p.IsDown))
            {
                var strikes = new List<EncounterCommand>();
                for (int j = 0; j < attacks.Count; j++)
                {
                    var option = attacks[j];
                    if ((action || haste) && Fight.CheckAttack(pc, option, body) is null)
                        strikes.Add(new(option.Name, $"attack {body.Id} {j + 1}", Costs(action ? T("Action", "Action") : T("Action de Hâte", "Haste action"), LocalizedText.Create(l =>
                            option.Describe()[l] + l.Pick(" — à 0 point de vie, le corps est libéré de la possession", " — at 0 Hit Points, the body is freed from the possession")))));
                }
                if (strikes.Count > 0)
                    groups.Add(new(LocalizedText.Create(l => l.Pick($"{body.Name[l]} (possédé par {Fight.Find(body.PossessedBy!).Name[l]})", $"{body.Name[l]} (possessed by {Fight.Find(body.PossessedBy!).Name[l]})")), strikes));
            }

            var spells = Fight.CombatSpells().Where(s => !Fight.NeedsTarget(s.Spell) || Fight.Grid is not null && s.Spell.Effect?.Shape is not null).SelectMany(s => SpellCommands(s, null, null))
                // On a map, a teleport is aimed at a square.
                .Select(c => Fight.Grid is not null && Fight.TeleportRange(c.Command.Split(' ')[1]) is { } far ? c with { Cells = [.. Fight.TeleportSquares(pc, far).Select(s => s.ToString())] } : c)
                .ToList();
            if (spells.Count > 0)
                groups.Add(new(T("Sorts", "Spells"), spells));

            // Companions wounded or dying: healing them (spells, Lay On Hands, a potion given, the Healer's Kit).
            foreach (var ally in Fight.Party.Where(c => c != pc && !c.Dead && c.HitPoints < c.MaxHitPoints))
            {
                var name = ally.Name[Language.French];
                var care = new List<EncounterCommand>();
                foreach (var known in Fight.CombatSpells().Where(s => Fight.TargetsAlly(s.Spell)))
                    if (Fight.PlanCast(known.Spell.Id, ally.Id) is { } plan)
                        care.Add(new(LocalizedText.Create(l => known.Spell.Name[l] + plan.Cost switch
                        {
                            CastCost.Cantrip => "",
                            CastCost.FreeCast => l.Pick(" (gratuit)", " (free)"),
                            _ => l.Pick($" (niv. {plan.SlotLevel})", $" (lvl {plan.SlotLevel})"),
                        }), $"cast {known.Spell.Id} {name}", Costs(known.Spell.CastingTime == Definitions.SpellCastingTime.BonusAction ? T("Action Bonus", "Bonus Action") : T("Action", "Action"),
                            LocalizedText.Create(l => known.Spell.Name[l] + " → " + ally.Name[l]))));
                if (Fight.CanLayOnHands(ally.Id) is null)
                    care.Add(new(LocalizedText.Create(l => l.Pick($"Imposition des mains ({Fight.LayOnHandsPool} PV)", $"Lay On Hands ({Fight.LayOnHandsPool} HP)")), $"lay on hands {name}",
                        T("Action Bonus : rend les PV manquants, dans la limite de la réserve", "Bonus Action: restores the missing HP, within the pool")));
                foreach (var (item, quantity) in Fight.CarriedConsumables.Where(c => c.Item.Use is Definitions.HealItemUse or Definitions.StabilizeItemUse))
                    if (Fight.CanUseItem(item.Id, ally.Id) is null)
                        care.Add(new(LocalizedText.Create(l => l.Pick("Donner : ", "Give: ") + item.Name[l] + $" (×{quantity})"), $"use {item.Id} {name}",
                            Costs(item.Use is Definitions.StabilizeItemUse ? T("Action", "Action") : T("Action Bonus", "Bonus Action"), Consumables.Summary(item))));
                if (care.Count > 0)
                    groups.Add(new(LocalizedText.Create(l => $"{ally.Name[l]} ({ally.HitPoints}/{ally.MaxHitPoints} {l.Pick("PV", "HP")})"), care));
            }

            // Companions fallen within the last minute: Revivify.
            foreach (var fallen in Fight.Fallen.Where(f => f != pc))
            {
                var name = fallen.Name[Language.French];
                var revive = new List<EncounterCommand>();
                foreach (var known in Fight.CombatSpells().Where(s => s.Spell.Effect is Definitions.SpellSpecialEffect { Id: Magic.Resurrection.ReviveEffect }))
                    if (Fight.PlanCast(known.Spell.Id, fallen.Id) is { } plan)
                        revive.Add(new(LocalizedText.Create(l => known.Spell.Name[l] + l.Pick($" (niv. {plan.SlotLevel})", $" (lvl {plan.SlotLevel})")), $"cast {known.Spell.Id} {name}",
                            Costs(T("Action", "Action"), LocalizedText.Create(l => known.Spell.Name[l] + " → " + fallen.Name[l] + l.Pick($" ({known.Spell.MaterialCostGp} po)", $" ({known.Spell.MaterialCostGp} GP)")))));
                if (revive.Count > 0)
                    groups.Add(new(LocalizedText.Create(l => $"{fallen.Name[l]} ({l.Pick("mort", "dead")})"), revive));
            }

            var others = new List<EncounterCommand>();
            others.AddRange(OnTheMap(pc));
            if (!pc.ActionUsed)
            {
                others.Add(new(T("Pointe", "Dash"), "dash", T("Action : déplacement supplémentaire", "Action: extra movement")));
                others.Add(new(T("Désengagement", "Disengage"), "disengage", T("Action : pas d’attaque d’Opportunité", "Action: no Opportunity Attacks")));
                others.Add(new(T("Esquive", "Dodge"), "dodge", T("Action : Désavantage aux attaques contre vous", "Action: Disadvantage on attacks against you")));
                foreach (var sleeper in Fight.Wakeable)
                    others.Add(new(LocalizedText.Create(l => l.Pick($"Réveiller {sleeper.Name[l]}", $"Wake {sleeper.Name[l]}")), $"wake {sleeper.Id}",
                        T("Action : le tire du Sommeil", "Action: shakes them out of Sleep")));
                foreach (var caught in Fight.PullableOut)
                    others.Add(new(LocalizedText.Create(l => l.Pick($"Extraire {caught.Name[l]}", $"Pull out {caught.Name[l]}")), $"pull {caught.Id}",
                        T("Action : Force (Athlétisme) DD 12 pour le tirer hors du cube ; 3d6 dégâts d’acide", "Action: DC 12 Strength (Athletics) to pull them out of the cube; 3d6 Acid damage")));
            }
            else if (haste)
            {
                others.Add(new(T("Hâte : Pointe", "Haste: Dash"), "dash", T("Action de Hâte : déplacement supplémentaire", "Haste action: extra movement")));
                others.Add(new(T("Hâte : Désengagement", "Haste: Disengage"), "disengage", T("Action de Hâte : pas d’attaque d’Opportunité", "Haste action: no Opportunity Attacks")));
            }
            if (!pc.BonusActionUsed && Fight.HasCunningAction)
            {
                others.Add(new(T("Pointe (Ruse)", "Dash (Cunning Action)"), "dash bonus", T("Action Bonus : déplacement supplémentaire", "Bonus Action: extra movement")));
                others.Add(new(T("Désengagement (Ruse)", "Disengage (Cunning Action)"), "disengage bonus", T("Action Bonus : pas d’attaque d’Opportunité", "Bonus Action: no Opportunity Attacks")));
            }
            // Class abilities used on oneself: label, command and hint come from the registry (Features.ActivatedAbilities).
            foreach (var usable in Fight.UsableAbilities())
                others.Add(new(usable.Label, usable.Command, usable.Hint) { Area = usable.Area is { } breath ? ToAim(breath) : null });
            foreach (var (item, quantity) in Fight.CarriedConsumables.Where(c => c.Item.Use is not (Definitions.ThrownItemUse or Definitions.SaveItemUse { SingleTarget: true })))
                if (AimItem(item, cone: false) is var (area, usable) && usable)
                    others.Add(new(LocalizedText.Create(l => Consumables.Verb(item)[l] + l.Pick(" : ", ": ") + item.Name[l] + $" (×{quantity})"), $"use {item.Id}",
                        Consumables.Summary(item)) { Area = area });
            // The Cone of an item that has one (Gem of Brightness).
            foreach (var (item, _) in Fight.CarriedConsumables.Where(c => c.Item.Use is Definitions.SaveItemUse { ConeCharges: not null }))
                if (AimItem(item, cone: true) is var (area, usable) && usable)
                    others.Add(new(LocalizedText.Create(l => item.Name[l] + l.Pick(" : cône", ": Cone")), $"use {item.Id} cone", Consumables.SaveSummary(item, cone: true)) { Area = area });
            if (Fight.CanHide() is null)
                others.Add(new(T("Se cacher", "Hide"), "hide", T("Action Furtivité : test de Discrétion DD 15, Invisible tant qu’on ne vous trouve pas", "Hide action: DC 15 Stealth check, Invisible until found")));
            if (Fight.CanHide(bonusAction: true) is null)
                others.Add(new(T("Se cacher (Ruse)", "Hide (Cunning Action)"), "hide bonus", T("Action Bonus : test de Discrétion DD 15, Invisible tant qu’on ne vous trouve pas", "Bonus Action: DC 15 Stealth check, Invisible until found")));
            if (Fight.GrappledByOf(pc) is { } held)
                others.Add(new(LocalizedText.Create(l => l.Pick($"Lâcher {held.Name[l]}", $"Release {held.Name[l]}")), "release", T("Gratuit : met fin à la lutte", "Free: ends the grapple")));
            if (Fight.CanEscape() is null && Fight.GrapplerOf(pc) is { } holder)
            {
                var skill = Fight.EscapeSkill(pc);
                others.Add(new(LocalizedText.Create(l => l.Pick($"Évasion : {holder.Name[l]}", $"Escape: {holder.Name[l]}")), "escape", LocalizedText.Create(l => l.Pick(
                    $"Action : test de {RulesText.Name(skill)[l]} DD {pc.GrappleDc}, n’est plus Agrippé", $"Action: {RulesText.Name(skill)[l]} check DC {pc.GrappleDc}, no longer Grappled"))));
            }
            if (Fight.CanSearch() is null)
                others.Add(new(T("Observation", "Search"), "search", T("Action : test de Sagesse (Perception) pour trouver les adversaires cachés", "Action: Wisdom (Perception) check to find hidden enemies")));
            if (Fight.CanReady() is null)
                others.Add(new(T("Intention", "Ready"), "ready",
                    T("Action : une attaque tenue prête (Réaction) contre le premier adversaire qui s’approche ou attaque avant votre prochain tour", "Action: an attack held ready (Reaction) against the first enemy who comes close or attacks before your next turn")));
            others.Add(pc.NonLethal
                ? new(T("Frapper pour tuer", "Strike to kill"), "knockout off", T("Gratuit : vos coups au corps à corps tuent de nouveau", "Free: your melee blows kill again"))
                : new(T("Assommer", "Knock out"), "knockout", T("Gratuit : un adversaire réduit à 0 PV au corps à corps tombe Inconscient à 1 PV au lieu de mourir", "Free: an enemy reduced to 0 HP in melee falls Unconscious at 1 HP instead of dying")));
            if (Fight.CanFlee() is null)
                others.Add(Fight.Grid is not null ? new(T("Quitter le combat", "Leave the fight"), "flee", T("Tout le groupe est au bord de la carte : il s’échappe", "The whole party is at the edge of the map: it escapes"))
                    : new(T("Fuir", "Flee"), "flee",
                    T("Pointe, puis courir loin de tous (attaques d’Opportunité au contact) ; s’échappe si le déplacement suffit ; fin du tour",
                        "Dash, then run away from everyone (Opportunity Attacks in melee); escapes if the movement allows; ends the turn")));
            // Mounted combat: in the saddle of an ally large enough within reach, and the controlled mount's action.
            foreach (var mount in Fight.Mountable())
                others.Add(new(LocalizedText.Create(l => l.Pick($"Monter : {mount.Name[l]}", $"Mount: {mount.Name[l]}")), $"mount {mount.Id}",
                    T("Déplacement : la moitié de votre Vitesse ; la monture vous porte ensuite à sa Vitesse et agit à votre tour", "Movement: half your Speed; the mount then carries you at its Speed and acts on your turn")));
            if (Fight.MountOf(pc) is { } ridden)
            {
                if (Fight.CanDismount() is null)
                    others.Add(new(LocalizedText.Create(l => l.Pick($"Descendre : {ridden.Name[l]}", $"Dismount: {ridden.Name[l]}")), "dismount", T("Déplacement : la moitié de votre Vitesse", "Movement: half your Speed")));
                foreach (var (act, word, label, hint) in new[]
                {
                    (Fight.MountAction.Dash, "dash", T("Pointe", "Dash"), T("déplacement supplémentaire à sa Vitesse", "extra movement at its Speed")),
                    (Fight.MountAction.Disengage, "disengage", T("Désengagement", "Disengage"), T("pas d’attaque d’Opportunité en partant", "no Opportunity Attacks when leaving")),
                    (Fight.MountAction.Dodge, "dodge", T("Esquive", "Dodge"), T("Désavantage aux attaques contre elle", "Disadvantage on attacks against it")),
                })
                    if (Fight.CanMountAct(act) is null)
                        others.Add(new(LocalizedText.Create(l => l.Pick($"Monture : {label[l]}", $"Mount: {label[l]}")), $"steed {word}",
                            LocalizedText.Create(l => l.Pick("Action de la monture : ", "The mount's action: ") + hint[l])));
            }
            others.AddRange(Delegation(pc));
            others.Add(new(T("Fin du tour", "End turn"), "end"));
            others.Add(new(T("Tour automatique", "Automatic turn"), "auto", T("Le moteur joue ce tour pour vous", "The engine plays this turn for you")));
            groups.Add(new(T("Autres actions", "Other actions"), others));

            groups = groups.Select(g => g with { Commands = g.Commands.Select(c => c with { Color = ColorOf(c.Command) }).ToList() }).ToList();
            return new EncounterView(title, participants, resources, groups, Map: MapView(pc, playerTurn));
        }
    }

    /// <summary>On a map: leave the one playing to its tactics, take the others back.</summary>
    private IEnumerable<EncounterCommand> Delegation(Combatant pc)
    {
        if (Fight.Commandable(pc))
            yield return new(new("Confier à sa tactique", "Leave to their tactics"), $"delegate {pc.Id}",
                new("Le moteur joue ce tour et les suivants, jusqu’à ce que vous repreniez la main", "The engine plays this turn and the next ones, until you take over again"));
        foreach (var other in Fight.PartySide.Where(c => c.Delegated && !c.Dead && Fight.Commandable(c)))
            yield return new(LocalizedText.Create(l => l.Pick($"Reprendre {other.Name[l]}", $"Take over {other.Name[l]}")), $"command {other.Id}",
                new("Vous jouerez de nouveau ses tours", "You will play their turns again"));
    }

    /// <summary>The buttons of a creature the player commands: its attacks, its moves.</summary>
    private List<EncounterCommandGroup> AllyCommands(Combatant ally)
    {
        var groups = new List<EncounterCommandGroup>();
        var attacks = Fight.AttacksOf(ally);
        for (int i = 0; i < Fight.Enemies.Count; i++)
        {
            var enemy = Fight.Enemies[i];
            if (enemy.Dead || Fight.Absent(enemy) || !Fight.Spotted(enemy))
                continue;
            var commands = new List<EncounterCommand>();
            if (!ally.ActionUsed || ally.AttacksLeft > 0)
                for (int j = 0; j < attacks.Count; j++)
                    if (Fight.CheckAttack(ally, attacks[j], enemy) is null)
                        commands.Add(new(attacks[j].Name, $"attack {i + 1} {j + 1}", attacks[j].Describe(), CommandColor.Orange));
            if (!Fight.InMelee(ally, enemy) && Fight.ApproachCost(enemy) is > 0 and var cost && ally.MovementLeft >= cost)
                commands.Add(new(new("S’approcher", "Approach"), $"approach {i + 1}", null, CommandColor.Yellow));
            if (commands.Count > 0)
                groups.Add(new(LocalizedText.Create(l => $"{enemy.DisplayName[l]} ({Fight.Field.Describe(ally, enemy)[l]})"), commands, enemy.Id));
        }
        var others = new List<EncounterCommand>();
        if (!ally.ActionUsed)
        {
            others.Add(new(new("Pointe", "Dash"), "dash", null, CommandColor.Orange));
            others.Add(new(new("Désengagement", "Disengage"), "disengage", null, CommandColor.Orange));
            others.Add(new(new("Esquive", "Dodge"), "dodge", null, CommandColor.Orange));
        }
        others.AddRange(OnTheMap(ally));
        others.AddRange(Delegation(ally));
        others.Add(new(new("Fin du tour", "End turn"), "end"));
        others.Add(new(new("Tour automatique", "Automatic turn"), "auto", new("Le moteur joue ce tour pour vous", "The engine plays this turn for you")));
        groups.Add(new(new("Autres actions", "Other actions"), others));
        return groups;
    }

    /// <summary>What the ground offers whoever plays: height for those who fly, the doors within reach.</summary>
    private List<EncounterCommand> OnTheMap(Combatant pc)
    {
        var commands = new List<EncounterCommand>();
        if (Fight.Map is null)
            return commands;
        if (Fight.CanFly(pc))
        {
            int now = Fight.HeightOf(pc);
            foreach (int feet in new[] { 10, 20, 40 }.Where(feet => feet != now && Fight.CanFlyTo(feet) is null))
                commands.Add(new(LocalizedText.Create(l => l.Pick($"Voler à {RulesText.Distance(feet, l)} de haut", $"Fly {RulesText.Distance(feet, l)} up")), $"fly {feet}",
                    LocalizedText.Create(l => l.Pick($"{RulesText.Distance(Math.Abs(feet - now), l)} de déplacement", $"{RulesText.Distance(Math.Abs(feet - now), l)} of movement"))));
            if (Fight.CanFlyTo(0) is null)
                commands.Add(new(new("Se poser", "Land"), "land", LocalizedText.Create(l => l.Pick($"{RulesText.Distance(now, l)} de déplacement", $"{RulesText.Distance(now, l)} of movement"))));
        }
        foreach (var door in Fight.DoorsNear(pc))
        {
            if (Fight.CanOpenDoor(door) is null)
                commands.Add(new(LocalizedText.Create(l => l.Pick($"Ouvrir la porte ({door})", $"Open the door ({door})")), $"open {door}", new LocalizedText("Interaction gratuite, sinon l’action", "Free interaction, else the action")));
            if (Fight.CanCloseDoor(door) is null)
                commands.Add(new(LocalizedText.Create(l => l.Pick($"Fermer la porte ({door})", $"Close the door ({door})")), $"close {door}", new LocalizedText("Interaction gratuite, sinon l’action", "Free interaction, else the action")));
            else if (Fight.CanForceDoor(door) is null)
                commands.Add(new(LocalizedText.Create(l => l.Pick($"Enfoncer la porte ({door})", $"Break the door down ({door})")), $"force {door}",
                    LocalizedText.Create(l => l.Pick($"Action : test de Force (Athlétisme) DD {Fight.DoorDc}", $"Action: DC {Fight.DoorDc} Strength (Athletics) check"))));
        }
        return commands;
    }

    /// <summary>The map with those the party sees, and where the one playing can go; null on zones.</summary>
    private EncounterMap? MapView(Combatant pc, bool playerTurn)
    {
        if (Fight.Map is not { } map)
            return null;
        var tokens = Fight.Order.Distinct()
            .Where(c => (!c.Dead || c.IsPlayer) && c.SwallowedBy is null && !Fight.Absent(c) && Fight.RiderOf(c) is null && Fight.Spotted(c))
            .Select(c => new EncounterToken(c.Id, c.DisplayName, FightCommands.Mark(Fight, c), Fight.SpaceOf(c)!.Value.Anchor.ToString(), Fight.SpaceOf(c)!.Value.Side,
                c.OnPartySide, !Fight.IsOver && Fight.Current == c, c.IsDown, c.HitPoints, c.MaxHitPoints)
            {
                Picture = Srd521GameRules.PictureOf(c.Monster?.Id),
                Height = Fight.HeightOf(c) is > 0 and var up ? LocalizedText.Create(l => RulesText.Distance(up, l)) : null,
            }).ToList();
        var moves = !playerTurn ? [] : Fight.Moves(pc).Select(m => new EncounterMove(m.Cell.ToString(), LocalizedText.Create(l => RulesText.Distance(m.Cost, l)), [.. m.Path.Select(p => p.ToString())],
            // An enemy nobody sees gives no warning.
            [.. m.Provokes.Where(Fight.Spotted).Select(o => LocalizedText.Create(l => l.Pick($"attaque d’Opportunité : {o.DisplayName[l]}", $"Opportunity Attack: {o.DisplayName[l]}")))],
            $"move {m.Cell}")).ToList();
        return new(map.Rows, tokens, moves, [.. map.Lights.Select(x => x.Cell.ToString())], [.. Fight.LingeringAreas.SelectMany(a => a.Squares ?? []).Distinct()])
        {
            Features = [.. map.Features.Select(f => new EncounterFeature(f.Name, [.. f.Cells.Select(c => c.ToString())]))],
        };
    }

    public IReadOnlyList<EncounterLine> TakeNewLines()
    {
        var lines = Fight.Log.Skip(_shown).Select(e => new EncounterLine(e.Text, e.Highlight)).ToList();
        _shown = Fight.Log.Count;
        if (_levelUp is not null && !_levelUpShown)
        {
            lines.Add(new EncounterLine(_levelUp));
            _levelUpShown = true;
        }
        return lines;
    }

    public bool Act(string command)
    {
        if (IsOver)
            throw new LocalizedException("Le combat est terminé.", "The fight is over.");
        if (_question is not null)
        {
            _answers.Add(Answer(command) ?? throw new LocalizedException(Asked));
            Play();
        }
        else if (Fight.AsksReactions)
        {
            (_before, _command) = (Fight.Save(), command);
            _answers.Clear();
            _dice.Begin();
            if (!Play())
                return false;
        }
        else if (!FightCommands.Execute(Fight, command))
        {
            ApplyIfOver();
            return false;
        }
        if (_question is null)
            ApplyIfOver();
        return true;
    }

    /// <summary>
    /// The character follows the fight (hit points, conditions, uses) so that its sheet is up to date while it goes on;
    /// when it is over, a victory gives the defeated monsters' XP.
    /// </summary>
    private void ApplyIfOver()
    {
        if (!IsOver)
        {
            _character.Update(Fight.ResultingSheet, Fight);
            _character.Group.UpdateCompanions(Fight);
            return;
        }
        if (_applied)
            return;
        _applied = true;
        _character.Group.UpdateCompanions(Fight);
        // Effects lasting about a minute (Bless, Shield of Faith…) and the fight's conditions end with it; a Stable character
        // (or one still dying when the party won) regains 1 HP after 1d4 hours: the story resumes when they wake up.
        _recovered = Fight.Party.Select(c => Ammunition.Recover(Fight.ResultingSheetOf(c), _character.Catalog, Fight.Outcome == CombatOutcome.Victory && !c.Dead).Note)
            .OfType<LocalizedText>().ToList();
        var sheet = Srd521PlayerCharacter.AfterFight(Fight.ResultingSheet, Fight.Player.Dead, Fight.Outcome == CombatOutcome.Victory);
        if (Fight.Outcome == CombatOutcome.Victory)
        {
            sheet = sheet with { Experience = sheet.Experience + Fight.ExperienceEarned };
            (sheet, _levelUp) = Advancement.Apply(sheet, _character.Catalog);
        }
        _character.Update(sheet);
        if (Fight.Outcome == CombatOutcome.Victory)
        {
            // The companions earn what the character earns.
            var companions = _character.Group.ShareExperience();
            if (companions != LocalizedText.Empty)
                _levelUp = _levelUp is { } hero ? LocalizedText.Create(l => hero[l] + " " + companions[l]) : companions;
            _character.FightWon(Fight.ExperienceEarned);
        }
        else if (Fight.Outcome is CombatOutcome.Defeat or CombatOutcome.Escaped)
            _character.FightLost([.. Fight.Enemies.Where(e => !e.Dead).Select(Fight.ExperienceOf)]);
    }

    /// <summary>The character's conditions to report: during the fight, all of them; once over, those that outlast it (inflicted outside fights).</summary>
    private IEnumerable<Condition> ConditionsLeft(Combatant pc) => pc.IsDown ? []
        : IsOver ? pc.Conditions.Active.Where(c => Fight.ResultingSheet.Lasting(c)).Order()
        : pc.Conditions.Active.Order();

    public LocalizedText Report => LocalizedText.Create(l =>
    {
        var pc = Fight.Player;
        var lines = new List<string>
        {
            l.Pick($"Issue : {OutcomeName(l)} après {Fight.Round} round(s).", $"Outcome: {OutcomeName(l)} after {Fight.Round} round(s)."),
            l.Pick($"{pc.Name[l]} : {pc.HitPoints}/{pc.MaxHitPoints} PV", $"{pc.Name[l]}: {pc.HitPoints}/{pc.MaxHitPoints} HP")
                + (pc.BecameMonster is not null ? Turned(pc, l)
                    : pc.Dead ? l.Pick(", mort", ", dead")
                    : pc.Stable && IsOver ? l.Pick(", stabilisé : il reprend connaissance 1d4 heures plus tard avec 1 PV (décide de ce qu'ont fait ses adversaires entre-temps)",
                        ", stable: they wake up 1d4 hours later with 1 HP (decide what the enemies did in the meantime)")
                    : pc.Stable ? l.Pick(", inconscient mais stabilisé", ", unconscious but stable")
                    : pc.HitPoints == 0 && IsOver ? l.Pick(", hors de combat, soigné par le groupe : il reprend connaissance 1d4 heures plus tard avec 1 PV", ", down, tended by the party: they wake up 1d4 hours later with 1 HP") : "")
                + string.Concat(ConditionsLeft(pc).Select(c => ", " + RulesText.Name(c)[l])) + ".",
        };
        foreach (var ally in Fight.Companions)
            lines.Add(l.Pick($"{ally.Name[l]} (compagnon) : {ally.HitPoints}/{ally.MaxHitPoints} PV", $"{ally.Name[l]} (companion): {ally.HitPoints}/{ally.MaxHitPoints} HP")
                + (ally.BecameMonster is not null ? Turned(ally, l) : ally.Dead ? l.Pick(", mort", ", dead") : ally.HitPoints == 0 ? l.Pick(", hors de combat (1 PV après 1d4 heures)", ", down (1 HP after 1d4 hours)") : "") + ".");
        foreach (var ally in Fight.Allies)
            lines.Add(l.Pick($"{ally.Name[l]} (accompagnant, {ally.Monster!.Name[l]}) : ", $"{ally.Name[l]} (follower, {ally.Monster!.Name[l]}): ")
                + (ally.Dead ? l.Pick("mort", "dead") : l.Pick($"{ally.HitPoints}/{ally.MaxHitPoints} PV", $"{ally.HitPoints}/{ally.MaxHitPoints} HP")) + ".");
        foreach (var enemy in Fight.Enemies)
            lines.Add($"{enemy.Name[l]}{(enemy.Npc is null ? "" : ", " + enemy.Monster!.Name[l])} ({string.Join(", ", enemy.Monster!.Attacks.Select(a => a.Name[l]))}){l.Pick(" : ", ": ")}" + (enemy.Dead
                ? Fight.OutOfFightName(enemy)[l]
                : l.Pick($"vivant, {enemy.HitPoints}/{enemy.MaxHitPoints} PV", $"alive, {enemy.HitPoints}/{enemy.MaxHitPoints} HP")) + ".");
        if (Fight.Whereabouts() is { } where)
            lines.Add(where[l]);
        // Knocking Out a Creature: Unconscious through a Short Rest, unless first aid wakes it sooner.
        if (Fight.Enemies.Any(e => e.KnockedOut))
            lines.Add(l.Pick("Un adversaire assommé reste Inconscient le temps d'un Repos court (1 heure), puis se réveille ; il se réveille plus tôt s'il récupère des PV, ou si quelqu'un lui administre les premiers secours (une action, test de Sagesse (Médecine) DD 10 : request_check).",
                "A knocked-out enemy stays Unconscious for a Short Rest (1 hour), then wakes up; sooner if it regains Hit Points, or if someone administers first aid (an action, DC 10 Wisdom (Medicine) check: request_check)."));
        if (Fight.Outcome == CombatOutcome.Victory)
            lines.Add(l.Pick($"{Fight.ExperienceEarned} PX déjà attribués par le moteur (n'utilise pas award_xp pour ce combat).",
                $"{Fight.ExperienceEarned} XP already awarded by the engine (do not use award_xp for this fight)."));
        lines.AddRange(_recovered.Select(r => r[l]));
        if (_levelUp is not null)
            lines.Add(_levelUp[l]);
        return string.Join("\n", lines);
    });

    /// <summary>After a defeat the character survived: the enemies still standing, one group each (name, wounds).</summary>
    public JsonElement? Survivors => Fight.Outcome == CombatOutcome.Defeat && !Fight.Player.Dead
        && Fight.Enemies.Where(e => !e.Dead && e.HitPoints > 0 && e.Monster is not null).ToList() is { Count: > 0 } standing
        ? JsonSerializer.SerializeToElement(standing.Select(e => new EnemyGroup(e.Monster!.Id, 1, CombatRange.Near, e.Npc, e.HitPoints)).ToList(), CharacterSheetJson.Options)
        : null;

    /// <summary>Followers who fought at the party's side and died.</summary>
    public IReadOnlyList<string> FallenFollowers => IsOver ? Fight.FallenAllies : [];

    /// <summary>Creatures summoned during the fight that stay with the party (Find Steed): followers from now on.</summary>
    public IReadOnlyList<SummonedFollower> Summoned => !IsOver ? [] : [.. Fight.Summoned.Select(s => new SummonedFollower(s.SummonKey!, s.Name,
        new LocalizedText("Monture d’outre-monde céleste, loyale, appelée par le sort Appel de destrier ; disparaît à 0 PV.", "A loyal celestial Otherworldly Steed, called by the Find Steed spell; disappears at 0 HP."),
        s.Monster!.Id))];

    /// <summary>Story NPCs killed in the fight (not those knocked out or who surrendered: they live on).</summary>
    public IReadOnlyList<string> Defeated => IsOver ? [.. Fight.Enemies.Where(e => e.Killed && e.Npc is not null).Select(e => e.Npc!).Distinct()] : [];

    /// <summary>A party character turned into a lycanthrope (<see cref="Combat.Combatant.BecameMonster"/>): now one of the enemies.</summary>
    private static string Turned(Combat.Combatant c, Language l) =>
        l.Pick($", devenu {Content.ContentLoader.LoadSrd().Monsters[c.BecameMonster!].Name[l]} sous le contrôle du MJ (lycanthropie) : il combat désormais contre le groupe",
            $", became a {Content.ContentLoader.LoadSrd().Monsters[c.BecameMonster!].Name[l]} under the GM’s control (lycanthropy): now fighting against the party");

    private string OutcomeName(Language l) => Fight.Outcome switch
    {
        CombatOutcome.Victory => Fight.Enemies.All(e => e.Killed)
            ? l.Pick("victoire, tous les adversaires sont morts", "victory, every enemy is dead")
            : l.Pick("victoire, tous les adversaires sont hors de combat (morts, assommés ou rendus : voir ci-dessous)", "victory, every enemy is out of the fight (dead, knocked out or surrendered: see below)"),
        CombatOutcome.Defeat when Fight.Player.BecameMonster is not null => l.Pick("défaite, le personnage est devenu un lycanthrope sous le contrôle du MJ", "defeat, the character became a lycanthrope under the GM’s control"),
        CombatOutcome.Defeat when Fight.Player.Dead => l.Pick("défaite, le personnage est mort", "defeat, the character is dead"),
        CombatOutcome.Defeat => l.Pick("défaite, le personnage est hors de combat à la merci des survivants", "defeat, the character is down at the mercy of the survivors"),
        CombatOutcome.Escaped => l.Pick("fuite, le personnage a échappé à ses adversaires", "escape, the character got away from the enemies"),
        _ => l.Pick("combat interrompu", "fight interrupted"),
    };

    public JsonElement Save() => JsonSerializer.SerializeToElement(_question is null ? Fight.Save()
        : _before! with { Pending = new(_command, [.. _answers], [.. _dice.Rolls]) }, CharacterSheetJson.Options);

    internal static FightState Load(JsonElement state) =>
        state.Deserialize<FightState>(CharacterSheetJson.Options) ?? throw new InvalidDataException("Empty fight in game save.");
}
