using System.Text.Json;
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

    internal Srd521Encounter(Srd521PlayerCharacter character, Fight fight)
    {
        _character = character;
        Fight = fight;
        ApplyIfOver();
    }

    public Fight Fight { get; }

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
        if (Fight.PlanCast(spell.Id, enemyId) is not { } plan)
            yield break;
        yield return new(LocalizedText.Create(l => spell.Name[l] + plan.Cost switch
        {
            CastCost.Cantrip => "",
            CastCost.FreeCast => l.Pick(" (gratuit)", " (free)"),
            _ => l.Pick($" (niv. {plan.SlotLevel})", $" (lvl {plan.SlotLevel})"),
        }), $"cast {spell.Id}{target}", Text.SpellText.Summary(spell));
        if (spell.Upcast is null || spell.IsCantrip)
            yield break;
        int from = plan.Cost == CastCost.Slot ? plan.SlotLevel + 1 : spell.Level + 1;
        for (int level = from; level <= Fight.Stats().SpellSlots.Count; level++)
        {
            int lvl = level;
            if (Fight.CanCast(spell.Id, enemyId, level) is null)
                yield return new(LocalizedText.Create(l => spell.Name[l] + l.Pick($" (niv. {lvl})", $" (lvl {lvl})")),
                    $"cast {spell.Id}{target} level {level}", Text.SpellText.Summary(spell));
        }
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
            case "approach" or "retreat":
                return CommandColor.Yellow;
            case "attack" or "dodge" or "touch" or "spark" or "turn" or "lands" or "breath" or "preserve" or "throw"
                or "grapple" or "shove" or "help" or "influence":
                return CommandColor.Orange;
            case "dash" or "disengage" or "hide":
                return words[^1] == "bonus" ? CommandColor.Green : CommandColor.Orange;
            case "bonus":
            {
                // The Nick mastery makes the Light weapon's extra attack part of the Attack action.
                var attacks = Fight.AttacksOf(Fight.Player);
                bool nick = int.TryParse(words.ElementAtOrDefault(2), out int j) && j >= 1 && j <= attacks.Count
                    && attacks[j - 1].Mastery == Definitions.WeaponMastery.Nick && !Fight.Player.NickUsed;
                return nick ? CommandColor.Orange : CommandColor.Green;
            }
            case "cast":
                return words.Contains("quickened") || (Fight.Catalog.Spells.TryGetValue(words[1], out var spell) && spell.CastingTime == Definitions.SpellCastingTime.BonusAction)
                    ? CommandColor.Green : CommandColor.Orange;
            case "weapon" or "flurry" or "unarmed" or "second" or "wild" or "revert" or "innate" or "patient" or "step" or "lay"
                or "rage" or "extend" or "aim" or "use":
                return CommandColor.Green;
            default:
                return CommandColor.None;
        }
    }

    public LocalizedText Status => FightCommands.Status(Fight);

    public LocalizedText Help => FightCommands.Help;

    /// <summary>"auto": <see cref="Combat.CombatTactics.PlayPlayerTurn"/> (the "Automatic turn" button).</summary>
    public string? AutoCommand => "auto";

    /// <summary>Participants in initiative order and, on the player's turn, buttons sending the text commands of <see cref="FightCommands"/>.</summary>
    public EncounterView View
    {
        get
        {
            var pc = Fight.Player;
            bool playerTurn = !Fight.IsOver && Fight.Current == pc && !pc.IsDown;
            var title = LocalizedText.Create(l => $"Round {Fight.Round}" + (playerTurn ? l.Pick(" — à vous de jouer", " — your turn") : ""));

            var participants = Fight.Order.Select(c => new EncounterParticipant(
                c.DisplayName, c.IsPlayer, c.HitPoints, c.MaxHitPoints,
                LocalizedText.Create(l =>
                {
                    if (c.Dead)
                        return c.IsPlayer ? l.Pick("mort", "dead") : Fight.OutOfFightName(c)[l];
                    var parts = new List<string>();
                    if (c.HideDc > 0)
                        parts.Add(l.Pick($"caché (DD {c.HideDc})", $"hidden (DC {c.HideDc})"));
                    if (c.IsCompanion)
                        parts.Add(l.Pick("compagnon", "companion") + (c.Tactics is { } tactics ? $" ({tactics.Describe()[l]})" : ""));
                    if (!c.IsPlayer)
                        parts.Add(c.Range.Name()[l]);
                    if (!c.IsPlayer && !Fight.CanSee(pc, c))
                        parts.Add(l.Pick("invisible dans les Ténèbres", "unseen in Darkness"));
                    if (!c.IsPlayer && !Fight.CanSee(c, pc))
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
                IsDown: c.IsDown)).ToList();

            if (!playerTurn)
                return new EncounterView(title, participants, [], []);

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

            var groups = new List<EncounterCommandGroup>();
            var attacks = Fight.AttacksOf(pc);
            var living = Fight.Enemies.Where(e => !e.Dead).ToList();
            bool canRetreat = pc.MovementLeft > 0 && pc.MovementLeft >= Fight.RetreatCost;
            bool allFar = living.All(e => e.Range == CombatRange.Far);
            LocalizedText MoveHint(int feet) => LocalizedText.Create(l => l.Pick($"Déplacement : {RulesText.Distance(feet, l)}", $"Movement: {RulesText.Distance(feet, l)}"));
            // Retreating moves away from every enemy: offered next to each of them, before or after attacking.
            var retreat = new EncounterCommand(allFar ? T("S’échapper", "Get away") : T("Reculer", "Retreat"), "retreat",
                LocalizedText.Create(l => (allFar
                    ? l.Pick("Tous sont loin : quitter le combat", "All are far: leave the fight")
                    : living.Count > 1
                        ? l.Pick("S’éloigner d’un cran de tous les adversaires", "Move one band away from every enemy")
                        : l.Pick("S’éloigner d’un cran", "Move one band away"))
                    + " — " + MoveHint(Fight.RetreatCost)[l]));
            for (int i = 0; i < Fight.Enemies.Count; i++)
            {
                var enemy = Fight.Enemies[i];
                if (enemy.Dead)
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
                foreach (var known in Fight.CombatSpells().Where(s => Fight.NeedsTarget(s.Spell)))
                    commands.AddRange(SpellCommands(known, enemy.Id, i + 1));
                if (Fight.CanSpiritualWeapon(enemy.Id) is null)
                    commands.Add(new(T("Bonus : Arme spirituelle", "Bonus: Spiritual Weapon"), $"weapon {i + 1}",
                        T("Action Bonus : l’arme spectrale attaque de nouveau : 1d8 + carac. d’incantation dégâts de force", "Bonus Action: the spectral weapon attacks again: 1d8 + spellcasting ability Force damage")));
                if (Fight.CanFlurryOfBlows(enemy.Id) is null)
                    commands.Add(new(LocalizedText.Create(l => l.Pick($"Déluge de coups (×{Fight.RemainingFocus})", $"Flurry of Blows (×{Fight.RemainingFocus})")), $"flurry {i + 1}",
                        T("1 point de Credo, action Bonus : deux attaques à mains nues", "1 Focus Point, Bonus Action: two Unarmed Strikes")));
                if (Fight.CanBonusUnarmedStrike(enemy.Id) is null)
                    commands.Add(new(T("Bonus : mains nues", "Bonus: Unarmed Strike"), $"unarmed {i + 1}", T("Arts martiaux : une attaque à mains nues par une action Bonus", "Martial Arts: an Unarmed Strike as a Bonus Action")));
                if (Fight.CanLandsAid(enemy.Id) is null)
                    commands.Add(new(LocalizedText.Create(l => l.Pick($"Aval de la terre (×{Fight.RemainingWildShapes})", $"Land’s Aid (×{Fight.RemainingWildShapes})")), $"lands aid {i + 1}",
                        T("Action Magie, Forme sauvage : JS de Constitution, 2d6 nécrotiques ; 2d6 PV si au contact", "Magic action, Wild Shape: Constitution save, 2d6 Necrotic; 2d6 HP if in melee")));
                if (Fight.CanVampiricTouch(enemy.Id) is null)
                    commands.Add(new(T("Caresse du vampire", "Vampiric Touch"), $"touch {i + 1}",
                        T("Action Magie : attaque de sort au corps à corps, dégâts nécrotiques, récupère la moitié en PV", "Magic action: melee spell attack, Necrotic damage, regain half as HP")));
                if (Fight.CanDivineSpark(enemy.Id) is null)
                    commands.Add(new(T("Étincelle divine", "Divine Spark"), $"spark {i + 1}",
                        T("Action Magie, Conduit divin : 1d8 + Sag dégâts radiants (JS de Con pour la moitié)", "Magic action, Channel Divinity: 1d8 + Wis Radiant damage (Con save for half)")));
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
                if (Fight.Companions.Any(m => !m.IsDown) && Fight.CanHelp(enemy.Id) is null)
                    commands.Add(new(T("Soutien", "Help"), $"help {i + 1}",
                        T("Action : la prochaine attaque d’un compagnon contre lui a l’Avantage", "Action: a companion’s next attack against it has Advantage")));
                if (Fight.CanInfluence(enemy.Id) is null)
                {
                    var skill = Fight.InfluenceSkill(pc, enemy);
                    int influenceDc = Fight.InfluenceDc(enemy);
                    commands.Add(new(T("Influence : reddition", "Influence: surrender"), $"influence {i + 1}", LocalizedText.Create(l => l.Pick(
                        $"Action : test de {RulesText.Name(skill)[l]} DD {influenceDc}, il cesse le combat (vivant)", $"Action: {RulesText.Name(skill)[l]} check DC {influenceDc}, it stops fighting (alive)"))));
                }
                if (enemy.Range != CombatRange.Melee && pc.MovementLeft >= Fight.ApproachCost(enemy))
                    commands.Add(new(T("S’approcher", "Approach"), $"approach {i + 1}", MoveHint(Fight.ApproachCost(enemy))));
                if (canRetreat)
                    commands.Add(retreat);
                if (commands.Count > 0)
                    groups.Add(new(LocalizedText.Create(l => $"{enemy.DisplayName[l]} ({enemy.Range.Name()[l]})"), commands));
            }

            var spells = Fight.CombatSpells().Where(s => !Fight.NeedsTarget(s.Spell)).SelectMany(s => SpellCommands(s, null, null)).ToList();
            if (spells.Count > 0)
                groups.Add(new(T("Sorts", "Spells"), spells));

            // Companions wounded or dying: healing them (spells, Lay On Hands, a potion given, the Healer's Kit).
            foreach (var ally in Fight.Companions.Where(c => !c.Dead && c.HitPoints < c.MaxHitPoints))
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

            var others = new List<EncounterCommand>();
            if (!pc.ActionUsed)
            {
                others.Add(new(T("Pointe", "Dash"), "dash", T("Action : déplacement supplémentaire", "Action: extra movement")));
                others.Add(new(T("Désengagement", "Disengage"), "disengage", T("Action : pas d’attaque d’Opportunité", "Action: no Opportunity Attacks")));
                others.Add(new(T("Esquive", "Dodge"), "dodge", T("Action : Désavantage aux attaques contre vous", "Action: Disadvantage on attacks against you")));
            }
            else if (haste)
            {
                others.Add(new(T("Hâte : Pointe", "Haste: Dash"), "dash", T("Action de Hâte : déplacement supplémentaire", "Haste action: extra movement")));
                others.Add(new(T("Hâte : Désengagement", "Haste: Disengage"), "disengage", T("Action de Hâte : pas d’attaque d’Opportunité", "Haste action: no Opportunity Attacks")));
            }
            if (pc.ActionUsed && pc.AttacksLeft == 0 && !pc.SurgeUsed && Fight.RemainingActionSurges > 0)
                others.Add(new(LocalizedText.Create(l => l.Pick($"Fougue (×{Fight.RemainingActionSurges})", $"Action Surge (×{Fight.RemainingActionSurges})")), "action surge",
                    T("Une action de plus ce tour-ci (pas l’action Magie)", "One more action this turn (not the Magic action)")));
            if (Fight.CanDivineSpark(null) is null)
                others.Add(new(LocalizedText.Create(l => l.Pick($"Étincelle divine, soins (×{Fight.RemainingChannelDivinity})", $"Divine Spark, healing (×{Fight.RemainingChannelDivinity})")),
                    "spark heal", T("Action Magie, Conduit divin : 1d8 + Sag PV", "Magic action, Channel Divinity: 1d8 + Wis HP")));
            if (Fight.CanTurnUndead() is null)
                others.Add(new(LocalizedText.Create(l => l.Pick($"Renvoi des morts-vivants (×{Fight.RemainingChannelDivinity})", $"Turn Undead (×{Fight.RemainingChannelDivinity})")),
                    "turn undead", T("Action Magie, Conduit divin : les Morts-vivants à 9 m fuient (JS de Sag)", "Magic action, Channel Divinity: Undead within 30 ft flee (Wis save)")));
            if (!pc.BonusActionUsed && Fight.HasCunningAction)
            {
                others.Add(new(T("Pointe (Ruse)", "Dash (Cunning Action)"), "dash bonus", T("Action Bonus : déplacement supplémentaire", "Bonus Action: extra movement")));
                others.Add(new(T("Désengagement (Ruse)", "Disengage (Cunning Action)"), "disengage bonus", T("Action Bonus : pas d’attaque d’Opportunité", "Bonus Action: no Opportunity Attacks")));
            }
            foreach (var form in Fight.Stats().WildShapeForms.Where(f => Fight.CanWildShape(f) is null))
            {
                var beast = Fight.Catalog.Monsters[form];
                others.Add(new(LocalizedText.Create(l => l.Pick($"Forme sauvage : {beast.Name[l]}", $"Wild Shape: {beast.Name[l]}")), $"wild shape {form}",
                    LocalizedText.Create(l => l.Pick($"Action Bonus : CA {beast.ArmorClass}, Vitesse {RulesText.Distance(beast.Speed, l)}", $"Bonus Action: AC {beast.ArmorClass}, Speed {RulesText.Distance(beast.Speed, l)}"))));
            }
            if (Fight.CanLeaveWildShape() is null)
                others.Add(new(T("Reprendre sa forme", "Revert to your form"), "revert", T("Action Bonus", "Bonus Action")));
            if (Fight.CanInnateSorcery() is null)
                others.Add(new(LocalizedText.Create(l => l.Pick($"Sorcellerie innée (×{Fight.RemainingInnateSorcery})", $"Innate Sorcery (×{Fight.RemainingInnateSorcery})")), "innate",
                    T("Action Bonus : DD des sorts +1, Avantage aux attaques de sort", "Bonus Action: spell save DC +1, Advantage on spell attacks")));
            if (Fight.CanDragonsBreath() is null)
                others.Add(new(T("Souffle du dragon", "Dragon’s Breath"), "breath", T("Action Magie : cône de 4,50 m, JS de Dextérité", "Magic action: 15-foot Cone, Dexterity save")));
            if (Fight.CanMonkMove(false) is null)
            {
                others.Add(new(T("Patience défensive", "Patient Defense"), "patient", T("Action Bonus : Désengagement", "Bonus Action: Disengage")));
                others.Add(new(T("Porté par le vent", "Step of the Wind"), "step", T("Action Bonus : Pointe", "Bonus Action: Dash")));
            }
            if (Fight.CanMonkMove(true) is null)
            {
                others.Add(new(T("Patience défensive (Credo)", "Patient Defense (Focus)"), "patient focus", T("1 point de Credo : Désengagement et Esquive", "1 Focus Point: Disengage and Dodge")));
                others.Add(new(T("Porté par le vent (Credo)", "Step of the Wind (Focus)"), "step focus", T("1 point de Credo : Désengagement et Pointe", "1 Focus Point: Disengage and Dash")));
            }
            if (Fight.CanStunningStrike() is null)
                others.Add(new(T("Frappe étourdissante", "Stunning Strike"), "stun", T("Au prochain coup qui touche : 1 point de Credo, JS de Constitution ou Étourdi", "On the next hit: 1 Focus Point, Constitution save or Stunned")));
            if (Fight.CanLayOnHands() is null)
                others.Add(new(LocalizedText.Create(l => l.Pick($"Imposition des mains ({Fight.LayOnHandsPool} PV)", $"Lay On Hands ({Fight.LayOnHandsPool} HP)")), "lay on hands",
                    T("Action Bonus : rend les PV manquants, dans la limite de la réserve", "Bonus Action: restores the missing HP, within the pool")));
            if (Fight.CanSacredWeapon() is null)
                others.Add(new(LocalizedText.Create(l => l.Pick($"Arme sacrée (×{Fight.RemainingChannelDivinity})", $"Sacred Weapon (×{Fight.RemainingChannelDivinity})")), "sacred weapon",
                    T("Conduit divin : + Charisme aux attaques au corps à corps", "Channel Divinity: + Charisma to melee attacks")));
            if (Fight.CanRage() is null)
                others.Add(new(LocalizedText.Create(l => $"Rage (×{Fight.RemainingRages})"), "rage",
                    T("Action Bonus : Résistance aux dégâts contondants, perforants et tranchants, dégâts de Rage", "Bonus Action: Resistance to Bludgeoning, Piercing and Slashing damage, Rage Damage")));
            if (Fight.CanRecklessAttack() is null)
                others.Add(new(T("Témérité", "Reckless Attack"), "reckless",
                    T("Avantage aux attaques de Force jusqu’à votre prochain tour, Avantage aux attaques contre vous", "Advantage on Strength attacks until your next turn, attacks against you have Advantage")));
            if (Fight.CanExtendRage() is null)
                others.Add(new(T("Prolonger la Rage", "Extend the Rage"), "extend", T("Action Bonus, sans attaquer", "Bonus Action, without attacking")));
            foreach (var (item, quantity) in Fight.CarriedConsumables.Where(c => c.Item.Use is not Definitions.ThrownItemUse))
                if (Fight.CanUseItem(item.Id) is null)
                    others.Add(new(LocalizedText.Create(l => Consumables.Verb(item)[l] + l.Pick(" : ", ": ") + item.Name[l] + $" (×{quantity})"), $"use {item.Id}",
                        Consumables.Summary(item)));
            if (!pc.BonusActionUsed && Fight.RemainingSecondWinds > 0)
                others.Add(new(LocalizedText.Create(l => l.Pick($"Second souffle (×{Fight.RemainingSecondWinds})", $"Second Wind (×{Fight.RemainingSecondWinds})")), "second wind",
                    T("Action Bonus : 1d10 + niveau PV", "Bonus Action: 1d10 + level HP")));
            if (Fight.CanHide() is null)
                others.Add(new(T("Se cacher", "Hide"), "hide", T("Action Furtivité : test de Discrétion DD 15, Invisible tant qu’on ne vous trouve pas", "Hide action: DC 15 Stealth check, Invisible until found")));
            if (Fight.CanHide(bonusAction: true) is null)
                others.Add(new(T("Se cacher (Ruse)", "Hide (Cunning Action)"), "hide bonus", T("Action Bonus : test de Discrétion DD 15, Invisible tant qu’on ne vous trouve pas", "Bonus Action: DC 15 Stealth check, Invisible until found")));
            if (Fight.GrappledByOf(pc) is { } held)
                others.Add(new(LocalizedText.Create(l => l.Pick($"Lâcher {held.Name[l]}", $"Release {held.Name[l]}")), "release", T("Gratuit : met fin à la lutte", "Free: ends the grapple")));
            others.Add(pc.NonLethal
                ? new(T("Frapper pour tuer", "Strike to kill"), "knockout off", T("Gratuit : vos coups au corps à corps tuent de nouveau", "Free: your melee blows kill again"))
                : new(T("Assommer", "Knock out"), "knockout", T("Gratuit : un adversaire réduit à 0 PV au corps à corps tombe Inconscient à 1 PV au lieu de mourir", "Free: an enemy reduced to 0 HP in melee falls Unconscious at 1 HP instead of dying")));
            if (Fight.CanFlee() is null)
                others.Add(new(T("Fuir", "Flee"), "flee",
                    T("Pointe, puis courir loin de tous (attaques d’Opportunité au contact) ; s’échappe si le déplacement suffit ; fin du tour",
                        "Dash, then run away from everyone (Opportunity Attacks in melee); escapes if the movement allows; ends the turn")));
            if (Fight.CanPreserveLife() is null)
                others.Add(new(LocalizedText.Create(l => l.Pick($"Survivance (×{Fight.RemainingChannelDivinity})", $"Preserve Life (×{Fight.RemainingChannelDivinity})")), "preserve life",
                    T("Action Magie, Conduit divin : soins jusqu’à la moitié de vos PV (5 × niveau au plus)", "Magic action, Channel Divinity: healing up to half your HP (5 × level at most)")));
            foreach (var (effect, name) in Fight.CunningStrikeEffects.Where(e => Fight.CanCunningStrike(e.Id) is null))
                others.Add(new(LocalizedText.Create(l => l.Pick($"Frappe malicieuse : {name[l]}", $"Cunning Strike: {name[l]}")), $"strike {effect}",
                    effect == "trip"
                        ? T("Avec la prochaine Attaque sournoise (1d6 de moins) : JS de Dextérité ou À terre", "With the next Sneak Attack (1d6 less): Dexterity save or Prone")
                        : T("Avec la prochaine Attaque sournoise (1d6 de moins) : se replier sans attaque d’Opportunité", "With the next Sneak Attack (1d6 less): withdraw without Opportunity Attacks")));
            if (Fight.CanSteadyAim() is null)
                others.Add(new(T("Visée appliquée", "Steady Aim"), "aim",
                    T("Action Bonus : Avantage à la prochaine attaque de ce tour, Vitesse 0", "Bonus Action: Advantage on the next attack this turn, Speed 0")));
            others.Add(new(T("Fin du tour", "End turn"), "end"));
            others.Add(new(T("Tour automatique", "Automatic turn"), "auto", T("Le moteur joue ce tour pour vous", "The engine plays this turn for you")));
            groups.Add(new(T("Autres actions", "Other actions"), others));

            groups = groups.Select(g => g with { Commands = g.Commands.Select(c => c with { Color = ColorOf(c.Command) }).ToList() }).ToList();
            return new EncounterView(title, participants, resources, groups);
        }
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
        bool acted = FightCommands.Execute(Fight, command);
        ApplyIfOver();
        return acted;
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
            _character.UpdateCompanions(Fight);
            return;
        }
        if (_applied)
            return;
        _applied = true;
        _character.UpdateCompanions(Fight);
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
            var companions = _character.ShareExperience();
            if (companions != LocalizedText.Empty)
                _levelUp = _levelUp is { } hero ? LocalizedText.Create(l => hero[l] + " " + companions[l]) : companions;
            _character.FightWon(Fight.ExperienceEarned);
        }
        else if (Fight.Outcome is CombatOutcome.Defeat or CombatOutcome.Escaped)
            _character.FightLost([.. Fight.Enemies.Where(e => !e.Dead).Select(e => e.Monster!.Experience)]);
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
                + (pc.Dead ? l.Pick(", mort", ", dead")
                    : pc.Stable && IsOver ? l.Pick(", stabilisé : il reprend connaissance 1d4 heures plus tard avec 1 PV (décide de ce qu'ont fait ses adversaires entre-temps)",
                        ", stable: they wake up 1d4 hours later with 1 HP (decide what the enemies did in the meantime)")
                    : pc.Stable ? l.Pick(", inconscient mais stabilisé", ", unconscious but stable")
                    : pc.HitPoints == 0 && IsOver ? l.Pick(", hors de combat, soigné par le groupe : il reprend connaissance 1d4 heures plus tard avec 1 PV", ", down, tended by the party: they wake up 1d4 hours later with 1 HP") : "")
                + string.Concat(ConditionsLeft(pc).Select(c => ", " + RulesText.Name(c)[l])) + ".",
        };
        foreach (var ally in Fight.Companions)
            lines.Add(l.Pick($"{ally.Name[l]} (compagnon) : {ally.HitPoints}/{ally.MaxHitPoints} PV", $"{ally.Name[l]} (companion): {ally.HitPoints}/{ally.MaxHitPoints} HP")
                + (ally.Dead ? l.Pick(", mort", ", dead") : ally.HitPoints == 0 ? l.Pick(", hors de combat (1 PV après 1d4 heures)", ", down (1 HP after 1d4 hours)") : "") + ".");
        foreach (var enemy in Fight.Enemies)
            lines.Add($"{enemy.Name[l]}{(enemy.Npc is null ? "" : ", " + enemy.Monster!.Name[l])} ({string.Join(", ", enemy.Monster!.Attacks.Select(a => a.Name[l]))}){l.Pick(" : ", ": ")}" + (enemy.Dead
                ? Fight.OutOfFightName(enemy)[l]
                : l.Pick($"vivant, {enemy.HitPoints}/{enemy.MaxHitPoints} PV", $"alive, {enemy.HitPoints}/{enemy.MaxHitPoints} HP")) + ".");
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

    /// <summary>Story NPCs killed in the fight (not those knocked out or who surrendered: they live on).</summary>
    public IReadOnlyList<string> Defeated => IsOver ? [.. Fight.Enemies.Where(e => e.Killed && e.Npc is not null).Select(e => e.Npc!).Distinct()] : [];

    private string OutcomeName(Language l) => Fight.Outcome switch
    {
        CombatOutcome.Victory => Fight.Enemies.All(e => e.Killed)
            ? l.Pick("victoire, tous les adversaires sont morts", "victory, every enemy is dead")
            : l.Pick("victoire, tous les adversaires sont hors de combat (morts, assommés ou rendus : voir ci-dessous)", "victory, every enemy is out of the fight (dead, knocked out or surrendered: see below)"),
        CombatOutcome.Defeat when Fight.Player.Dead => l.Pick("défaite, le personnage est mort", "defeat, the character is dead"),
        CombatOutcome.Defeat => l.Pick("défaite, le personnage est hors de combat à la merci des survivants", "defeat, the character is down at the mercy of the survivors"),
        CombatOutcome.Escaped => l.Pick("fuite, le personnage a échappé à ses adversaires", "escape, the character got away from the enemies"),
        _ => l.Pick("combat interrompu", "fight interrupted"),
    };

    public JsonElement Save() => JsonSerializer.SerializeToElement(Fight.Save(), CharacterSheetJson.Options);

    internal static FightState Load(JsonElement state) =>
        state.Deserialize<FightState>(CharacterSheetJson.Options) ?? throw new InvalidDataException("Empty fight in game save.");
}
