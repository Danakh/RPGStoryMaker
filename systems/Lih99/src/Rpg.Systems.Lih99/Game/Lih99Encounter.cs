using System.Text.Json;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Lih99.Characters;
using Rpg.Systems.Lih99.Combat;
using Rpg.Systems.Lih99.Definitions;

namespace Rpg.Systems.Lih99.Game;

/// <summary>A <see cref="Fight"/> inside a game.</summary>
public sealed class Lih99Encounter(Fight fight) : IEncounter
{
    private int _shown;

    public Fight Fight => fight;

    public bool IsOver => fight.IsOver;

    public IReadOnlyList<EncounterLine> TakeNewLines()
    {
        var lines = fight.Log.Skip(_shown).ToList();
        _shown = fight.Log.Count;
        return lines;
    }

    public bool Act(string command)
    {
        bool acted = fight.Act(command);
        // Once over, the sheets already hold the end of the fight.
        if (!fight.IsOver)
            fight.SaveMembers();
        return acted;
    }

    public string? AutoCommand => "auto";

    public LocalizedText Help => fight.Formation ? LocalizedText.Create(l => Fight.Help[l] + "\n" + Fight.FormationHelp[l]) : Fight.Help;

    public LocalizedText Status => LocalizedText.Create(l =>
    {
        var lines = new List<string> { $"Round {fight.Round}" };
        if (fight.Formation)
        {
            lines[0] += $" — {Order(l)}";
            if (fight.AwaitsHero)
                lines.Add(l.Pick($"  Au tour de {fight.Actor.Name[l]}.", $"  {fight.Actor.Name[l]}'s turn."));
        }
        lines.AddRange(fight.Members.Select(m => $"  {m.Name[l]} : {m.HitPoints}/{m.MaxHitPoints} {l.Pick("PV", "HP")}{(m.IsMonster ? "" : $", {fight.StatsOf(m).MagicPoints} {l.Pick("PM", "MP")}")} — {StateOf(m)[l]}"));
        lines.AddRange(fight.Enemies.Select((e, i) => $"  {i + 1}. {e.Name[l]} : {Condition(e)[l]}{(StateOf(e)[l] is { Length: > 0 } state ? $" — {state}" : "")}"));
        if (fight.Remaining.Where(f => f.Reserve).ToList() is { Count: > 0 } waiting)
            lines.Add("  " + l.Pick("En réserve : ", "In reserve: ") + string.Join(", ", waiting.Select(f => f.Name[l])));
        return string.Join("\n", lines);
    });

    private string Order(Language l) => string.Join(" → ", fight.Upcoming.Select(f => f.Name[l]));

    private static readonly LocalizedText Gear = new("Équipement", "Equipment");

    /// <summary>The menus of a fight in formation, and the commands each holds.</summary>
    private static readonly IReadOnlyList<(LocalizedText Title, string[] Words)> Menus =
    [
        (new("Attaquer", "Attack"), ["attack", "element", "sweep"]),
        (new("Compétences", "Skills"), ["strike", "slash", "savage", "royal", "pent", "dead", "bulwark", "plating", "jinx", "slow", "overdrive", "bond", "call"]),
        (new("Magie", "Magic"), ["bolt", "storm", "wall", "heal", "group", "purify", "starfall", "burst", "release", "law"]),
        (new("Objets", "Items"), ["item", "orb"]),
        (Gear, ["equip"]),
        (new("Tactique", "Tactics"), []),
    ];

    /// <summary>The same commands by what one does instead of by enemy: Attack, Skills, Magic, Items, Equipment, Tactics.</summary>
    /// <param name="worn">What the one playing has in hand and on the body, told with the equipment.</param>
    private static List<EncounterCommandGroup> ByMenu(IEnumerable<EncounterCommandGroup> byEnemy, IEnumerable<EncounterCommand> others, LocalizedText worn)
    {
        var all = byEnemy.SelectMany(g => g.Commands.Select(c => c with
        {
            Label = c.Command.StartsWith("attack ", StringComparison.Ordinal) ? g.Title : LocalizedText.Create(l => $"{c.Label[l]} → {g.Title[l]}"),
        })).Concat(others).ToList();
        string Word(EncounterCommand command) => command.Command.Split(' ')[0];
        return [.. Menus.Select(m => new EncounterCommandGroup(m.Title, [.. all.Where(c => m.Words.Length > 0 ? m.Words.Contains(Word(c)) : !Menus.Any(x => x.Words.Contains(Word(c))))]) { Note = m.Title == Gear ? worn : null })
            .Where(g => g.Commands.Count > 0 || g.Note is not null)];
    }

    private static readonly LocalizedText MagicPoints = new("PM", "MP");

    /// <summary>Nobody sees a monster's HP: only how hurt it looks.</summary>
    private static LocalizedText Condition(Fighter monster) => (monster.HitPoints * 4 / Math.Max(1, monster.MaxHitPoints)) switch
    {
        >= 4 => new("indemne", "unhurt"),
        3 => new("touché", "hurt"),
        2 => new("entamé", "worn"),
        1 => new("mal en point", "in a bad way"),
        _ => new("près de tomber", "about to fall"),
    };

    /// <param name="rows">Says the row held; not needed where it is seen.</param>
    private LocalizedText StateOf(Fighter fighter, bool rows = true) => LocalizedText.Create(l =>
    {
        var parts = new List<string>();
        if (fighter.Dead)
            return l.Pick("mort", "dead");
        if (fighter.Stone)
            return l.Pick("Pétrifié, hors de combat", "Petrified, out of the fight");
        if (fighter.Down)
            return l.Pick($"à terre ({fighter.Successes}✓ {fighter.Failures}✗)", $"down ({fighter.Successes}✓ {fighter.Failures}✗)");
        if (fighter.Reserve)
            return l.Pick("en réserve", "in reserve");
        if (!rows)
            parts.AddRange(fighter.IsFoe ? [Condition(fighter)[l]] : []);
        else if (fight.Formation)
            parts.Add(fighter.Back ? l.Pick("arrière", "back row") : l.Pick("avant", "front row"));
        else if (!fighter.IsMonster && (!fighter.IsFoe || fight.State.Fighters.Any(f => f.IsFoe && f.Back)))
            parts.Add(fight.InFront(fighter) ? l.Pick("avant", "front row") : l.Pick("arrière", "back row"));
        if (fighter.Poison > 0)
            parts.Add(l.Pick("Empoisonné", "Poisoned"));
        if (fighter.Paralyzed)
            parts.Add(l.Pick("Paralysé", "Paralyzed"));
        if (fighter.Petrified > 0)
            parts.Add(l.Pick("Pétrifié", "Petrified"));
        if (fighter.Asleep)
            parts.Add(l.Pick("Endormi", "Asleep"));
        if (fighter.Webbed)
            parts.Add(l.Pick("pris dans les fils", "caught in threads"));
        if (fighter.Plated)
            parts.Add(l.Pick("enduit", "coated"));
        if (fighter.Defending)
            parts.Add(l.Pick("se défend", "defending"));
        if (fighter.Chant is not null)
            parts.Add(fighter.IsMonster ? l.Pick("cercle de lumière", "circle of light") : l.Pick("chante", "chanting"));
        return string.Join(", ", parts);
    });

    public EncounterView View
    {
        get
        {
            bool heroTurn = fight.AwaitsHero;
            var upcoming = fight.Formation ? fight.Upcoming.ToList() : [];
            var title = LocalizedText.Create(l => $"Round {fight.Round}" + (!heroTurn ? "" : fight.Formation ? l.Pick($" — au tour de {fight.Actor.Name[l]}", $" — {fight.Actor.Name[l]}'s turn") : l.Pick(" — à vous de jouer", " — your turn")));
            var participants = fight.State.Fighters.Where(f => !f.Fled && !(fight.Formation && f is { IsMonster: true, Dead: true })).Select(f => new EncounterParticipant(f.Name, !f.IsFoe, f.HitPoints, f.MaxHitPoints, StateOf(f, rows: !fight.Formation),
                heroTurn && f == fight.Actor, !f.Stands, !fight.Formation ? EncounterRow.None : f.Reserve ? EncounterRow.Reserve : f.Back ? EncounterRow.Back : EncounterRow.Front)
            {
                Id = f.Id,
                Picture = f.IsMonster ? Lih99GameRules.PictureOf(f.Monster.Species.Id) : null,
                Turn = upcoming.IndexOf(f) is >= 0 and var turn ? turn : null,
                Power = f.IsFoe || f.IsMonster ? null : new Gauge(MagicPoints, fight.StatsOf(f).MagicPoints, fight.StatsOf(f).MaxMagicPoints),
            }).ToList();
            if (!heroTurn)
                return new EncounterView(title, participants, [], []);

            var (hero, stats) = (fight.Actor, fight.StatsOf(fight.Actor));
            var skills = Catalog.Instance;
            EncounterCommand Skill(string id, string command, CommandColor color) => new(
                LocalizedText.Create(l => l.Pick($"{skills.Skill(id).Name[l]} ({skills.Skill(id).CostAt(stats.Rank)} PM)", $"{skills.Skill(id).Name[l]} ({skills.Skill(id).CostAt(stats.Rank)} MP)")), command, skills.Skill(id).Description, color);
            bool Can(string id) => fight.CannotUse(hero, id) is null;
            // The elements the hero may chant, then the Greater spells: ("", element) or (" greater", element).
            var chants = Enum.GetValues<Element>().Where(e => fight.CannotChant(hero, "bolt", e, false) is null).Select(e => (Greater: false, Element: e))
                .Concat(Enum.GetValues<Element>().Where(e => fight.CannotChant(hero, "bolt", e, true) is null).Select(e => (Greater: true, Element: e))).ToList();
            LocalizedText ChantName(string spell, (bool Greater, Element Element) chant) =>
                LocalizedText.Create(l => $"{skills.Skill(spell).Name[l]}{(chant.Greater ? l.Pick(" supérieur", " (greater)") : "")} : {Terms.Name(chant.Element)[l]}");
            string ChantWords((bool Greater, Element Element) chant) => Terms.Name(chant.Element).English.ToLowerInvariant() + (chant.Greater ? " greater" : "");

            var groups = new List<EncounterCommandGroup>();
            var enemies = fight.Enemies;
            for (int i = 0; i < enemies.Count; i++)
            {
                var commands = new List<EncounterCommand>();
                bool within = fight.CannotReach(hero, enemies[i]) is null;
                if (within)
                    commands.Add(new(new("Attaquer", "Attack"), $"attack {i + 1}", LocalizedText.Create(l =>
                        $"2d10 + {stats.Accuracy} ; {stats.CombatRank}d{stats.WeaponDie} + {stats.DamageBonus}"), CommandColor.Orange));
                foreach (var (id, word) in new[] { ("power-strike", "strike"), ("slash", "slash"), ("savage-strike", "savage"), ("royal-strike", "royal"), ("pent-up-strike", "pent") }.Where(s => within && Can(s.Item1)))
                    commands.Add(Skill(id, $"{word} {i + 1}", CommandColor.Blue));
                if (Can("dead-or-alive") && enemies[i] is not { IsMonster: true, Monster.Boss: true })
                    commands.Add(Skill("dead-or-alive", $"dead {i + 1}", CommandColor.Purple));
                if (fight.CannotBond(hero, enemies[i]) is null)
                    commands.Add(Skill("bond", $"bond {i + 1}", CommandColor.Green));
                if (within && fight.CannotStrikeWithElement(hero) is null && stats.WeaponElement is { } imbued)
                    commands.Add(new(LocalizedText.Create(l => $"{Terms.Name(imbued.Element)[l]} ({Fight.ElementCost} {l.Pick("PM", "MP")})"), $"element {i + 1}",
                        new("Attaque de l'élément de l'arme : + Rang aux dégâts, faiblesse comprise", "Attack of the weapon's element: + Rank to damage, weakness included"), CommandColor.Purple));
                if (stats.Sheet.Count(Fight.RuinOrb) > 0)
                    commands.Add(new(skills.Item(Fight.RuinOrb).Name, $"orb {i + 1}", LocalizedText.Create(l => $"{10 * stats.Sheet.Level} {l.Pick("dégâts", "damage")}. " + (stats.SacrificeCharm is null
                        ? l.Pick("VOUS EN MOURREZ", "YOU WILL DIE OF IT") : l.Pick("Votre amulette se brisera à votre place", "Your charm will break in your place"))), CommandColor.Red));
                if (within && fight.CannotSweep(hero) is null)
                    for (int j = i + 1; j < enemies.Count; j++)
                    {
                        var other = enemies[j];
                        if (fight.CannotReach(hero, other) is not null)
                            continue;
                        commands.Add(new(LocalizedText.Create(l => l.Pick($"Balayer, avec {other.Name[l]}", $"Sweep, with {other.Name[l]}")), $"sweep {i + 1} {j + 1}",
                            new("Deux ennemis d'un coup : −4 en Précision, moitié des dégâts", "Two enemies in one swing: −4 Accuracy, half damage"), CommandColor.Orange));
                    }
                if (Can("bolt"))
                    foreach (var chant in chants)
                        commands.Add(new(ChantName("bolt", chant), $"bolt {i + 1} {ChantWords(chant)}", skills.Skill("bolt").Description, CommandColor.Purple));
                if (commands.Count > 0)
                    groups.Add(new(enemies[i].Name, [.. commands.Select(c => c with { Target = enemies[i].Id, Action = c.Label })]));
            }

            var others = new List<EncounterCommand>();
            foreach (var spell in new[] { "storm", "wall" }.Where(Can))
                foreach (var chant in chants)
                    others.Add(new(ChantName(spell, chant), $"{spell} {ChantWords(chant)}", skills.Skill(spell).Description, CommandColor.Purple));
            if (Can("bulwark") && !fight.Sheltered(hero))
                others.Add(Skill("bulwark", "bulwark", CommandColor.Orange));
            if (fight.CannotCall(hero) is null && fight.State.Call is { } answer)
                others.Add(new(LocalizedText.Create(l => l.Pick($"Appeler : {skills.Monsters.First(m => m.Id == answer.Species).Name[l]}", $"Call: {skills.Monsters.First(m => m.Id == answer.Species).Name[l]}")), "call",
                    new("Un monstre de votre labyrinthe se bat à vos côtés jusqu'à la fin du combat, une fois par jour", "A monster of your labyrinth fights at your side until the end of the fight, once a day"), CommandColor.Green));
            if (Can("sacred-bulwark") && !fight.Sheltered(hero, sacred: true))
                others.Add(Skill("sacred-bulwark", "bulwark sacred", CommandColor.Orange));
            if (Can("group-heal"))
                others.Add(Skill("group-heal", "group heal", CommandColor.Green));
            if (Can("group-heal") && fight.CannotHealMore(hero) is null)
                others.Add(new(LocalizedText.Create(l => $"{skills.Skill("greater-group-heal").Name[l]} ({Fight.SpellCost(skills.Skill("group-heal"), stats.Rank, true)} {l.Pick("PM", "MP")})"), "group heal greater", skills.Skill("greater-group-heal").Description, CommandColor.Green));
            var medicines = stats.Sheet.Items.Keys.Select(skills.Item).Where(i => i.Kind == ItemKind.Medicine).ToList();
            foreach (var member in fight.Members.Where(m => m is { Dead: false, Reserve: false }))
            {
                var name = member.Name.French;
                void Offer(LocalizedText action, string command, LocalizedText? hint, CommandColor color, LocalizedText? label = null) =>
                    others.Add(new(label ?? LocalizedText.Create(l => $"{action[l]} → {name}"), command, hint, color) { Target = member.Id, Action = action });
                if (Can("heal") && member.HitPoints < member.MaxHitPoints)
                    Offer(skills.Skill("heal").Name, $"heal {name}", skills.Skill("heal").Description, CommandColor.Green);
                foreach (var item in medicines.Where(i => (i.Hp is not null && member.HitPoints < member.MaxHitPoints) || (i.Cures && member.Poison > 0) || (i.Mp is not null && !member.IsMonster && fight.StatsOf(member) is var s && s.MagicPoints < s.MaxMagicPoints)))
                    Offer(LocalizedText.Create(l => $"{item.Name[l]} (× {stats.Sheet.Count(item.Id)})"), $"item {item.Id} {name}", null, CommandColor.Green,
                        LocalizedText.Create(l => $"{item.Name[l]} → {name} (× {stats.Sheet.Count(item.Id)})"));
                if (Can("purification") && Fight.Afflicted(member))
                    Offer(skills.Skill("purification").Name, $"purify {name}", skills.Skill("purification").Description, CommandColor.Green);
                if (Can("plating") && member.Stands && !member.Plated)
                    Offer(skills.Skill("plating").Name, $"plating {name}", skills.Skill("plating").Description, CommandColor.Green);
                if (member != hero && member.Stands)
                    Offer(new("Aider", "Help"), $"help {name}", new("Sa prochaine attaque est favorable", "Their next attack is favorable"), CommandColor.Orange, new($"Aider {name}", $"Help {name}"));
            }
            foreach (var item in fight.EquipmentFor(hero))
                others.Add(new(LocalizedText.Create(l => l.Pick($"Équiper : {item.Name[l]}", $"Equip: {item.Name[l]}")), $"equip {item.Id}", LocalizedText.Create(l =>
                    (stats.Sheet.Worn(item.BodySlot!) is { } held ? l.Pick($"À la place de : {held.Name[l]}. ", $"In place of: {held.Name[l]}. ") : "") + l.Pick("Déplacement : l'action reste", "A move: the action remains")), CommandColor.Yellow));
            others.Add(new(new("Se défendre", "Defend"), "defend", new("+3 en Esquive jusqu'au prochain tour", "+3 Evasion until the next turn"), CommandColor.Orange));
            if (fight.CannotMove(hero, !hero.Back) is not null)
                foreach (var other in fight.SwapsFor(hero, !hero.Back))
                    others.Add(new(LocalizedText.Create(l => l.Pick($"Échanger sa place avec {other.Name[l]}", $"Swap places with {other.Name[l]}")), $"{(hero.Back ? "front" : "back")} {other.Name.French}", new("Déplacement : l'action reste", "A move: the action remains"), CommandColor.Yellow)
                    {
                        Target = other.Id, Action = new("Échanger sa place", "Swap places"),
                    });
            else if (hero.Back)
                others.Add(new(new("Passer à l'avant", "Move to the front row"), "front", new("Déplacement : l'action reste", "A move: the action remains"), CommandColor.Yellow));
            else if (fight.Members.Count(m => m.Stands) > 1)
                others.Add(new(new("Passer à l'arrière", "Move to the back row"), "back", new("Déplacement : l'action reste", "A move: the action remains"), CommandColor.Yellow));
            if (!fight.HasBoss && !(fight.Formation && fight.State.FledRound == fight.Round))
                others.Add(new(new("Fuir", "Flee"), "flee", new("Tout le tour du groupe, sur les jambes du plus lent", "The party's whole turn, on its slowest member's legs"), CommandColor.Red));
            if (fight.CannotDemand is null)
                others.Add(new(new("Exiger la reddition", "Demand surrender"), "demand", Fight.DemandRule, CommandColor.Blue));
            if (fight.AgainstPeople)
                others.Add(new(new("Se rendre", "Yield"), "yield", new("Déposer les armes : le combat s'arrête, l'adversaire décide de la suite", "Lay down your arms: the fight stops, the opponent decides what follows"), CommandColor.Red));
            others.Add(new(new("Tour automatique", "Automatic turn"), "auto"));
            if (fight.Formation && hero != fight.Hero)
                others.Add(new(new("Suivre sa tactique tout le combat", "Follow their tactics for the whole fight"), "delegate"));
            foreach (var member in fight.Members.Where(m => m is { Delegated: true, Dead: false, Reserve: false }))
                others.Add(new(LocalizedText.Create(l => l.Pick($"Reprendre en main {member.Name[l]}", $"Take back {member.Name[l]}")), $"resume {member.Name.French}") { Target = member.Id, Action = new("Reprendre en main", "Take back") });
            if (hero == fight.Hero && stats.Sheet.Isekai)
                others.Add(new(new("Remise à zéro (voir)", "Character Reset (see)"), "reset", new("Ses points bonus et comment les redistribuer ; la remise elle-même prend l'action", "Their bonus points and how to distribute them again; the reset itself takes the action")));
            if (hero.Double == DoubleChant.SecondSpell)
            {
                others.Add(new(new("Pas de second sort", "No second spell"), "pass"));
                bool Offered(EncounterCommand command) => !Fight.NotASpell(command.Command.Split(' '));
                groups = [.. groups.Select(g => g with { Commands = [.. g.Commands.Where(Offered)] }).Where(g => g.Commands.Count > 0)];
                others = [.. others.Where(Offered)];
            }
            if (fight.Formation)
                groups = ByMenu(groups, others, LocalizedText.Create(l => stats.Sheet.Equipped.Count == 0 ? l.Pick("Rien d'équipé.", "Nothing equipped.")
                    : string.Join(" · ", Slots.All.Where(s => stats.Sheet.Worn(s.Id) is not null).Select(s => $"{s.Name[l]}{l.Pick(" : ", ": ")}{stats.Sheet.Worn(s.Id)!.Name[l]}"))));
            else
                groups.Add(new(new("Autres actions", "Other actions"), others));

var walls = fight.State.Walls.Select(w => new SheetEntry(skills.Skill("wall").Name, Terms.Name(w.Element)));
            return new EncounterView(title, participants,
            [
                // In formation, everyone's MP and row are seen with their portrait.
                .. fight.Formation ? [] : new SheetEntry[]
                {
                    new(MagicPoints, LocalizedText.Invariant($"{stats.MagicPoints}/{stats.MaxMagicPoints}")),
                    new(new("Rangée", "Row"), fight.InFront(hero) ? new("avant", "front") : new("arrière", "back")),
                },
                .. walls,
            ], groups, Menus: fight.Formation);
        }
    }

    public LocalizedText Report => LocalizedText.Create(l =>
    {
        var lines = new List<string>
        {
            fight.Outcome switch
            {
                FightOutcome.Victory when fight.AgainstPeople => l.Pick("Combat gagné : les adversaires sont hors de combat.", "Fight won: the opponents are out of the fight."),
                FightOutcome.Fled when fight.AgainstPeople => l.Pick("Le groupe a fui ; les adversaires encore debout sont toujours là.", "The party fled; the opponents still standing are still there."),
                FightOutcome.Yielded => l.Pick("Le personnage s'est rendu, vivant : raconte ce que l'adversaire en fait (il épargne, dépouille, capture ou remet aux Chevaliers), sans tuer personne.", "The character yielded, alive: tell what the opponent does with them (spares, strips, captures or hands them to the Knights), killing nobody.")
                    + (fight.State.Cause == FightCause.Duel ? l.Pick(" Un vaincu épargné : le duel compte comme un match nul.", " The loser is spared: the duel counts as a draw.") : ""),
                FightOutcome.Victory => l.Pick("Combat gagné : les monstres sont vaincus ou en fuite. Un monstre vaincu se change en fumée, il ne laisse ni corps ni blessé.", "Fight won: the monsters are defeated or gone. A defeated monster turns into smoke, it leaves neither body nor wounded."),
                FightOutcome.Fled => l.Pick("Le groupe a fui ; les monstres restants sont toujours là.", "The party fled; the remaining monsters are still there."),
                _ => l.Pick("Combat perdu : tout le groupe est tombé. Les survivants reviennent à eux avec 1 PV ; raconte comment ils ont été laissés pour morts, traînés à l'abri ou secourus.", "Fight lost: the whole party fell. The survivors come round with 1 HP; tell how they were left for dead, dragged to safety or rescued."),
            },
        };
        lines.AddRange(fight.Members.Select(m => m.Fled ? l.Pick($"{m.Name[l]} est reparti libre.", $"{m.Name[l]} went free.") : m.Dead ? l.Pick($"{m.Name[l]} est mort : c'est définitif.", $"{m.Name[l]} is dead: it is final.")
            : $"{m.Name[l]} : {m.HitPoints}/{m.MaxHitPoints} {l.Pick("PV", "HP")}{(m.Poison > 0 ? l.Pick(", Empoisonné", ", Poisoned") : "")}."));
        foreach (var person in fight.Foes.Where(f => !f.IsMonster && !f.Stands))
            lines.Add($"{person.Name[l]} : " + (person.Surrendered ? l.Pick("s'est rendu, vivant, à la merci du groupe.", "surrendered, alive, at the party's mercy.") : person.Dead ? l.Pick("mort.", "dead.") : l.Pick("à terre, vivant, à la merci du groupe.", "down, alive, at the party's mercy.")));
        if (fight.Outcome == FightOutcome.Victory && fight.Foes.Any(f => f is { IsMonster: false, Dead: false }))
            lines.Add(l.Pick("Demande au joueur ce qu'il fait des vaincus ; sa décision passe par decide_fate, jamais par ta seule narration. ", "Ask the player what they do with the defeated; their decision goes through decide_fate, never through your narration alone. ")
                + Lih99Character.LawOn(fight.State.Cause)[l]);
        foreach (var criminal in fight.Criminals)
            lines.Add(l.Pick($"{criminal.Name[l]} est désormais Hors-la-loi : sa carte d'âme le dit, plus rien ne le protège, seul le pardon d'un noble ou du temple l'en lave.", $"{criminal.Name[l]} is now an Outlaw: their Soul Card says so, nothing protects them any more, only the pardon of a noble or of the temple cleanses it."));
        if (fight.ExperienceEach > 0)
            lines.Add(l.Pick($"{fight.ExperienceEach} PX par membre déjà attribués par le moteur (n'utilise pas award_xp pour ce combat).",
                $"{fight.ExperienceEach} XP per member already awarded by the engine (do not use award_xp for this fight)."));
        if (fight.Loot.Count > 0)
            lines.Add(l.Pick("Butin déjà ramassé : ", "Loot already picked up: ") + fight.LootText(l) + ".");
        return string.Join("\n", lines);
    });

    public IReadOnlyList<string> Defeated => [.. fight.Foes.Where(m => m.Dead && m.Npc is not null).Select(m => m.Npc!)];

    /// <summary>Those going along who fought and died.</summary>
    public IReadOnlyList<string> FallenFollowers => fight.IsOver ? [.. fight.Members.Where(m => m is { Ally: true, Dead: true, Npc: not null }).Select(m => m.Npc!)] : [];

    public JsonElement? Survivors => fight.Outcome == FightOutcome.Defeat ? JsonSerializer.SerializeToElement(fight.Remaining, CharacterSheet.JsonOptions) : null;

    public JsonElement Save() => JsonSerializer.SerializeToElement(fight.State, CharacterSheet.JsonOptions);
}
