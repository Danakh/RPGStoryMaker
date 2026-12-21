using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game;

// One-shot checks of a GM answer (the engine's nets), and what counts as a repeated reward.
public sealed partial class GameEngine
{
    /// <summary>A GM answer under check: the answer, the player input it answers (null: none, or a narration-only call).</summary>
    private sealed record AnswerContext(GmResponse Answer, string? PlayerInput, bool NarrationOnly);

    /// <summary>
    /// A net: a deterministic check of an otherwise valid GM answer, which sends it back once with what it found (the GM may
    /// keep its answer). <paramref name="Net"/> is its name in <see cref="GmAnswerRejected.Nets"/>, counted by the reports.
    /// </summary>
    /// <param name="Check">The message for the GM (in the game's language), or null when the answer passes.</param>
    private sealed record AnswerCheck(string Net, Func<AnswerContext, string?> Check);

    private IReadOnlyList<AnswerCheck>? _firstAnswerChecks;

    /// <summary>
    /// The nets applied to the first answer of a GM call, in order: the first one that finds something sends the answer
    /// back, the others are not asked. A new net is added here.
    /// </summary>
    private IReadOnlyList<AnswerCheck> FirstAnswerChecks => _firstAnswerChecks ??=
    [
        // Stray letters of another script in the narration (Chinese tokens of a small model).
        new(GmAnswerRejected.ForeignScript, c => ScriptCheck.Check(c.Answer.Narration, Language)),
        // A roll the model made up ("🎲 Wisdom against DC 10: success"): only the engine rolls.
        new(GmAnswerRejected.InventedRoll, c => c.NarrationOnly ? null : InventedRoll(c.Answer)),
        // Before missedIntent: a night paid by hand is bought (buy_service brings the rest), not only completed with a rest.
        new(GmAnswerRejected.HandPurchase, c => c.NarrationOnly ? null : HandPurchase(c.Answer)),
        // A part of the player's input the rule system sees forgotten (a spell named, a rest announced…); what a service
        // bought in the answer gives (the inn's night) counts as done.
        new(GmAnswerRejected.MissedIntent, c => c.PlayerInput is null ? null
            : PartyRules.MissedIntent(c.PlayerInput, WithServiceEffects(DecidedActions(c.Answer)).Actions, c.Answer.Remaining ?? [])?[Language]),
        new(GmAnswerRejected.RepeatedReward, c => c.NarrationOnly ? null : RepeatsPlannedReward(c.Answer)),
        new(GmAnswerRejected.RepeatedReward, c => c.NarrationOnly ? null : RepeatsHirePrice(c.Answer)),
        new(GmAnswerRejected.RepeatedFight, c =>
        {
            // A fight lost here resumes against its survivors: not a repetition.
            bool lostHere = Session.LostEncounter is { } lost && lost.Chapter == Session.Story.CurrentChapter.Number && lost.Scene == Scene.Number;
            return c.NarrationOnly || Adventure is null || lostHere ? null
                : AdventureActions.RepeatedFight(c.Answer, Adventure, Session.Adventure!, _rules, _actions, Language)?[Language];
        }),
        // The foes of an exit scene's planned fight, fought by hand before going there.
        new(GmAnswerRejected.FightAhead, c => c.NarrationOnly || Adventure is null ? null
            : AdventureActions.FightAhead(c.Answer, Adventure, Session.Adventure!, _rules, _actions, Language, Session.World)?[Language]),
        new(GmAnswerRejected.PeacefulNearFoe, c => c.NarrationOnly || c.PlayerInput is null ? null : PeacefulNearFoe(c.Answer)),
        new(GmAnswerRejected.RecruitFollow, c => c.NarrationOnly ? null : RecruitFollowing(c.Answer)),
        new(GmAnswerRejected.Continuity, c => c.NarrationOnly ? null : ItemAlreadyHeld(c.Answer)),
        new(GmAnswerRejected.Continuity, c => c.PlayerInput is null ? null
            : ContinuityChecks.Missed(c.PlayerInput, c.Answer, DerivedActions(c.Answer), Session.World, PartyCarriedItems, Leaves(c.Answer))?[Language]),
        // A planned check the player attempts, narrated without its roll (medium quality: one more call when it fires).
        new(GmAnswerRejected.SkippedCheck, c => _options.Quality < GmQuality.Medium || c.NarrationOnly || c.PlayerInput is null || Adventure is null
            || DerivedActions(c.Answer).Any(a => _plannedTypes.Contains(a.Type))
            || c.Answer.Roll is { } roll && !World.WorldState.SameName(roll, AdventureActions.NoCheck[Language]) || Leaves(c.Answer)
                ? null
                : AdventureActions.SkippedCheck(Adventure, Session.Adventure!, c.Answer, Announced(c.Answer))?[Language]),
        new(GmAnswerRejected.MissedSceneChange, c => c.NarrationOnly || Adventure is null || CanGenerateScene && AdventureActions.IsOffScript(c.Answer.Scene)
            || DerivedActions(c.Answer).Any(a => _plannedTypes.Contains(a.Type))
            // A scene change asked along with the rolls happens once their result is narrated (PendingScene).
            || Session.Adventure!.PendingScene is not null || _pendingScene is not null
                ? null
                : AdventureActions.MissedSceneChange(Adventure, Session.Adventure!, c.Answer, Announced(c.Answer), motion: Medium)?[Language]),
        // An NPC of an exit scene played on the spot without changing scene (medium quality: one more call when it fires).
        new(GmAnswerRejected.ElsewhereNpc, c => !Medium || c.NarrationOnly || Adventure is null || CanGenerateScene && AdventureActions.IsOffScript(c.Answer.Scene)
            || DerivedActions(c.Answer).Any(a => _plannedTypes.Contains(a.Type))
            || Session.Adventure!.PendingScene is not null || _pendingScene is not null
                ? null
                : AdventureActions.ElsewhereNpc(Adventure, Session.Adventure!, c.Answer, Session.World, Language)?[Language]),
    ];

    /// <summary>
    /// An NPC waiting to join as a companion (<see cref="Npc.RecruitClass"/>) made to follow with npc_follow, without
    /// recruit_companion: they would go along as a follower, without a sheet, and the party would stay short (Qwen4 at the
    /// Leaning Willow Inn, 2026-12-10). A net: they may only show the way for a while.
    /// </summary>
    private string? RecruitFollowing(GmResponse answer)
    {
        var actions = DecidedActions(answer);
        if (_rules.RecruitClasses(Language).Count == 0 || actions.Any(a => a.Type == RecruitCompanionAction))
            return null;
        var recruits = actions.Where(WorldActions.Joins)
            .Select(a => a.GetText("name") is { } name ? Session.World.FindNpc(name) : null)
            .OfType<Npc>().Where(n => n.RecruitClass is not null && !n.Companion && n.Status == NpcStatus.Alive)
            .DistinctBy(n => n.Id).ToList();
        if (recruits.Count == 0)
            return null;
        var names = string.Join(", ", recruits.Select(n => $"{n.Name} ({n.RecruitClass})"));
        return Language.Pick(
            $"npc_follow fait seulement suivre {names}, sans fiche : c'est une recrue qui attend de rejoindre le groupe comme compagnon. S'il accepte de se joindre au groupe, remplace npc_follow par recruit_companion (le moteur lui crée sa fiche) ; s'il ne fait que vous accompagner un moment, renvoie ta réponse telle quelle.",
            $"npc_follow only makes {names} follow, without a sheet: they are a recruit waiting to join the party as a companion. If they agree to join the party, replace npc_follow with recruit_companion (the engine creates their sheet); if they only go along for a while, send your answer again unchanged.");
    }

    /// <summary>
    /// A peaceful action (<see cref="GmActionDefinition.Peaceful"/>: a rest) in an answer that starts no fight, while a foe may
    /// be here: a hostile NPC with a creature to fight (an attitude alone is social: a bailiff cross with the character does
    /// not stop a rest at the inn) alive at the current place and not with the party, or a planned fight of the current
    /// adventure scene not fought yet. Small models granted a Short Rest with the scene's wolf 30 feet away. A net, not a
    /// refusal: the foe may be bound, asleep or not come yet. Not the survivors of a lost fight: they mostly leave the fallen
    /// party, as the GM decides.
    /// </summary>
    private string? PeacefulNearFoe(GmResponse answer)
    {
        var actions = DecidedActions(answer);
        var peaceful = actions.Where(a => _actions.Any(d => d.Type == a.Type && d.Peaceful)).Select(a => a.Type).Distinct().ToList();
        // A planned roll or fight in the same answer: the danger is being dealt with, the rest waits for its result.
        if (peaceful.Count == 0 || actions.Any(a => _plannedTypes.Contains(a.Type)))
            return null;
        var world = Session.World;
        var foes = world.Npcs
            .Where(n => n.Status == NpcStatus.Alive && n.Attitude == NpcAttitude.Hostile && n.Creature is not null && !n.Following
                && n.LocationId is { } at && at == world.CurrentLocationId)
            .Select(n => n.Name).ToList();
        if (Adventure is not null && AdventureActions.FightChoices(Adventure, Session.Adventure!, _rules, Language, world) is { } fights)
            foes.AddRange(fights.Skip(1).Select(f => Language.Pick($"le combat prévu « {f} »", $"the planned fight \"{f}\"")));
        if (foes.Count == 0)
            return null;
        return Language.Pick(
            $"{string.Join(", ", peaceful)} ne se fait qu'au calme, or une menace peut être ici : {string.Join(", ", foes)}. Si elle est là, raconte ce qui empêche ou interrompt ce moment de calme (sans cette action), ou fais d'abord partir la menace. Si elle n'est pas là ou vraiment neutralisée (ligotée, endormie, enfuie), renvoie ta réponse telle quelle.",
            $"{string.Join(", ", peaceful)} only happens in peace, yet a threat may be here: {string.Join(", ", foes)}. If it is there, narrate what prevents or interrupts this quiet moment (without that action), or deal with the threat first. If it is not there or truly neutralized (bound, asleep, fled), send your answer again unchanged.");
    }

    /// <summary>
    /// During an adventure, a rule-system action with a reason (a reward: "+300 XP, captives freed") already applied in this
    /// adventure: small models grant it again when the story moves on, often reworded and with another amount ("Calice replacé
    /// sur l'autel" then "Le calice a été replacé sur l'autel, apaisant les morts"). Same action, or same type with a reason
    /// sharing most of its words (<see cref="SameReason"/>). Returns the error for the GM.
    /// </summary>
    private string? RepeatedReward(GmAction action)
    {
        if (Adventure is null || WorldActions.Types.Contains(action.Type) || action.GetText("reason") is not { } reason)
            return null;
        int from = Session.Log.FindLastIndex(e => e is AdventureStarted) + 1;
        var same = SameAction(action);
        var earlier = Session.Log.Skip(from).OfType<ActionApplied>().Select(a => a.Action)
            .FirstOrDefault(done => done is not null && (SameAction(done) == same
                || done.Type == action.Type && done.GetText("reason") is { } doneReason && SameReason(doneReason, reason)));
        if (earlier is null)
            return null;
        var before = earlier.GetText("reason") is { } text && TextKeys.Normalize(text) != TextKeys.Normalize(reason)
            ? Language.Pick($" (« {text} »)", $" (\"{text}\")") : "";
        return Language.Pick($"{action.Type} « {reason} » a déjà été appliqué dans cette aventure{before} : retire cette action.",
            $"{action.Type} \"{reason}\" was already applied in this adventure{before}: remove this action.");
    }

    /// <summary>
    /// Two reasons for the same reward: at least two significant words in common (compared by their first five letters, so that
    /// "replacé"/"replace", "apaisés"/"apaisant" match), making up two thirds of the shorter reason's words.
    /// </summary>
    public static bool SameReason(string a, string b)
    {
        var first = ReasonStems(a);
        var second = ReasonStems(b);
        int common = first.Intersect(second).Count();
        return common >= 2 && common * 3 >= Math.Min(first.Count, second.Count) * 2;
    }

    /// <summary>
    /// Two suggestions for the same thing: the significant words of one are all among the other's ("examiner la fronde" and
    /// "examiner la fronde de Tobie", given side by side by a small model).
    /// </summary>
    public static bool SameSuggestion(string a, string b)
    {
        if (TextKeys.Normalize(a) == TextKeys.Normalize(b))
            return true;
        var first = ReasonStems(a);
        var second = ReasonStems(b);
        return first.Count > 0 && second.Count > 0 && (first.IsSubsetOf(second) || second.IsSubsetOf(first));
    }

    private static readonly HashSet<string> ReasonCommonWords = new(StringComparer.Ordinal)
    {
        "les", "des", "une", "aux", "est", "ete", "ont", "qui", "que", "par", "sur", "son", "ses", "the", "and", "was", "has", "for", "its", "out",
        "dans", "avec", "pour", "sans", "vers", "chez", "sous", "sont", "etait", "etre", "avoir", "leur", "leurs", "cette", "personnage",
        "from", "with", "that", "this", "into", "have", "been", "were", "their", "character", "without",
    };

    private static HashSet<string> ReasonStems(string text) =>
        Regex.Split(text, @"[^\p{L}\p{N}]+").Select(TextKeys.Normalize)
            .Where(w => w.Length >= 3 && !ReasonCommonWords.Contains(w))
            .Select(w => w.Length > 5 ? w[..5] : w).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// An action the GM may not emit itself (<see cref="GmActionDefinition.PlannedOnly"/>, e.g. XP) while an adventure with planned
    /// rewards is being played: it only comes from those rewards and from the engine.
    /// </summary>
    private bool PlannedOnly(string type) =>
        // In the town of an open world nothing is earned: XP come from the adventures.
        InTown && _actions.Any(a => a.Type == type && a.PlannedOnly) ||
        Adventure is not null && Session.Adventure is { } progress && (!progress.Completed || _concluding)
        && _actions.Any(a => a.Type == type && a.PlannedOnly) && Adventure.Scenes.Any(s => s.PlannedRewards.Count > 0);

    /// <summary>
    /// One-shot net: the answer leaves the current adventure scene for another while some of its planned rewards were neither
    /// given nor lost. The GM names those the character earned, or sends its answer back unchanged: they are then forgone.
    /// Not with planned rolls or fights. The answer that concludes the adventure (<see cref="_concluding"/>) is asked the same
    /// about the final scene's rewards: although the engine lists them, Qwen4 35B A3B left "Quest completed, reward from the
    /// watch and the townsfolk" out of 3 conclusions out of 10, twice paying a smaller sum itself instead.
    /// </summary>
    private string? MissedRewards(GmResponse response)
    {
        if (Adventure is null || Session.Adventure is not { } progress || progress.Completed && !_concluding
            || DerivedActions(response).Any(a => _plannedTypes.Contains(a.Type)))
            return null;
        var next = _concluding ? null : AdventureActions.Resolve(response.Scene, Adventure, progress).Next;
        if (next is null && !_concluding)
            return null;
        var left = AdventureActions.AvailableRewards(Adventure, progress)
            .Where(r => response.Rewards?.Any(named => Adventures.Adventure.SameLabel(r.Reward.Label, named)) != true)
            .Select(r => r.Reward.Label[Language]).ToList();
        if (left.Count == 0)
            return null;
        var current = Adventure.FindScene(progress.SceneId)!;
        var scene = current.Title[Language];
        var labels = string.Join(", ", left.Select(l => Language.Pick($"« {l} »", $"\"{l}\"")));
        var won = WonFights(current, progress);
        if (next is null)
            return Language.Pick(
                $"l'aventure se conclut sans ces récompenses prévues : {labels}. Si le personnage a atteint leur objectif, mets-les dans « rewards » (le moteur les paie : retire tout paiement de ta part pour la même chose) ; sinon renvoie ta réponse telle quelle : elles seront perdues.",
                $"the adventure concludes without these planned rewards: {labels}. If the character reached their objective, put them in \"rewards\" (the engine pays them: remove any payment of yours for the same thing); otherwise send your answer back unchanged: they will be forgone.") + won;
        return Language.Pick(
            $"ta réponse quitte la scène « {scene} » pour « {next.Title[Language]} » sans attribuer ces récompenses prévues : {labels}. Si le personnage a atteint leur objectif dans cette scène, mets-les dans « rewards » ; sinon renvoie ta réponse telle quelle : elles seront perdues.",
            $"your answer leaves the scene \"{scene}\" for \"{next.Title[Language]}\" without granting these planned rewards: {labels}. If the character reached their objective in this scene, put them in \"rewards\"; otherwise send your answer back unchanged: they will be forgone.") + won;
    }

    /// <summary>
    /// For <see cref="MissedRewards"/>: the planned fights of <paramref name="scene"/> the party won (fought, and not lost in
    /// this story scene), as a sentence. Qwen4 35B A3B forwent "Pell saved" after killing the bandits who held Pell: a won
    /// fight can reach a reward's objective (defeating the foes, freeing their captive). Empty when there is none.
    /// </summary>
    private string WonFights(AdventureScene scene, AdventureProgress progress)
    {
        bool lostHere = Session.LostEncounter is { } lost && lost.Chapter == Session.Story.CurrentChapter.Number && lost.Scene == Scene.Number;
        var won = lostHere ? [] : scene.Encounters.Where((e, i) => progress.Used.Contains(AdventureProgress.FightKey(scene.Id, i)))
            .Select(e => Language.Pick($"« {e.Label[Language]} »", $"\"{e.Label[Language]}\"")).ToList();
        return won.Count == 0 ? ""
            : Language.Pick($" Le combat prévu {string.Join(", ", won)} a été gagné dans cette scène : une récompense dont l'objectif est de vaincre ces adversaires ou de délivrer qui ils retenaient est atteinte.",
                $" The planned fight {string.Join(", ", won)} was won in this scene: a reward whose objective is to defeat those foes or free whoever they held is reached.");
    }

    /// <summary>
    /// One-shot net: a rule-system action of the answer (money…) with the same type and amounts as an action of a planned reward
    /// already given in this adventure — small models pay again what the engine paid ("Bertha pays the promised 25 GP") —, or
    /// still to come (the current scene's, or a later scene's: a promise paid as soon as it is made). The GM removes it, or sends
    /// its answer back when it is another payment.
    /// </summary>
    private string? RepeatsPlannedReward(GmResponse response)
    {
        if (Adventure is null || Session.Adventure is not { } progress)
            return null;
        var given = AdventureActions.GivenRewards(Adventure, progress).ToList();
        var upcoming = AdventureActions.UpcomingRewards(Adventure, progress).ToList();
        foreach (var action in response.Actions.Where(a => !WorldActions.Types.Contains(a.Type)))
        {
            var amounts = Amounts(action.Arguments);
            if (amounts.Count == 0)
                continue;
            bool Matches(AdventureReward r) => r.Grants.Any(g => g.TryGetProperty("type", out var type) && type.GetString() == action.Type
                && Amounts(g) is var planned && planned.Count == amounts.Count && planned.All(amounts.Contains));
            if (given.FirstOrDefault(Matches) is { } reward)
                return Language.Pick(
                    $"{action.Type} répète la récompense prévue « {reward.Label[Language]} », déjà donnée par le moteur ({AdventureActions.DescribeGrants(reward)}) : retire cette action. S'il s'agit d'un autre gain, renvoie ta réponse telle quelle.",
                    $"{action.Type} repeats the planned reward \"{reward.Label[Language]}\", already granted by the engine ({AdventureActions.DescribeGrants(reward)}): remove this action. If it is another gain, send your answer back unchanged.");
            // Paying in advance a reward still to come (a promise paid at once): the engine would give it again later. Not a
            // payment the current scene's text plans with the same action and amounts ("Ysolde can advance 15 GP to buy the
            // chalice back (give_money)", while the final reward also pays 15 GP): Qwen4 35B A3B removed that advance 9 times
            // out of 14 when asked.
            if (!PlannedHere(action.Type, amounts) && upcoming.FirstOrDefault(r => Matches(r.Reward)) is ({ } coming, var scene))
                return scene.Id == progress.SceneId
                    ? Language.Pick(
                        $"{action.Type} paie toi-même la récompense prévue « {coming.Label[Language]} » ({AdventureActions.DescribeGrants(coming)}) : si son objectif est atteint, nomme-la dans « rewards » à la place (le moteur la donne) et retire cette action. S'il s'agit d'un autre gain, renvoie ta réponse telle quelle.",
                        $"{action.Type} pays the planned reward \"{coming.Label[Language]}\" yourself ({AdventureActions.DescribeGrants(coming)}): if its objective is reached, name it in \"rewards\" instead (the engine grants it) and remove this action. If it is another gain, send your answer back unchanged.")
                    : Language.Pick(
                    $"{action.Type} paie d'avance la récompense prévue « {coming.Label[Language]} » (scène « {scene.Title[Language]} », {AdventureActions.DescribeGrants(coming)}) : le moteur la donne quand son objectif est atteint, par le champ « rewards » de cette scène. Ne la paie pas toi-même : retire cette action. S'il s'agit d'un autre gain, renvoie ta réponse telle quelle.",
                    $"{action.Type} pays in advance the planned reward \"{coming.Label[Language]}\" (scene \"{scene.Title[Language]}\", {AdventureActions.DescribeGrants(coming)}): the engine grants it once its objective is reached, through that scene's \"rewards\" field. Do not pay it yourself: remove this action. If it is another gain, send your answer back unchanged.");
        }
        return null;

        static List<(string, decimal)> Amounts(JsonElement arguments) => NumericArguments(arguments);

        bool PlannedHere(string type, List<(string, decimal)> amounts) =>
            Adventure.FindScene(progress.SceneId)?.Rewards is { } text && Languages.All.Any(l => text[l].Contains(type, StringComparison.Ordinal)
                && amounts.All(a => System.Text.RegularExpressions.Regex.IsMatch(text[l], $@"(?<![\d.,]){a.Item2.ToString(System.Globalization.CultureInfo.InvariantCulture)}(?![\d.,]\d|\d)")));
    }

    /// <summary>
    /// One-shot net: an action giving the character an item (<see cref="GmActionDefinition.GrantsItem"/>) that is a unique item of
    /// the content (adventure or world, quantity 1) the character already carries — e.g. a chalice stolen, then "bought" again.
    /// </summary>
    private string? ItemAlreadyHeld(GmResponse response)
    {
        var carried = PartyCarriedItems.Select(i => i[Language]).ToList();
        foreach (var action in response.Actions.Where(a => _actions.Any(d => d.Type == a.Type && d.GrantsItem)))
        {
            if (action.GetText("item") is not { } item)
                continue;
            if (!carried.Any(c => World.WorldState.SameName(c, item)))
                continue;
            // The content's item is still somewhere in the world (Pell's rope, which the engine takes from the place once given):
            // the one the character carries is another (a rope bought at the start).
            if (Session.World.Locations.Any(l => l.Items.Any(i => i.Id is not null && World.WorldState.SameName(i.Name, item))))
                continue;
            bool unique = Adventure?.Scenes.SelectMany(s => s.Items).Any(i => i.Quantity == 1 && World.WorldState.SameName(i.Name[Language], item)) == true
                || Session.Setting?.Resolve()?.Locations.SelectMany(l => l.Items).Any(i => i.Quantity == 1 && World.WorldState.SameName(i.Name[Language], item)) == true;
            // Qwen4 35B A3B gave the chalice the player handed to Ysolde (5 of its 20 send-backs of this kind): the reverse action is named.
            if (unique)
                return Language.Pick(
                    $"{action.Type} : le personnage a déjà « {item} », un objet unique de l'histoire : retire cette action (il ne l'obtient pas une seconde fois). {action.Type} donne un objet au personnage : s'il le remet ou le donne à quelqu'un, c'est l'inverse, l'action des règles qui lui retire un objet. S'il en reçoit vraiment un autre, renvoie ta réponse telle quelle.",
                    $"{action.Type}: the character already has \"{item}\", a unique item of the story: remove this action (they do not get it a second time). {action.Type} gives an item to the character: if they hand it over or give it to someone, it is the reverse, the rules' action that takes an item from them. If they really receive another one, send your answer back unchanged.");
        }
        return null;
    }

    /// <summary>An action's numeric arguments (amounts), by name: what the payment nets compare.</summary>
    private static List<(string, decimal)> NumericArguments(JsonElement arguments) => arguments.ValueKind != JsonValueKind.Object ? []
        : [.. arguments.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Number).Select(p => (p.Name, p.Value.GetDecimal()))];

    /// <summary>
    /// One-shot net (reported as <see cref="GmAnswerRejected.RepeatedReward"/>): a rule-system action paying again the price of a
    /// recruit who joined in this scene — the engine took it with recruit_companion (<see cref="World.Npc.RecruitCost"/>), and
    /// models narrate the coins handed over afterwards. Within the hire's own answer the payment is dropped instead
    /// (<see cref="HirePayments"/>).
    /// </summary>
    private string? RepeatsHirePrice(GmResponse response)
    {
        if (response.Actions.Any(a => a.Type == RecruitCompanionAction))
            return null;
        var hired = HiredThisScene().ToList();
        foreach (var action in response.Actions.Where(a => !WorldActions.Types.Contains(a.Type)))
            if (hired.FirstOrDefault(n => SamePayment(action, n.RecruitCost!)) is { } npc)
                return Language.Pick(
                    $"{action.Type} paie de nouveau l'embauche de {npc.Name} : le moteur a déjà pris son prix ({HirePrice(npc.RecruitCost!, Language)}) quand il a rejoint le groupe. Retire cette action. S'il s'agit d'un autre paiement, renvoie ta réponse telle quelle.",
                    $"{action.Type} pays {npc.Name}'s hire again: the engine already took their price ({HirePrice(npc.RecruitCost!, Language)}) when they joined the party. Remove this action. If it is another payment, send your answer back unchanged.");
        return null;
    }

    /// <summary>
    /// One-shot net (<see cref="GmAnswerRejected.InventedRoll"/>): the narration told a roll and its result (its dice lines, already
    /// taken out: <see cref="GmResponse.DiceWritten"/>) while the engine rolled nothing since the player's last input. After a real
    /// roll, the lines only repeat what the engine showed.
    /// </summary>
    private string? InventedRoll(GmResponse response) =>
        response.DiceWritten is not { } dice || !DiceLines.TellsARoll(dice)
            || Session.Log.AsEnumerable().Reverse().TakeWhile(e => e is not PlayerActed).Any(e => e is RollResolved)
            ? null
            : Language.Pick(
                $"ta narration annonce un jet que le moteur n'a pas lancé (« {dice.ReplaceLineEndings(" ")} ») : toi, tu ne lances jamais les dés. Si l'issue est incertaine, demande le jet par son action (« roll » : « {GmResponse.RollChoices(Language)[1]} ») et arrête ta narration avant le résultat ; sinon, raconte sans jet. N'écris aucune ligne de jet dans la narration : le moteur les affiche.",
                $"your narration tells a roll the engine did not make (\"{dice.ReplaceLineEndings(" ")}\"): you never roll dice. If the outcome is uncertain, ask for the roll with its action (\"roll\": \"{GmResponse.RollChoices(Language)[1]}\") and stop your narration before the result; otherwise, narrate without a roll. Write no dice line in the narration: the engine shows them.");

    /// <summary>An action's type and arguments, texts normalized: equal for the same action written twice.</summary>
    private static string SameAction(GmAction action) =>
        action.Type + ":" + (action.Arguments.ValueKind == JsonValueKind.Object
            ? string.Join("|", action.Arguments.EnumerateObject().Where(p => p.Name != GmAction.ActorParameter).OrderBy(p => p.Name, StringComparer.Ordinal)
                .Select(p => p.Name + "=" + (p.Value.ValueKind == JsonValueKind.String ? TextKeys.Normalize(p.Value.GetString()!) : p.Value.GetRawText())))
            : action.Arguments.GetRawText());
}
