using Rpg.Localization;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Text interface of a fight, shared by the CLI and the game master loop: player commands typed in either language
/// ("attaque 1", "attack 1 2", "approche 2", "pointe"…), status of the player's turn and help.
/// Enemies and attacks are designated by their number in the status lists (or by name).
/// </summary>
public static class FightCommands
{
    /// <summary>Runs one player command. Throws <see cref="LocalizedException"/> for an invalid command; returns false for "help".</summary>
    public static bool Execute(Fight fight, string line)
    {
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
            return false;
        var command = RulesText.Normalize(words[0]);
        var rest = words.Skip(1).ToArray();
        // "second souffle" / "second wind" / "action surge" are two words.
        if (command is "second" or "action" or "divine" or "turn" or "reckless" or "coup" or "botte" or "tactical" && rest.Length > 0)
            (command, rest) = (command + RulesText.Normalize(rest[0]), rest[1..]);
        // "pointe bonus" / "dash bonus": the Bonus Action version (Cunning Action).
        bool bonus = rest.Length > 0 && RulesText.Normalize(rest[^1]) == "bonus";

        // A creature the player commands has its attacks and its moves, nothing of a character's.
        if (fight.Current.IsAlly && !AllyCommands.Contains(command))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{fight.Current.Name[l]} : attaque, approche, aller, recule, pointe, désengagement, esquive, auto ou fin.",
                $"{fight.Current.Name[l]}: attack, approach, move, retreat, dash, disengage, dodge, auto or end.")));

        // Class abilities come from the registry: the definition gives the words naming it and how to read what follows
        // ("imposition 5 Mira", "forme loup", "frappe repli", "patience credo").
        if (Features.ActivatedAbilities.ByCommand(command) is { } ability)
        {
            var (abilityWords, ally) = ability.TargetsAlly ? TrailingAlly(fight, rest) : (rest, null);
            // Aimed at an enemy: its number (or the only enemy left for an ability with no use on oneself).
            string? enemy = null;
            if (ability.TargetsEnemy)
            {
                if (abilityWords.FirstOrDefault(w => int.TryParse(w, out _)) is { } number)
                {
                    enemy = Target(fight, number).Id;
                    abilityWords = [.. abilityWords.Where(w => w != number)];
                }
            }
            // On a map, a breath is aimed at a square: "exhale cone e5".
            var towards = ability.Area is null ? null : TrailingSquare(fight, ref abilityWords, 0);
            int? amount = ability.TakesAmount ? abilityWords.Select(w => int.TryParse(w, out int n) ? n : (int?)null).FirstOrDefault(n => n is not null) : null;
            var use = new Features.AbilityUse(ally is null || ally == fight.Current ? null : ally.Id, amount, ability.ParseOption?.Invoke(abilityWords)) { EnemyId = enemy };
            return fight.Aiming(towards, () =>
            {
                fight.UseAbility(ability.Id, use);
                return true;
            });
        }

        if (fight.Grid is not null && MapCommand(fight, command, rest))
            return true;

        switch (command)
        {
            case "a" or "attaque" or "attaquer" or "attack":
            {
                // "attaque 1 2"; "attaque 1 dégainer arc long" / "attack 1 draw longbow": a weapon put away, drawn with the attack.
                int drawAt = Array.FindIndex(rest, w => RulesText.Normalize(w) is "degainer" or "degaine" or "draw");
                var target = Target(fight, drawAt == 0 ? null : rest.ElementAtOrDefault(0));
                var weaponText = drawAt >= 0 ? string.Join(' ', rest[(drawAt + 1)..]) : rest.ElementAtOrDefault(1);
                var (option, draw) = Weapon(fight, weaponText is { Length: > 0 } ? weaponText : null, target, extra: false, drawOnly: drawAt >= 0);
                fight.Attack(option.Id, target.Id, draw ? option.ItemId : null);
                return true;
            }
            case "b" or "bonus" or "extra":
            {
                var target = Target(fight, rest.ElementAtOrDefault(0));
                fight.LightExtraAttack(Weapon(fight, rest.ElementAtOrDefault(1), target, extra: true).Option.Id, target.Id);
                return true;
            }
            case "ap" or "approche" or "approcher" or "approach":
                fight.Approach(Target(fight, rest.ElementAtOrDefault(0)).Id);
                return true;
            case "r" or "recule" or "reculer" or "retreat":
                fight.Retreat();
                return true;
            case "fuite" or "fuir" or "flee":
                fight.Flee();
                return true;
            case "p" or "pointe" or "dash":
                fight.Dash(bonus);
                return true;
            case "d" or "desengagement" or "disengage":
                fight.Disengage(bonus);
                return true;
            case "arme" or "weapon" or "sacred" or "sacredweapon" when command is "sacred" or "sacredweapon"
                || rest.Any(w => RulesText.Normalize(w) is "sacree" or "sacred"):
                fight.SacredWeapon();
                return true;
            case "arme" or "weapon":
            {
                // "arme 2", "arme spirituelle 2", "weapon 2": the Spiritual Weapon of the registry, at the enemy named last.
                var who = rest.Where(w => RulesText.Normalize(w) is not ("spirituelle" or "spiritual")).LastOrDefault();
                fight.UseAbility("spiritual-weapon", new Features.AbilityUse { EnemyId = who is null ? null : Target(fight, who).Id });
                return true;
            }
            case "convertir" or "convert":
                fight.ConvertSlot(rest.Select(w => int.TryParse(w, out int n) ? n : 0).FirstOrDefault(n => n > 0));
                return true;
            case "emplacement" or "creer" or "slot" or "create":
                fight.CreateSlot(rest.Select(w => int.TryParse(w, out int n) ? n : 0).FirstOrDefault(n => n > 0));
                return true;
            case "degainer" or "degaine" or "draw":
                // "dégainer épée longue", "draw longsword": into a free hand, a manipulation (else the Utilize action).
                if (rest.Length == 0)
                    throw new LocalizedException("Précisez l’arme à dégainer.", "Specify the weapon to draw.");
                fight.Draw(string.Join(' ', rest));
                return true;
            case "ranger" or "rengainer" or "stow" or "sheathe" or "retirer" or "doff":
                // "ranger épée à deux mains": a manipulation (else the Utilize action); "retirer bouclier": the Utilize action.
                if (rest.Length == 0)
                    throw new LocalizedException("Précisez l’arme à ranger (ou le bouclier).", "Specify the weapon to put away (or the shield).");
                fight.Stow(string.Join(' ', rest));
                return true;
            case "poser" or "lacher" or "drop":
                // "poser torche", "drop torch": set down lit at the character's feet, free.
                if (rest.Length == 0)
                    throw new LocalizedException("Précisez ce que vous posez (torche…).", "Specify what you set down (torch…).");
                fight.Drop(string.Join(' ', rest));
                return true;
            case "pacte" or "pact" or "lier" or "bond":
                // "pacte épée longue", "pact longsword": Pact of the Blade, a Bonus Action.
                fight.BondPactWeapon(string.Join(' ', rest));
                return true;
            case "capote" or "hood":
                // "capote", "hood lantern": lowers or raises the hood of the lit Hooded Lantern, a Bonus Action.
                fight.Hood(string.Join(' ', rest));
                return true;
            case "ramasser" or "pickup" or "pick":
                // "ramasser torche", "pick up torch": into a free hand, a manipulation (else the Utilize action).
                rest = rest.Length > 0 && RulesText.Normalize(rest[0]) == "up" ? rest[1..] : rest;
                if (rest.Length == 0)
                    throw new LocalizedException("Précisez ce que vous ramassez (torche…).", "Specify what you pick up (torch…).");
                fight.PickUp(string.Join(' ', rest));
                return true;
            case "e" or "esquive" or "dodge":
                fight.Dodge();
                return true;
            case "reveiller" or "secouer" or "wake" or "shake":
                fight.Wake(Sleeper(fight, string.Join(' ', rest)).Id);
                return true;
            case "extraire" or "pull":
            {
                // "extraire [allié]" / "pull [out] [ally]": out of a gelatinous cube.
                var named = rest.Length > 0 && RulesText.Normalize(rest[0]) == "out" ? rest[1..] : rest;
                fight.PullOut(Caught(fight, string.Join(' ', named)).Id);
                return true;
            }
            case "f" or "fin" or "end":
                fight.EndTurn();
                return true;
            case "auto":
                CombatTactics.PlayPlayerTurn(fight);
                return true;
            case "boire" or "bois" or "drink" or "manger" or "mange" or "eat" or "utiliser" or "utilise" or "use" or "enduire" or "coat"
                or "jeter" or "jette" or "throw":
            {
                // "boire potion", "use potion-of-healing", "enduire" (the Basic Poison carried), "jeter acide 2", "throw acid 2";
                // "utiliser potion Mira", "utiliser trousse Mira": given to a companion.
                // "utiliser gemme 2": the beam at enemy 2; "utiliser gemme cône": its Cone.
                // On a map, its area is aimed at a square: "utiliser gemme cône e5".
                var spot = TrailingSquare(fight, ref rest, 1);
                bool cone = rest.Length > 1 && RulesText.Normalize(rest[^1]) is "cone";
                if (cone)
                    rest = rest[..^1];
                var (itemWords, receiver) = TrailingAlly(fight, rest);
                var (item, enemy) = ItemAndEnemy(itemWords);
                if (item.Length == 0 && command is "enduire" or "coat")
                    item = fight.CarriedConsumables.Select(c => c.Item).FirstOrDefault(i => i.Use is Definitions.WeaponPoisonItemUse or Definitions.PoisonItemUse { Type: Definitions.PoisonKind.Injury })?.Id ?? "";
                if (item.Length == 0)
                    throw new LocalizedException("Précisez l’objet.", "Specify the item.");
                if (fight.FindConsumable(item) is { Use: Definitions.ThrownItemUse } thrown)
                    fight.ThrowItem(thrown.Id, enemy is null ? null : Target(fight, enemy).Id);
                else if (command is "jeter" or "jette" or "throw")
                    throw new LocalizedException($"« {item} » n’est pas un objet à lancer que vous portez (acide, feu grégeois, eau bénite, huile).",
                        $"\"{item}\" is not a throwable item you carry (acid, alchemist’s fire, holy water, oil).");
                else if (fight.FindConsumable(item) is { Use: Definitions.CallItemUse } pipes)
                    // "utiliser flûte des égouts 2": two charges, two swarms called.
                    fight.UseItem(pipes.Id, count: enemy is null ? null : int.TryParse(enemy, out int charges) ? charges
                        : throw new LocalizedException($"« {enemy} » : un nombre de charges.", $"\"{enemy}\": a number of charges."));
                else if (fight.FindConsumable(item) is { Use: Definitions.SaveItemUse } saveItem)
                    fight.Aiming<object?>(spot, () =>
                    {
                        fight.UseItem(saveItem.Id, enemy is null ? null : Target(fight, enemy).Id, cone);
                        return null;
                    });
                else
                    fight.Aiming<object?>(spot, () =>
                    {
                        fight.UseItem(item, receiver?.Id);
                        return null;
                    });
                return true;
            }
            case "lancer" or "lance" when ItemAndEnemy(rest) is var (thrownName, thrownAt) && fight.FindConsumable(thrownName) is { Use: Definitions.ThrownItemUse } flask:
                // "lancer fiole d'acide 2": a flask, not a spell.
                fight.ThrowItem(flask.Id, thrownAt is null ? null : Target(fight, thrownAt).Id);
                return true;
            case "sort" or "lancer" or "lance" or "cast" or "spell":
            {
                // "sort trait de feu 2": the spell's name, then the enemy's number if the spell targets one;
                // "niveau 2" / "level 2" anywhere casts it with a spell slot of that level.
                int? slotLevel = null;
                for (int k = 0; k + 1 < rest.Length; k++)
                    if (RulesText.Normalize(rest[k]) is "niveau" or "niv" or "level" or "lvl" && int.TryParse(rest[k + 1], out int lvl))
                    {
                        slotLevel = lvl;
                        rest = [.. rest[..k], .. rest[(k + 2)..]];
                        break;
                    }
                // "parchemin" / "scroll" anywhere: read from a Spell Scroll.
                bool scroll = false;
                for (int k = 0; k < rest.Length; k++)
                    if (RulesText.Normalize(rest[k]) is "parchemin" or "scroll")
                    {
                        scroll = true;
                        rest = [.. rest[..k], .. rest[(k + 1)..]];
                        break;
                    }
                // A Metamagic option anywhere ("accéléré", "quickened"…).
                // Two at most with Sorcery Incarnate: "cast fireball empowered twinned".
                var metamagicIds = new List<string>();
                for (int k = 0; k < rest.Length; k++)
                    if (Fight.MetamagicOptions.FirstOrDefault(o => o.Words.Contains(RulesText.Normalize(rest[k]))) is { Id: not null } option)
                    {
                        metamagicIds.Add(option.Id);
                        rest = [.. rest[..k], .. rest[(k + 1)..]];
                        k--;
                    }
                string? metamagic = metamagicIds.Count == 0 ? null : string.Join(',', metamagicIds);
                // "surcharge" / "overchannel" anywhere: Overchannel (Evoker level 14) maxes this spell's damage.
                bool overchannel = false;
                for (int k = 0; k < rest.Length; k++)
                    if (RulesText.Normalize(rest[k]) is "surcharge" or "overchannel")
                    {
                        overchannel = true;
                        rest = [.. rest[..k], .. rest[(k + 1)..]];
                        break;
                    }
                // On a map, a teleport or an area is aimed at a square: "sort pas brumeux e5" / "cast fireball e5".
                var aimed = TrailingSquare(fight, ref rest, 1);
                string? targetId = null;
                // "sort soins Mira": a character of the party.
                if (TrailingAlly(fight, rest) is ({ Length: > 0 } spellWords, { } healed))
                {
                    targetId = healed.Id;
                    rest = spellWords;
                }
                else if (rest.Length > 1 && int.TryParse(rest[^1], out _))
                {
                    targetId = Target(fight, rest[^1]).Id;
                    rest = rest[..^1];
                }
                if (rest.Length == 0)
                    throw new LocalizedException("Précisez le sort.", "Specify the spell.");
                // "sort souhait trait de feu 2" / "cast wish fire bolt 2": Wish duplicating another spell (CastWishSpell),
                // not the plain "cast wish" (its narrated "alter reality" uses).
                if (rest.Length > 1 && RulesText.Normalize(rest[0]) is "souhait" or "wish")
                {
                    return fight.Aiming(aimed, () =>
                    {
                        fight.CastWishSpell(string.Join(' ', rest[1..]), targetId, scroll);
                        return true;
                    });
                }
                var spellName = string.Join(' ', rest);
                if (targetId is null && fight.Enemies.Count(e => !e.Dead) == 1)
                    targetId = fight.Enemies.First(e => !e.Dead).Id;
                return fight.Aiming(aimed, () =>
                {
                    fight.CastSpell(spellName, targetId, slotLevel, metamagic, scroll, overchannel);
                    return true;
                });
            }
            case "aide" or "help" or "h" or "?":
                // "aide de la terre 2": Land's Aid; "aide 2" / "help 2": the Help action against enemy 2; else the help.
                if (command == "aide" && rest.Any(w => RulesText.Normalize(w) == "terre"))
                {
                    fight.LandsAid(rest.Select(w => int.TryParse(w, out _) ? Target(fight, w).Id : null).FirstOrDefault(id => id is not null));
                    return true;
                }
                if (command is "aide" or "help" && rest.Length > 0)
                {
                    fight.Help(Target(fight, rest[^1]).Id);
                    return true;
                }
                return false;
            case "soutien" or "soutenir":
                fight.Help(Target(fight, rest.ElementAtOrDefault(0)).Id);
                return true;
            case "lutte" or "agripper" or "empoigner" or "grapple" or "grab":
                fight.Grapple(Target(fight, rest.ElementAtOrDefault(0)).Id);
                return true;
            case "bousculade" or "bousculer" or "shove":
            {
                // "bousculade 2" (À terre by default), "bousculade 2 repousser" / "shove 2 push": pushed out of reach.
                var push = rest.Any(w => RulesText.Normalize(w) is "repousser" or "pousser" or "repousse" or "push" or "away");
                var who = rest.FirstOrDefault(w => int.TryParse(w, out _)) ?? rest.FirstOrDefault(w => RulesText.Normalize(w) is not ("repousser" or "pousser" or "repousse" or "push" or "away" or "aterre" or "terre" or "a" or "prone"));
                fight.Shove(Target(fight, who).Id, prone: !push);
                return true;
            }
            case "lacher" or "liberer" or "release":
                fight.Release();
                return true;
            case "monter" or "enselle" or "mount" or "ride":
                fight.Mount(Ally(fight, string.Join(' ', rest)).Id);
                return true;
            case "descendre" or "dismount":
                fight.Dismount();
                return true;
            case "monture" or "steed":
                fight.MountAct(RulesText.Normalize(rest.FirstOrDefault() ?? "") switch
                {
                    "pointe" or "dash" => Fight.MountAction.Dash,
                    "desengagement" or "disengage" => Fight.MountAction.Disengage,
                    "esquive" or "dodge" => Fight.MountAction.Dodge,
                    _ => throw new LocalizedException("Action de la monture : pointe, désengagement ou esquive.", "The mount's action: dash, disengage or dodge."),
                });
                return true;
            case "cacher" or "secacher" or "furtivite" or "hide":
                // "cacher", "se cacher", "hide bonus" (Cunning Action).
                fight.Hide(bonus);
                return true;
            case "se" when rest.Length > 0 && RulesText.Normalize(rest[0]) == "cacher":
                fight.Hide(bonus);
                return true;
            case "evasion" or "echapper" or "sechapper" or "escape":
            case "se" when rest.Length > 0 && RulesText.Normalize(rest[0]) is "liberer" or "echapper":
                fight.Escape();
                return true;
            case "intention" or "ready":
            {
                // "intention" (the best attack against whoever comes), "intention 2" (enemy 2), "intention 2 1" (with attack 1);
                // "intention sort trait de feu 2 [niveau N]": a spell held against enemy 2.
                if (rest.Length > 0 && RulesText.Normalize(rest[0]) is "sort" or "spell" or "cast" or "lancer")
                {
                    var spellWords = rest[1..];
                    int? level = null;
                    for (int k = 0; k + 1 < spellWords.Length; k++)
                        if (RulesText.Normalize(spellWords[k]) is "niveau" or "niv" or "level" or "lvl" && int.TryParse(spellWords[k + 1], out int lvl))
                        {
                            level = lvl;
                            spellWords = [.. spellWords[..k], .. spellWords[(k + 2)..]];
                            break;
                        }
                    string? enemy = spellWords.Length > 1 && int.TryParse(spellWords[^1], out _) ? spellWords[^1] : null;
                    if (enemy is not null)
                        spellWords = spellWords[..^1];
                    if (spellWords.Length == 0)
                        throw new LocalizedException("Précisez le sort.", "Specify the spell.");
                    fight.ReadySpell(string.Join(' ', spellWords), Target(fight, enemy).Id, level);
                    return true;
                }
                var target = rest.Length > 0 ? Target(fight, rest[0]) : null;
                var attacks = fight.AttacksOf(fight.Current);
                string? option = null;
                if (rest.Length > 1)
                    option = int.TryParse(rest[1], out int n) && n >= 1 && n <= attacks.Count ? attacks[n - 1].Id
                        : attacks.FirstOrDefault(o => RulesText.Normalize(o.Name.French).StartsWith(RulesText.Normalize(string.Join(' ', rest[1..])), StringComparison.Ordinal)
                            || RulesText.Normalize(o.Name.English).StartsWith(RulesText.Normalize(string.Join(' ', rest[1..])), StringComparison.Ordinal))?.Id
                        ?? throw new LocalizedException($"Arme inconnue : « {string.Join(' ', rest[1..])} ».", $"Unknown weapon: \"{string.Join(' ', rest[1..])}\".");
                fight.Ready(option, target?.Id);
                return true;
            }
            case "etude" or "etudier" or "study":
                fight.Study(Target(fight, rest.ElementAtOrDefault(0)).Id);
                return true;
            case "observation" or "observer" or "chercher" or "fouiller" or "search":
                fight.Search();
                return true;
            case "influence" or "influencer" or "reddition" or "intimider" or "persuader":
            {
                // "influence 2 [intimidation|persuasion|tromperie|représentation|dressage]": the enemy must give up the fight.
                var who = rest.FirstOrDefault(w => int.TryParse(w, out _)) ?? (rest.Length > 0 && !TryInfluenceSkill(rest[^1], out _) ? rest[0] : null);
                Abilities.Skill? skill = rest.Select(w => TryInfluenceSkill(w, out var s) ? s : (Abilities.Skill?)null).FirstOrDefault(s => s is not null);
                if (skill is null && command is "intimider")
                    skill = Abilities.Skill.Intimidation;
                if (skill is null && command is "persuader")
                    skill = Abilities.Skill.Persuasion;
                fight.Influence(Target(fight, who).Id, skill);
                return true;
            }
            case "inspiration":
                // "inspiration garder" / "inspiration keep": kept for later; "inspiration auto": spent on the next failed roll.
                fight.KeepInspiration(Characters.Inspiration.ParseKeep(rest));
                return true;
            case "reaction":
            {
                // "réaction bouclier 50", "reaction Mira counterspell never": how a member takes a Reaction from now on.
                var (named, kind, setting) = Characters.ReactionSettings.Parse(rest);
                var member = named.Length == 0 ? fight.Player : fight.Party.FirstOrDefault(p => p.Id == named || RulesText.Normalize(p.Name.English) == RulesText.Normalize(named))
                    ?? throw new LocalizedException($"« {named} » n’est pas un membre du groupe.", $"\"{named}\" is not a member of the party.");
                fight.SetReaction(member, kind, setting);
                return true;
            }
            case "assommer" or "knockout" or "knock" or "nonletal" or "nonlethal":
            {
                // "assommer" (on), "assommer non" / "knock out off" (off).
                bool off = rest.Any(w => RulesText.Normalize(w) is "non" or "off" or "tuer" or "kill" or "fin" or "stop");
                fight.KnockOut(!off);
                return true;
            }
            default:
                throw new LocalizedException($"Commande de combat inconnue : « {words[0]} » (aide pour la liste).", $"Unknown combat command: \"{words[0]}\" (help for the list).");
        }
    }

    /// <summary>What a creature the player commands can be told (the words of the commands, normalized).</summary>
    private static readonly HashSet<string> AllyCommands =
    [
        "a", "attaque", "attaquer", "attack", "ap", "approche", "approcher", "approach", "r", "recule", "reculer", "retreat", "p", "pointe", "dash",
        "d", "desengagement", "disengage", "e", "esquive", "dodge", "f", "fin", "end", "auto", "aide", "help", "h", "?", "aller", "va", "deplacer", "move", "go",
        "confier", "delegate", "reprendre", "command", "reaction", "voler", "envoler", "fly", "poser", "atterrir", "land", "ouvrir", "open", "fermer", "close", "enfoncer", "force",
    ];

    /// <summary>On a map, the square a command ends with ("e5"), taken off its words when <paramref name="keep"/> of them are left before it.</summary>
    private static Rpg.Tactics.Cell? TrailingSquare(Fight fight, ref string[] words, int keep)
    {
        if (fight.Grid is null || words.Length <= keep || !Rpg.Tactics.Cell.TryParse(words[^1], out var square))
            return null;
        words = words[..^1];
        return square;
    }

    /// <summary>The commands a map adds: walking to a square, leaving someone to their tactics or taking them back.</summary>
    private static bool MapCommand(Fight fight, string command, string[] rest)
    {
        switch (command)
        {
            case "aller" or "va" or "deplacer" or "move" or "go":
                fight.MoveTo(Rpg.Tactics.Cell.TryParse(rest.LastOrDefault() ?? "", out var cell) ? cell
                    : throw new LocalizedException("Précisez la case : aller e5.", "Specify the square: move e5."));
                return true;
            case "voler" or "envoler" or "fly":
                fight.FlyTo(Feet(rest));
                return true;
            case "poser" or "atterrir" or "land":
                fight.FlyTo(0);
                return true;
            case "ouvrir" or "open":
                fight.OpenDoor(Door(rest));
                return true;
            case "fermer" or "close":
                fight.CloseDoor(Door(rest));
                return true;
            case "enfoncer" or "force":
                fight.ForceDoor(Door(rest));
                return true;
            case "confier" or "delegate":
                fight.Delegate(Commandable(fight, string.Join(' ', rest)), true);
                return true;
            case "reprendre" or "command":
                fight.Delegate(Commandable(fight, string.Join(' ', rest)), false);
                return true;
            default:
                return false;
        }
    }

    /// <summary>A height: "20" in feet, "6m" in meters.</summary>
    private static int Feet(string[] rest)
    {
        var text = string.Concat(rest).Trim().ToLowerInvariant();
        bool meters = text.EndsWith('m');
        return double.TryParse(text.TrimEnd('m', 'f', 't').Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double height)
            ? meters ? (int)Math.Round(height / 1.5) * 5 : (int)height
            : throw new LocalizedException("Précisez la hauteur : voler 6m.", "Specify the height: fly 20.");
    }

    private static Rpg.Tactics.Cell Door(string[] rest) => Rpg.Tactics.Cell.TryParse(rest.LastOrDefault() ?? "", out var cell) ? cell
        : throw new LocalizedException("Précisez la case de la porte : ouvrir e5.", "Specify the square of the door: open e5.");

    private static Combatant Commandable(Fight fight, string text)
    {
        if (text.Length == 0)
            return fight.Current;
        var key = RulesText.Normalize(text);
        return fight.PartySide.Where(fight.Commandable).FirstOrDefault(c => c.Id == text || RulesText.Normalize(c.Name.French) == key || RulesText.Normalize(c.Name.English) == key
                || RulesText.Normalize(c.Name.French.Split(' ')[0]) == key)
            ?? throw new LocalizedException($"Personne à commander ne s’appelle « {text} ».", $"Nobody to command is called \"{text}\".");
    }

    /// <summary>The map in characters: the ground, the party by initial, the enemies by number, "@" for the one playing.</summary>
    private static IEnumerable<string> MapLines(Fight fight, Language l)
    {
        var map = fight.Map!;
        var rows = map.Rows.Select(r => r.ToCharArray()).ToList();
        foreach (var c in fight.Order.Distinct().Where(c => !c.Dead && c.SwallowedBy is null && !Fight.Absent(c) && c.MountId is null && fight.Spotted(c)))
            foreach (var cell in fight.SpaceOf(c)!.Value.Cells().Where(map.Contains))
                rows[cell.Y][cell.X] = c == fight.Current ? '@' : Mark(fight, c)[^1];
        yield return "    " + string.Concat(Enumerable.Range(0, map.Width).Select(x => Rpg.Tactics.Cell.Column(x)[^1]));
        for (int y = 0; y < rows.Count; y++)
            yield return $"{y + 1,3} {new string(rows[y])}";
        yield return l.Pick("    @ : qui joue ; , terrain difficile ; ~ eau ; o obstacle ; # mur ; / porte ; colonnes au-delà de z : aa, ab…",
            "    @: who plays; , Difficult Terrain; ~ water; o obstacle; # wall; / door; columns past z: aa, ab…");
    }

    /// <summary>What stands for someone on the map: an enemy's number in the list, else the first letter of the name.</summary>
    internal static string Mark(Fight fight, Combatant c) => c.IsEnemy ? (fight.Enemies.ToList().IndexOf(c) + 1).ToString() : c.Name.English[..1].ToUpperInvariant();

    /// <summary>Header of the player's turn: hit points, movement, available actions; then enemies and attacks, numbered.</summary>
    public static LocalizedText Status(Fight fight) => LocalizedText.Create(l =>
    {
        var pc = fight.Active;
        var flags = new List<string>();
        if (!pc.ActionUsed || pc.AttacksLeft > 0) flags.Add(l.Pick("Action", "Action"));
        if (fight.CanUseHasteAction) flags.Add(l.Pick("action de Hâte", "Haste action"));
        if (pc.IsAlly)
        {
            var told = new List<string>
            {
                $"— Round {fight.Round} — {pc.Name[l]}{l.Pick(" : ", ": ")}{pc.HitPoints}/{pc.MaxHitPoints} {l.Pick("PV", "HP")}, {l.Pick("CA", "AC")} {pc.ArmorClass}, "
                + l.Pick("déplacement ", "movement ") + RulesText.Distance(pc.MovementLeft, l) + (flags.Count > 0 ? $" — {string.Join(", ", flags)}" : ""),
            };
            told.AddRange(MapLines(fight, l));
            told.AddRange(fight.Enemies.Select((e, n) => $"  {n + 1}. {e.DisplayName[l]} — {(e.Dead ? Fight.OutOfFightName(e)[l] : fight.WhereFrom(pc, e)[l])}"));
            told.AddRange(fight.AttacksOf(pc).Select((o, n) => $"  {n + 1}. {o.Describe()[l]}"));
            return string.Join("\n", told);
        }
        if (pc.Raging) flags.Add(l.Pick("en Rage", "raging"));
        if (pc.Reckless) flags.Add(l.Pick("Témérité", "Reckless Attack"));
        if (pc.PendingSmite is { } smite && fight.Stats().Spells.FirstOrDefault(s => s.Spell.Id == smite) is { } readied)
            flags.Add(readied.Spell.Name[l] + l.Pick(" prêt", " readied"));
        if (pc.ReadiedHit is { } readiedHit) flags.Add(Fight.HitOptionName(readiedHit)[l] + l.Pick(" prêt", " readied"));
        if (fight.LayOnHandsPool > 0) flags.Add(l.Pick($"Imposition des mains {fight.LayOnHandsPool} PV", $"Lay On Hands {fight.LayOnHandsPool} HP"));
        if (pc.CunningStrike is { } strike) flags.Add(Fight.CunningStrikeEffects.Concat(Fight.DeviousStrikeEffects).First(e => e.Id == strike).Name[l] + l.Pick(" prévu", " planned"));
        if (pc.CunningStrike2 is { } strike2) flags.Add(Fight.CunningStrikeEffects.Concat(Fight.DeviousStrikeEffects).First(e => e.Id == strike2).Name[l] + l.Pick(" prévu", " planned"));
        if (pc.BrutalStrike is { } brutal) flags.Add(Fight.BrutalStrikeEffects.Concat(Fight.ImprovedBrutalStrikeEffects).First(e => e.Id == brutal).Name[l] + l.Pick(" prévu", " planned"));
        if (pc.HideDc > 0) flags.Add(l.Pick($"caché (DD {pc.HideDc})", $"hidden (DC {pc.HideDc})"));
        if (pc.NonLethal) flags.Add(l.Pick("frappe pour assommer", "knocking out"));
        if (fight.GrappledByOf(pc) is { } held) flags.Add(l.Pick($"agrippe {held.Name[l]}", $"grappling {held.Name[l]}"));
        if (fight.GrapplerOf(pc) is { } holder) flags.Add(l.Pick($"agrippé par {holder.Name[l]} (évasion DD {pc.GrappleDc})", $"grappled by {holder.Name[l]} (escape DC {pc.GrappleDc})"));
        if (pc.SwallowedBy is { } swallower) flags.Add(l.Pick($"englouti par {fight.Find(swallower).Name[l]}", $"swallowed by {fight.Find(swallower).Name[l]}"));
        if (pc.Readied) flags.Add(l.Pick("Intention prête", "readied action"));
        if (!pc.BonusActionUsed) flags.Add(l.Pick("Action Bonus", "Bonus Action"));
        if (!pc.ReactionUsed) flags.Add(l.Pick("Réaction", "Reaction"));
        var conditions = pc.Conditions.Active.Select(c => RulesText.Name(c)[l]).ToList();
        var lines = new List<string>
        {
            $"— Round {fight.Round} — {pc.Name[l]}{l.Pick(" : ", ": ")}{pc.HitPoints}/{pc.MaxHitPoints} {l.Pick("PV", "HP")}, {l.Pick("CA", "AC")} {pc.ArmorClass}, "
            + l.Pick("déplacement ", "movement ") + RulesText.Distance(pc.MovementLeft, l)
            + (flags.Count > 0 ? $" — {l.Pick("disponible", "available")}{l.Pick(" : ", ": ")}{string.Join(", ", flags)}" : "")
            + (conditions.Count > 0 ? $" — {string.Join(", ", conditions)}" : "")
            + (fight.RemainingSecondWinds > 0 ? l.Pick($" — Second souffle ×{fight.RemainingSecondWinds}", $" — Second Wind ×{fight.RemainingSecondWinds}") : "")
            + (fight.RemainingActionSurges > 0 ? l.Pick($" — Fougue ×{fight.RemainingActionSurges}", $" — Action Surge ×{fight.RemainingActionSurges}") : "")
            + (fight.RemainingRages > 0 ? $" — Rage ×{fight.RemainingRages}" : "")
            + (fight.RemainingFocus > 0 ? l.Pick($" — Credo ×{fight.RemainingFocus}", $" — Focus ×{fight.RemainingFocus}") : "")
            + (fight.RemainingSorceryPoints > 0 ? l.Pick($" — Sorcellerie ×{fight.RemainingSorceryPoints}", $" — Sorcery ×{fight.RemainingSorceryPoints}") : "")
            + (fight.RemainingChannelDivinity > 0 ? l.Pick($" — Conduit divin ×{fight.RemainingChannelDivinity}", $" — Channel Divinity ×{fight.RemainingChannelDivinity}") : ""),
            l.Pick("Adversaires :", "Enemies:"),
        };
        if (fight.LightingText is { } lighting)
            lines.Insert(1, lighting[l]);
        if (fight.Cover != FightCover.None)
            lines.Insert(1, l.Pick("Abris : ", "Cover: ") + Fight.CoverName(fight.Cover)[l] + l.Pick(" hors du contact", " out of melee"));
        if (fight.Grid is not null)
            lines.InsertRange(1, MapLines(fight, l));
        int i = 1;
        foreach (var enemy in fight.Enemies)
        {
            var state = enemy.Dead
                ? Fight.OutOfFightName(enemy)[l]
                : $"{enemy.HitPoints}/{enemy.MaxHitPoints} {l.Pick("PV", "HP")}, {l.Pick("CA", "AC")} {enemy.ArmorClass}, {fight.WhereFrom(pc, enemy)[l]}"
                  + (enemy.Form is not null && Fight.FormOf(enemy) is { } form ? ", " + form.Name[l] : "")
                  + string.Concat(enemy.Conditions.Active.Select(c => ", " + RulesText.Name(c)[l]))
                  + (enemy.HideDc > 0 ? l.Pick($", caché (DD {enemy.HideDc} pour le trouver)", $", hidden (DC {enemy.HideDc} to find it)") : "");
            lines.Add($"  {i++}. {enemy.DisplayName[l]} — {state}");
        }
        lines.Add(l.Pick("Attaques :", "Attacks:"));
        i = 1;
        foreach (var option in fight.AttacksOf(pc))
            lines.Add($"  {i++}. {option.Describe()[l]}");
        if (fight.WildShapeBeast is null && fight.WeaponsToDraw.Count > 0)
            lines.Add(l.Pick($"Armes rangées (mains libres : {fight.FreeHands}, manipulations : {fight.ManipulationsLeft}) : ",
                    $"Weapons put away (free hands: {fight.FreeHands}, manipulations: {fight.ManipulationsLeft}): ")
                + string.Join(", ", fight.WeaponsToDraw.Select(w => w.Name[l])));
        if (fight.CarriedConsumables.Count > 0)
            lines.Add(l.Pick("Consommables : ", "Consumables: ") + string.Join(", ", fight.CarriedConsumables.Select(c => c.Item.Name[l] + (c.Quantity > 1 ? $" ×{c.Quantity}" : ""))));
        var spells = fight.CombatSpells();
        if (spells.Count > 0)
        {
            var stats = fight.Stats();
            var slots = string.Concat(stats.SpellSlots.Select((s, n) => s.Maximum == 0 ? "" : l.Pick($" — emplacements du niveau {n + 1} : {stats.RemainingUses(s)}/{s.Maximum}",
                $" — level {n + 1} slots: {stats.RemainingUses(s)}/{s.Maximum}")));
            lines.Add(l.Pick("Sorts", "Spells") + slots + l.Pick(" :", ":"));
            lines.Add("  " + string.Join(", ", spells.Select(s => s.Spell.Name[l] + (s.Spell.IsCantrip ? "" : $" ({s.Spell.Level})"))));
        }
        return string.Join("\n", lines);
    });

    public static LocalizedText Help { get; } = new(
        """
        Commandes de combat (n° = numéro dans les listes) :
          attaque <adversaire> [arme]     (a)  action Attaque ; arme : la meilleure en main par défaut
          attaque <adversaire> dégainer <arme> dégainer une arme rangée en attaquant (main libre)
          dégainer <arme>, ranger <arme>       une manipulation (1 par tour + 1 par attaque), sinon l’action Utilisation
          retirer bouclier                     action Utilisation
          poser <torche>                       gratuit : posée au sol, elle éclaire toujours
          ramasser <torche>                    une manipulation (comme dégainer)
          capote                               action Bonus : baisser ou relever la capote de la lanterne
          bonus <adversaire> [arme]       (b)  attaque supplémentaire avec une autre arme Légère
          approche <adversaire>           (ap) se rapprocher d’un cran (contact ← proche ← loin)
          recule                          (r)  s’éloigner de tous d’un cran ; fuite si tous sont loin
          fuir                                 Pointe et courir loin de tous (fin du tour) ; pas après une attaque
          sort <nom> [adversaire] [niveau N]   lancer un sort (ex. sort trait de feu 2, sort soins niveau 2 ; « parchemin » : lu sur un parchemin de sort)
          boire <potion>, enduire              action Bonus : potion de guérison, antidote ; poison standard sur l’arme
          … <compagnon>                        soigner un compagnon : sort soins Mira, utiliser potion Mira, imposition Mira
          jeter <objet> <adversaire>           à la place d’une attaque : acide, feu grégeois, eau bénite, huile (main libre)
          utiliser <objet> [adversaire|cône]   objet magique : flûte terrifiante, gemme d’illumination 2, gemme cône, poudre à éternuer, flûte des égouts 2 (charges)
          sur une carte : aller <case> (aller e5), sort boule de feu <case> (toute zone : sort, souffle, objet), sort pas brumeux <case> ; confier [nom] à sa tactique, reprendre [nom]
          voler <hauteur>m, atterrir : prendre ou perdre de la hauteur, pour autant de déplacement (il faut une Vitesse de vol)
          ouvrir <case>, fermer <case> : une porte de la carte (interaction gratuite, sinon l’action) ; enfoncer <case> : la forcer (action, Force (Athlétisme) DD 15)
          pointe (p), désengagement (d), esquive (e), second souffle (s), fougue
          pointe bonus, désengagement bonus : par une action Bonus (Ruse)
          étincelle <adversaire> | étincelle soins, renvoi : Conduit divin (Étincelle divine, Renvoi des morts-vivants)
          arme <adversaire> : l’Arme spirituelle attaque de nouveau (action Bonus)
          caresse <adversaire> : Caresse du vampire attaque de nouveau (action Magie)
          survivance : Conduit divin (Survivance) ; visée : Visée appliquée (action Bonus)
          frappe croc-en-jambe | frappe repli : Frappe malicieuse avec la prochaine Attaque sournoise du tour
          rage : entrer en Rage (action Bonus) ; prolonger : prolonger la Rage sans attaquer ; témérité : avant la première attaque
          imposition [PV] : Imposition des mains (action Bonus) ; arme sacrée : Conduit divin (avec l’action Attaque)
          mains <adversaire> : attaque à mains nues (action Bonus) ; déluge <adversaire> [renversement|bourrade|hésitation]
          patience [credo], vent [credo] : Patience défensive, Porté par le vent ; étourdir : Frappe étourdissante
          innée : Sorcellerie innée ; convertir N / emplacement N : Réserve arcanique ; souffle : Souffle du dragon
          sort <nom> … accéléré|renforcé|intensifié|chercheur|ample|jumeau|étendu|transmuté|subtil|prévenant : Métamagie
          sort châtiment divin [niveau N] : prépare le châtiment, lancé au prochain coup au corps à corps qui touche
          charge [N|foudre|tonnerre|deux] : l’arme magique en main dépense ses charges (ou sa propriété du jour) au prochain coup qui touche
          lutte <adversaire> : à la place d’une attaque, JS de Force ou Dextérité ou Agrippé (main libre) ; lâcher
          bousculade <adversaire> [repousser] : à la place d’une attaque, À terre (ou repoussé hors d’allonge)
          soutien <adversaire> (aide <adversaire>) : action, Avantage à la prochaine attaque d’un allié contre lui
          réveiller [allié] : action, tire du Sommeil un membre du groupe à 1,50 m
          extraire [allié] : action, Force (Athlétisme) DD 12 pour tirer un membre du groupe hors d’un cube gélatineux (3d6 d’acide)
          cacher [bonus] : action Furtivité (Discrétion DD 15), hors de vue : Ténèbres ou Abri supérieur sans adversaire au contact
          influence <adversaire> [intimidation|persuasion|tromperie|représentation|dressage] : action, l’adversaire se rend
          assommer [non] : vos attaques au corps à corps assomment au lieu de tuer (gratuit)
          évasion : action, Athlétisme ou Acrobaties contre le DD d’évasion pour ne plus être Agrippé
          monter [allié] : en selle sur un allié plus grand au contact (moitié de la Vitesse) ; descendre ; monture pointe|désengagement|esquive : l’action de la monture
          intention [adversaire] [attaque] : action, une attaque tenue prête (Réaction) contre qui s’approche ou attaque
          intention sort <nom> <adversaire> [niveau N] : action, le sort lancé est retenu (Concentration) et libéré par la Réaction
          étude <adversaire> : action, test d’Intelligence pour se rappeler ce qu’on sait de la créature
          observation : action, Sagesse (Perception) pour trouver les adversaires cachés
          fin (f) : fin du tour ; auto : jouer ce tour automatiquement
        """,
        """
        Combat commands (# = number in the lists):
          attack <enemy> [weapon]         (a)  Attack action; weapon: the best one in hand by default
          attack <enemy> draw <weapon>         draw a weapon put away while attacking (free hand)
          draw <weapon>, stow <weapon>         a manipulation (1 per turn + 1 per attack), else the Utilize action
          doff shield                          Utilize action
          drop <torch>                         free: set down on the ground, it still lights
          pick up <torch>                      a manipulation (like drawing)
          hood                                 Bonus Action: lower or raise the lantern's hood
          bonus <enemy> [weapon]          (b)  extra attack with another Light weapon
          approach <enemy>                (ap) move one step closer (melee ← near ← far)
          retreat                         (r)  move one step away from everyone; escape when all are far
          flee                                 Dash and run away from everyone (ends the turn); not after an attack
          cast <name> [enemy] [level N]        cast a spell (e.g. cast fire bolt 2, cast cure wounds level 2; "scroll": read from a spell scroll)
          drink <potion>, coat                 Bonus Action: Potion of Healing, Antitoxin; Basic Poison on the weapon
          … <companion>                        heal a companion: cast cure wounds Mira, use potion Mira, lay on hands Mira
          throw <item> <enemy>                 in place of one attack: acid, alchemist’s fire, holy water, oil (free hand)
          use <item> [enemy|cone]              magic item: pipes of haunting, gem of brightness 2, gem cone, dust of sneezing, pipes of the sewers 2 (charges)
          on a map: move <square> (move e5), cast fireball <square> (any area: spell, breath, item), cast misty step <square>; delegate [name] to their tactics, command [name]
          fly <feet>, land: go up or down, for as much movement (needs a Fly Speed)
          open <square>, close <square>: a door of the map (free interaction, else the action); force <square>: break it down (action, DC 15 Strength (Athletics))
          dash (p), disengage (d), dodge (e), second wind (s), action surge
          dash bonus, disengage bonus: as a Bonus Action (Cunning Action)
          spark <enemy> | spark heal, turn undead: Channel Divinity (Divine Spark, Turn Undead)
          weapon <enemy>: the Spiritual Weapon attacks again (Bonus Action)
          touch <enemy>: Vampiric Touch attacks again (Magic action)
          preserve life: Channel Divinity (Preserve Life); aim: Steady Aim (Bonus Action)
          strike trip | strike withdraw: Cunning Strike with this turn’s next Sneak Attack
          rage: enter a Rage (Bonus Action); extend: extend the Rage without attacking; reckless: before the first attack
          lay on hands [HP]: Lay On Hands (Bonus Action); sacred weapon: Channel Divinity (with the Attack action)
          unarmed <enemy>: Unarmed Strike (Bonus Action); flurry <enemy> [topple|push|addle]
          patient [focus], step [focus]: Patient Defense, Step of the Wind; stun: Stunning Strike
          innate: Innate Sorcery; convert N / slot N: Font of Magic; breath: Dragon’s Breath
          cast <name> … quickened|empowered|heightened|seeking|distant|twinned|extended|transmuted|subtle|careful: Metamagic
          cast divine smite [level N]: readies the smite, cast on the next melee hit
          cast wish <name> [enemy]: Wish duplicates another spell of level 8 or lower (free, no stress); plain "cast wish": narrated, with its stress
          charge [N|lightning|thunder|both]: the magic weapon in hand spends charges (or its daily property) on the next hit
          grapple <enemy>: in place of one attack, Strength or Dexterity save or Grappled (free hand); release
          shove <enemy> [push]: in place of one attack, Prone (or pushed out of reach)
          help <enemy>: action, an ally’s next attack against it has Advantage
          wake [ally]: action, shakes a member of the party within 5 feet out of Sleep
          pull [ally]: action, DC 12 Strength (Athletics) to pull a member of the party out of a gelatinous cube (3d6 Acid)
          mount [ally]: ride a larger ally within reach (half your Speed); dismount; steed dash|disengage|dodge: the mount’s action
          hide [bonus]: Hide action (DC 15 Stealth), out of sight: Darkness or Three-Quarters Cover with no enemy in melee
          influence <enemy> [intimidation|persuasion|deception|performance|animal handling]: action, the enemy surrenders
          knock out [off]: your melee attacks knock out instead of killing (free)
          escape: action, Athletics or Acrobatics against the escape DC to end the Grappled condition
          ready [enemy] [attack]: action, an attack held ready (Reaction) against whoever comes close or attacks
          ready cast <name> <enemy> [level N]: action, the spell cast is held (Concentration) and released by the Reaction
          study <enemy>: action, Intelligence check to recall what is known of the creature
          search: action, Wisdom (Perception) to find hidden enemies
          end (f): end the turn; auto: play this turn automatically
        """);

    /// <summary>A skill an Influence check may use, named in either language ("intimidation", "tromperie", "animal handling"…).</summary>
    private static bool TryInfluenceSkill(string word, out Abilities.Skill skill)
    {
        skill = default;
        var key = RulesText.Normalize(word);
        foreach (var candidate in Fight.InfluenceSkills)
            if (RulesText.Normalize(RulesText.Name(candidate).French) == key || RulesText.Normalize(RulesText.Name(candidate).English) == key
                || (candidate == Abilities.Skill.AnimalHandling && key is "dressage" or "animal" or "animals"))
            {
                skill = candidate;
                return true;
            }
        return false;
    }

    /// <summary>"acide 2" → ("acide", "2"): the item's words, then the enemy's number if the last word is one.</summary>
    private static (string Item, string? Enemy) ItemAndEnemy(string[] rest) =>
        rest.Length > 1 && int.TryParse(rest[^1], out _) ? (string.Join(' ', rest[..^1]), rest[^1]) : (string.Join(' ', rest), null);

    /// <summary>
    /// "soins Mira" → (["soins"], Mira): the last word(s) naming a character of the party (a companion, or the character
    /// themselves), with the words before; no ally named → (all the words, null).
    /// </summary>
    private static (string[] Words, Combatant? Ally) TrailingAlly(Fight fight, string[] rest)
    {
        if (fight.Companions.Count == 0)
            return (rest, null);
        for (int take = Math.Min(3, rest.Length - 1); take >= 1; take--)
        {
            var key = RulesText.Normalize(string.Join(' ', rest[^take..]));
            if (fight.Party.FirstOrDefault(p => RulesText.Normalize(p.Name[Language.French]) == key
                    || RulesText.Normalize(p.Name[Language.French].Split(' ')[0]) == key) is { } ally)
                return (rest[..^take], ally);
        }
        return (rest, null);
    }

    /// <summary>The member of the party's side caught in an Ooze Cube named by <paramref name="text"/> (id or name), or the only one.</summary>
    private static Combatant Caught(Fight fight, string text)
    {
        var caught = fight.PartySide.Where(p => p.GrappledBy is not null && !p.Dead && p != fight.Current).ToList();
        if (text.Length == 0)
            return fight.PullableOut.Count == 1 ? fight.PullableOut[0] : caught.Count == 1 ? caught[0]
                : throw new LocalizedException("Précisez qui extraire.", "Specify whom to pull out.");
        var key = RulesText.Normalize(text);
        return caught.FirstOrDefault(p => p.Id == text || RulesText.Normalize(p.Name.French) == key || RulesText.Normalize(p.Name.English) == key)
            ?? caught.FirstOrDefault(p => RulesText.Normalize(p.Name.French).Contains(key, StringComparison.Ordinal) || RulesText.Normalize(p.Name.English).Contains(key, StringComparison.Ordinal))
            ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Personne de pris ne s’appelle « {text} ».", $"Nobody caught is called \"{text}\".")));
    }

    /// <summary>The sleeping member of the party's side named by <paramref name="text"/> (id or name), or the only one within reach.</summary>
    private static Combatant Sleeper(Fight fight, string text)
    {
        var sleepers = fight.Party.Concat(fight.Allies).Where(p => (p.SleepStage > 0 || p.PoisonSleep is not null) && !p.Dead).ToList();
        if (text.Length == 0)
            return fight.Wakeable.Count == 1 ? fight.Wakeable[0] : sleepers.Count == 1 ? sleepers[0]
                : throw new LocalizedException("Précisez qui réveiller.", "Specify whom to wake.");
        var key = RulesText.Normalize(text);
        return sleepers.FirstOrDefault(p => p.Id == text || RulesText.Normalize(p.Name.French) == key || RulesText.Normalize(p.Name.English) == key)
            ?? sleepers.FirstOrDefault(p => RulesText.Normalize(p.Name.French).Contains(key, StringComparison.Ordinal))
            ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Personne d’endormi ne s’appelle « {text} ».", $"Nobody asleep is called \"{text}\".")));
    }

    /// <summary>The ally named by <paramref name="text"/> (its id, its name or a part of it); the only one when empty.</summary>
    private static Combatant Ally(Fight fight, string text)
    {
        var allies = fight.Allies.Where(a => !a.Dead).ToList();
        if (text.Length == 0)
            return allies.Count == 1 ? allies[0] : throw new LocalizedException("Précisez la monture.", "Specify the mount.");
        var key = RulesText.Normalize(text);
        return allies.FirstOrDefault(a => a.Id == text || RulesText.Normalize(a.Name.French) == key || RulesText.Normalize(a.Name.English) == key)
            ?? allies.FirstOrDefault(a => RulesText.Normalize(a.Name.French).Contains(key, StringComparison.Ordinal) || RulesText.Normalize(a.Name.English).Contains(key, StringComparison.Ordinal))
            ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Pas d’allié « {text} ».", $"No ally \"{text}\".")));
    }

    private static Combatant Target(Fight fight, string? text)
    {
        var living = fight.Enemies.Where(e => !e.Dead && !Fight.Absent(e)).ToList();
        if (text is null)
            return living.Count == 1 ? living[0] : throw new LocalizedException("Précisez l’adversaire (numéro).", "Specify the enemy (number).");
        if (int.TryParse(text, out var number) && number >= 1 && number <= fight.Enemies.Count)
            return fight.Enemies[number - 1];
        var key = RulesText.Normalize(text);
        return fight.Enemies.FirstOrDefault(e => !e.Dead && (e.Id == text || RulesText.Normalize(e.Name.French) == key || RulesText.Normalize(e.Name.English) == key))
            // A possessed member of the party (the ghost's Possession) may be struck too.
            ?? fight.PartySide.FirstOrDefault(p => p.PossessedBy is not null && (p.Id == text || RulesText.Normalize(p.Name.French) == key || RulesText.Normalize(p.Name.English) == key))
            ?? throw new LocalizedException($"Adversaire inconnu : « {text} ».", $"Unknown enemy: \"{text}\".");
    }

    /// <summary>
    /// The attack named by <paramref name="text"/> (number in the list, id or name) or the best one against the target,
    /// among the weapons in hand, else (not for the Light extra attack) among the weapons that can be drawn with the attack.
    /// </summary>
    private static (AttackOption Option, bool Draw) Weapon(Fight fight, string? text, Combatant target, bool extra, bool drawOnly = false)
    {
        var pc = fight.Active;
        IReadOnlyList<AttackOption> options = drawOnly ? [] : fight.AttacksOf(pc);
        IReadOnlyList<AttackOption> drawable = extra ? [] : fight.DrawableAttacksOf(pc);
        if (text is not null)
        {
            if (!drawOnly && int.TryParse(text, out var number) && number >= 1 && number <= options.Count)
                return (options[number - 1], false);
            var key = RulesText.Normalize(text);
            bool Matches(AttackOption o) => o.Id == text
                || RulesText.Normalize(o.Name.French).StartsWith(key, StringComparison.Ordinal)
                || RulesText.Normalize(o.Name.English).StartsWith(key, StringComparison.Ordinal);
            if (options.FirstOrDefault(Matches) is { } held)
                return (held, false);
            if ((drawable.FirstOrDefault(o => o.ItemId == text) ?? drawable.FirstOrDefault(Matches)) is { } drawn)
                return (drawn, true);
            throw new LocalizedException($"Arme inconnue : « {text} ».", $"Unknown weapon: \"{text}\".");
        }
        var usable = options.Where(o => fight.CheckAttack(pc, o, target) is null && (!extra || fight.CanLightExtraAttack(pc, o) is null)).ToList();
        if (usable.Count == 0 && drawable.Where(o => fight.CheckAttack(pc, o, target) is null).ToList() is { Count: > 0 } toDraw)
            return (toDraw.MaxBy(o => fight.ExpectedDamage(pc, o, target, fight.Distance(pc, target)))!, true);
        if (usable.Count == 0)
        {
            if (extra && options.Select(o => fight.CanLightExtraAttack(pc, o)).FirstOrDefault(r => r is not null) is { } reason)
                throw new LocalizedException(reason);
            throw new LocalizedException((options.Count > 0 ? fight.CheckAttack(pc, options[0], target) : null)
                ?? new LocalizedText("Aucune arme utilisable.", "No usable weapon."));
        }
        return (usable.MaxBy(o => fight.ExpectedDamage(pc, o, target, fight.Distance(pc, target)))!, false);
    }
}
