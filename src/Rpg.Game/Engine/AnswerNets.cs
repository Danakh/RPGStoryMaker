using System.Text.Json;
using System.Text.RegularExpressions;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The nets: deterministic checks of an otherwise valid answer, which send it back once with what they found (the GM may keep
/// its answer), and what counts as a reward given twice.
/// </summary>
internal sealed class AnswerNets(GameEngine engine) : EnginePart(engine)
{
    /// <summary>
    /// A GM answer under check: the answer, the player input it answers (null: none, or a narration-only call) and what that
    /// input attempts, by kind (<see cref="IntentReader"/>; null: not known, the nets that look for it stay quiet).
    /// </summary>
    /// <param name="Refused">The actions the engine refused in the GM's earlier tries at this answer.</param>
    public sealed record AnswerContext(GmResponse Answer, string? PlayerInput, bool NarrationOnly, IReadOnlyList<GmIntent>? Intents = null, IReadOnlyList<GmAction>? Refused = null);

    /// <summary>
    /// A net: a deterministic check of an otherwise valid GM answer, which sends it back once with what it found (the GM may
    /// keep its answer). <paramref name="Net"/> is its name in <see cref="GmAnswerRejected.Nets"/>, counted by the reports.
    /// </summary>
    /// <param name="Check">The message for the GM (in the game's language), or null when the answer passes.</param>
    public sealed record AnswerCheck(string Net, Func<AnswerContext, string?> Check);

    private IReadOnlyList<AnswerCheck>? _firstAnswerChecks;

    /// <summary>
    /// The nets applied to the first answer of a GM call, in order: the first one that finds something sends the answer
    /// back, the others are not asked. A new net is added here.
    /// </summary>
    public IReadOnlyList<AnswerCheck> FirstAnswerChecks => _firstAnswerChecks ??=
    [
        // What the same message of the player already gave or took, given back or taken again after a roll.
        new(GmAnswerRejected.Continuity, c => c.PlayerInput is not null || c.NarrationOnly ? null : Undone(c.Answer)),
        new(GmAnswerRejected.Continuity, c => c.NarrationOnly ? null : TakenAndGiven(c.Answer)),
        new(GmAnswerRejected.Continuity, c => c.NarrationOnly || c.Intents is null ? null : MovedAgain(c.Answer, c.Intents)),
        // Stray letters of another script in the narration (Chinese tokens of a small model).
        new(GmAnswerRejected.ForeignScript, c => ScriptCheck.Check(c.Answer.Narration, Language)),
        // A roll the model made up ("🎲 Wisdom against DC 10: success"): only the engine rolls.
        new(GmAnswerRejected.InventedRoll, c => c.NarrationOnly ? null : InventedRoll(c.Answer)),
        // Before missedIntent: a night paid by hand is bought (buy_service brings the rest), not only completed with a rest.
        new(GmAnswerRejected.HandPurchase, c => c.NarrationOnly ? null : Trading.HandPurchase(c.Answer)),
        // A journey the player set out on from the map, told or forgotten without its action.
        new(GmAnswerRejected.MissedJourney, c => c.PlayerInput is null ? null : Journeys.Missed(c.Answer)),
        // A part of the player's input the rule system sees forgotten (a spell named, a rest announced…); what a service
        // bought in the answer gives (the inn's night) counts as done.
        new(GmAnswerRejected.MissedIntent, c => c.Intents is null ? null
            : PartyRules.MissedIntent(c.Intents, Trading.WithServiceEffects(Reader.DecidedActions(c.Answer)).Actions, c.Answer.Remaining ?? [], c.Refused)?[Language]),
        new(GmAnswerRejected.RepeatedReward, c => c.NarrationOnly ? null : RepeatsPlannedReward(c.Answer)),
        new(GmAnswerRejected.RepeatedReward, c => c.NarrationOnly ? null : RepeatsHirePrice(c.Answer)),
        new(GmAnswerRejected.RepeatedFight, c =>
        {
            // A fight lost here resumes against its survivors: not a repetition.
            bool lostHere = Session.LostEncounter is { } lost && lost.Chapter == Session.Story.CurrentChapter.Number && lost.Scene == Scene.Number;
            return c.NarrationOnly || Adventure is null || lostHere ? null
                : AdventureActions.RepeatedFight(c.Answer, Adventure, Session.Adventure!, Rules, Catalog.Actions, Language)?[Language];
        }),
        // The foes of an exit scene's planned fight, fought by hand before going there.
        new(GmAnswerRejected.FightAhead, c => c.NarrationOnly || Adventure is null ? null
            : AdventureActions.FightAhead(c.Answer, Adventure, Session.Adventure!, Rules, Catalog.Actions, Language, Session.World)?[Language]),
        new(GmAnswerRejected.PeacefulNearFoe, c => c.NarrationOnly || c.PlayerInput is null ? null : PeacefulNearFoe(c.Answer)),
        new(GmAnswerRejected.RecruitFollow, c => c.NarrationOnly ? null : RecruitFollowing(c.Answer)),
        new(GmAnswerRejected.PaidHire, c => c.NarrationOnly ? null : PaidHire(c.Answer)),
        new(GmAnswerRejected.Continuity, c => c.NarrationOnly ? null : ItemAlreadyHeld(c.Answer)),
        new(GmAnswerRejected.Continuity, c => c.NarrationOnly ? null : RepeatedGift(c.Answer)),
        new(GmAnswerRejected.QuestPaid, c => c.NarrationOnly ? null : QuestPaid(c.Answer)),
        new(GmAnswerRejected.Continuity, c => c.PlayerInput is null ? null
            : ContinuityChecks.Missed(c.Intents, c.Answer, Reader.DerivedActions(c.Answer), Session.World, PartyCarriedItems, Reader.Leaves(c.Answer))?[Language]),
        new(GmAnswerRejected.MissedSceneChange, c => c.NarrationOnly || Adventure is null || AdventureActions.IsGivenUp(c.Answer.Scene) || Detours.CanGenerateScene && AdventureActions.IsOffScript(c.Answer.Scene)
            || Reader.DerivedActions(c.Answer).Any(a => Director.PlannedTypes.Contains(a.Type))
            // A scene change asked along with the rolls happens once their result is narrated (PendingScene).
            || Session.Adventure!.PendingScene is not null || Rolls.PendingScene is not null
            // Held back from the journey asked from the map: the player's words name a place, the character stays.
            || Journeys.Asked is not null && c.Answer.HeldBack(Language)
                ? null
                : AdventureActions.MissedSceneChange(Adventure, Session.Adventure!, c.Answer, Reader.Announced(c.Answer), motion: Medium, Intents.OfLatestInput())?[Language]),
        // In an open world's town: a quest written in the journal, "scene" still in town. Taken, or only heard of?
        new(GmAnswerRejected.QuestNotTaken, c => c.NarrationOnly || c.PlayerInput is null ? null : Town.QuestNotTaken(c.Answer)),
        // In a free game: the same, then a quest the GM made up, whose story nobody wrote.
        new(GmAnswerRejected.QuestNotTaken, c => c.NarrationOnly ? null : Quests.NotTaken(c.Answer)),
        new(GmAnswerRejected.QuestUnwritten, c => c.NarrationOnly ? null : Quests.Unwritten(c.Answer)),
        // The reverse: the scene moves on while the player only acts here. Not when the answer itself ends the scene, nor on a
        // journey asked from the map; one that moves the character is only sent back when the input was an action on the spot.
        // After a roll, the player's message is still the one answered: "stay alert", rolled, had the party in the next scene.
        new(GmAnswerRejected.EarlySceneChange, c => c.PlayerInput is not null || c.NarrationOnly || Adventure is null || Session.Adventure!.PendingScene is not null
            || Rolls.PendingScene is not null || Intents.OfLatestInput() is not { } rolled || !AdventureActions.ActsOnTheSpot(rolled)
            || Reader.DerivedActions(c.Answer).Any(a => Director.PlannedTypes.Contains(a.Type) || a.Type is WorldActions.EndScene or WorldActions.EndChapter)
                ? null
                : AdventureActions.EarlySceneChange(Adventure, Session.Adventure!, c.Answer, Session.Log.OfType<PlayerActed>().Last().Text, rolled)?[Language]),
        new(GmAnswerRejected.EarlySceneChange, c => c.PlayerInput is null || c.Intents is null || Adventure is null || Journeys.Asked is not null
            || Reader.DerivedActions(c.Answer).Any(a => Director.PlannedTypes.Contains(a.Type)
                || a.Type is WorldActions.EndScene or WorldActions.EndChapter
                || a.Type is WorldActions.ChangeLocation or WorldActions.Travel && !AdventureActions.ActsOnTheSpot(c.Intents))
                ? null
                : AdventureActions.EarlySceneChange(Adventure, Session.Adventure!, c.Answer, c.PlayerInput, c.Intents)?[Language]),
        // An NPC of an exit scene played on the spot without changing scene (medium quality: one more call when it fires).
        new(GmAnswerRejected.ElsewhereNpc, c => !Medium || c.NarrationOnly || Adventure is null || Detours.CanGenerateScene && AdventureActions.IsOffScript(c.Answer.Scene)
            || Reader.DerivedActions(c.Answer).Any(a => Director.PlannedTypes.Contains(a.Type))
            || Session.Adventure!.PendingScene is not null || Rolls.PendingScene is not null
                ? null
                : AdventureActions.ElsewhereNpc(Adventure, Session.Adventure!, c.Answer, Session.World, Language)?[Language]),
        // An NPC introduced here whom the narration does not show: the player would only learn of them from the engine's line.
        // Not before a roll or a fight, whose narration is only the setup.
        new(GmAnswerRejected.UnseenNpc, c => c.NarrationOnly || c.Answer.Roll is { } roll && !WorldState.SameName(roll, AdventureActions.NoCheck[Language])
            || Reader.DerivedActions(c.Answer).Any(a => Director.PlannedTypes.Contains(a.Type))
                ? null
                : ContinuityChecks.UnseenNpc(c.Answer, Session.World)?[Language]),
        // A spirit laid to rest, told and never recorded: still standing there for the engine.
        new(GmAnswerRejected.VanishedNpc, c => c.NarrationOnly ? null : ContinuityChecks.VanishedNpc(c.Answer, Session.World)?[Language]),
        // Last: the nets above name the very thing forgotten.
        new(GmAnswerRejected.UnaskedRoll, c => c.NarrationOnly ? null : UnaskedRoll(c.Answer)),
    ];

    /// <summary>The items every living member carries (<see cref="IPlayerCharacter.CarriedItems"/>), for the continuity nets.</summary>
    private IReadOnlyList<LocalizedText> PartyCarriedItems => [.. Party.Living.SelectMany(m => m.Character.CarriedItems)];

    /// <summary>
    /// The error for a narration that copies an earlier one of the scene (<see cref="Likeness.Copies"/>): asked to correct an
    /// answer, or given a message it does not know what to do with, a small model sends one of its previous answers again.
    /// </summary>
    public string? CopiedNarration(string narration, string? playerInput)
    {
        if (!Scene.Transcript.Where(e => e.Role == TranscriptRole.GameMaster)
            .Any(e => GmResponse.TryParse(e.Content, out var told, out _) && Likeness.Copies(narration, told.Narration)))
            return null;
        var asked = playerInput is null ? "" : Language.Pick($" Le joueur dit maintenant : « {playerInput} ».", $" The player now says: \"{playerInput}\".");
        return Language.Pick(
            $"ta narration recopie une de tes narrations précédentes, que le joueur a déjà lue.{asked} Écris une narration nouvelle, qui part de là où en est l'histoire et répond à ce message, avec les seules actions qu'il demande (rien de ce qui a déjà été fait).",
            $"your narration copies one of your earlier narrations, which the player has already read.{asked} Write a new narration that starts from where the story stands and answers this message, with only the actions it calls for (nothing that was already done).");
    }

    /// <summary>
    /// One-shot net: the same item taken from a member and given back to them in one answer. The GM means "given to Bertha": the
    /// blanket round her shoulders was still in the character's pack (3 games of deeds-willowford).
    /// </summary>
    private string? TakenAndGiven(GmResponse response)
    {
        foreach (var given in response.Actions.Where(a => Catalog.Find(a.Type) is { GrantsItem: true } && a.GetText("item") is not null))
            if (response.Actions.Any(a => a.Type is GmActionNames.TakeItem or WorldActions.LeaveItem && a.GetText("item") is { } taken
                && CountedName.SameItem(taken, given.GetText("item")!) && Party.ActorOf(a).Member?.Id == Party.ActorOf(given).Member?.Id))
                return Language.Pick(
                    $"{given.Type} donne « {given.GetText("item")} » au groupe, et la même réponse le lui retire : les deux s'annulent. Si le personnage le donne ou le pose, garde seulement l'action qui le retire ; s'il le reçoit, garde seulement {given.Type}.",
                    $"{given.Type} gives \"{given.GetText("item")}\" to the party, and the same answer takes it from them: the two cancel out. If the character gives it away or puts it down, keep only the action that takes it; if they receive it, keep only {given.Type}.");
        return null;
    }

    /// <summary>
    /// One-shot net: the very transfer applied for the player's message before this one, sent again while this one gives and takes
    /// nothing (its kinds). Mira's second potion went to Thorin while she searched the grain sacks (deeds-willowford, 2026-12-28).
    /// </summary>
    private string? MovedAgain(GmResponse response, IReadOnlyList<GmIntent> intents)
    {
        if (intents.Any(i => i.Kind is GmIntent.Give or GmIntent.Take))
            return null;
        var log = Session.Log;
        int latest = log.FindLastIndex(e => e is PlayerActed), before = latest > 0 ? log.FindLastIndex(latest - 1, e => e is PlayerActed) : -1;
        if (before < 0)
            return null;
        var moved = log.GetRange(before, latest - before).OfType<ActionApplied>().Where(e => e.Action is { } a && Moves(a)).ToList();
        foreach (var action in response.Actions.Where(Moves))
            if (moved.LastOrDefault(e => Likeness.SameDeed(action, e.Action!)) is { } earlier)
                return Language.Pick(
                    $"{action.Type} « {action.GetText("item")} » refait ce qui a été appliqué au message précédent ({earlier.Note[Language].TrimEnd('.')}), et le joueur ne le redemande pas : retire cette action. Si l'histoire le veut vraiment, renvoie ta réponse telle quelle.",
                    $"{action.Type} \"{action.GetText("item")}\" does again what was applied for the previous message ({earlier.Note[Language].TrimEnd('.')}), and the player does not ask for it again: remove this action. If the story really calls for it, send your answer back unchanged.");
        return null;

        static bool Moves(GmAction action) => action.Type is EngineActions.PassItem or GmActionNames.TakeItem or WorldActions.LeaveItem && action.GetText("item") is not null;
    }

    /// <summary>
    /// One-shot net, in an answer that follows another to the same message of the player (after a roll): an item just parted with
    /// comes back, or one just received goes away. The book left on the table for Wenna came back in the answer that told how the
    /// spell cast along with it went.
    /// </summary>
    private string? Undone(GmResponse response)
    {
        var done = Session.Log.SinceInput().OfType<ActionApplied>().Where(e => e.Action?.GetText("item") is not null).ToList();
        foreach (var action in response.Actions.Where(a => a.GetText("item") is not null))
            if (Moves(action.Type) is { } way && done.LastOrDefault(e => Moves(e.Action!.Type) == -way && CountedName.SameItem(e.Action.GetText("item")!, action.GetText("item")!)) is { } earlier)
                return Language.Pick(
                    $"{action.Type} « {action.GetText("item")} » défait ce que le même message du joueur vient de faire ({earlier.Note[Language].TrimEnd('.')}) : retire cette action et ne raconte pas ce retour. Si l'histoire le veut vraiment, renvoie ta réponse telle quelle.",
                    $"{action.Type} \"{action.GetText("item")}\" undoes what the same message of the player has just done ({earlier.Note[Language].TrimEnd('.')}): remove this action and do not narrate this return. If the story really calls for it, send your answer back unchanged.");
        return null;

        // 1: the item comes to the character; -1: it leaves them.
        int? Moves(string type) => type is WorldActions.PickUpItem || Catalog.Find(type) is { GrantsItem: true } ? 1 : type is WorldActions.LeaveItem or GmActionNames.TakeItem ? -1 : null;
    }

    /// <summary>
    /// An NPC waiting to join as a companion (<see cref="Npc.RecruitClass"/>) made to follow with npc_follow, without
    /// recruit_companion: they would go along as a follower, without a sheet, and the party would stay short (Qwen4 at the
    /// Leaning Willow Inn, 2026-12-10). A net: they may only show the way for a while.
    /// </summary>
    private string? RecruitFollowing(GmResponse answer)
    {
        var actions = Reader.DecidedActions(answer);
        if (Rules.RecruitClasses(Language).Count == 0 || actions.Any(a => a.Type == EngineActions.RecruitCompanion))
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
    /// Where nobody is hired (<see cref="IGameRules.RefusesHire"/>): someone who joins, or goes along to fight, while money was
    /// taken from the hero by hand in this answer or since the player's last input. A net: the money may pay for something else.
    /// </summary>
    private string? PaidHire(GmResponse answer)
    {
        if (Rules.Trade is not { } trade || Rules.RefusesHire(null) is null)
            return null;
        var actions = Reader.DecidedActions(answer);
        if (!actions.Any(trade.PaysMoney) && !Session.Log.SinceInput().OfType<ActionApplied>().Any(e => e.Action is { } paid && trade.PaysMoney(paid)))
            return null;
        foreach (var action in actions)
            if (Recruits.RefusesHire(action) is { } reason)
                return Language.Pick(
                    $"{action.GetText("name")} rejoint le personnage contre de l'argent : {reason[Language]}. Retire {action.Type} et le paiement, et raconte la réponse de ce PNJ. Si l'argent paie autre chose, renvoie ta réponse telle quelle.",
                    $"{action.GetText("name")} joins the character for money: {reason[Language]}. Remove {action.Type} and the payment, and tell this NPC's answer. If the money pays for something else, send your answer again unchanged.");
        return null;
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
        var actions = Reader.DecidedActions(answer);
        var peaceful = actions.Where(a => Catalog.Actions.Any(d => d.Type == a.Type && d.Peaceful)).Select(a => a.Type).Distinct().ToList();
        // A planned roll or fight in the same answer: the danger is being dealt with, the rest waits for its result.
        if (peaceful.Count == 0 || actions.Any(a => Director.PlannedTypes.Contains(a.Type)))
            return null;
        var world = Session.World;
        var foes = world.Npcs
            .Where(n => n.Status == NpcStatus.Alive && n.Attitude == NpcAttitude.Hostile && n.Creature is not null && !n.Following
                && n.LocationId is { } at && at == world.CurrentLocationId)
            .Select(n => n.Name).ToList();
        if (Adventure is not null && AdventureActions.FightChoices(Adventure, Session.Adventure!, Rules, Language, world) is { } fights)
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
    /// sharing most of its words (<see cref="Likeness.SameReason"/>). Returns the error for the GM.
    /// </summary>
    public string? RepeatedReward(GmAction action)
    {
        if (Adventure is null || WorldActions.Types.Contains(action.Type) || action.GetText("reason") is not { } reason)
            return null;
        var same = Likeness.KeyOf(action);
        var earlier = Session.Log.SinceAdventure().OfType<ActionApplied>().Select(a => a.Action)
            .FirstOrDefault(done => done is not null && (Likeness.KeyOf(done) == same
                || done.Type == action.Type && done.GetText("reason") is { } doneReason && Likeness.SameReason(doneReason, reason)));
        if (earlier is null)
            return null;
        var before = earlier.GetText("reason") is { } text && TextKeys.Normalize(text) != TextKeys.Normalize(reason)
            ? Language.Pick($" (« {text} »)", $" (\"{text}\")") : "";
        return Language.Pick($"{action.Type} « {reason} » a déjà été appliqué dans cette aventure{before} : retire cette action.",
            $"{action.Type} \"{reason}\" was already applied in this adventure{before}: remove this action.");
    }

    /// <summary>
    /// One-shot net: the answer leaves the current adventure scene for another while some of its planned rewards were neither
    /// given nor lost. The GM names those the character earned, or sends its answer back unchanged: they are then forgone.
    /// Not with planned rolls or fights. The answer that concludes the adventure (<see cref="AdventureDirector.Concluding"/>) is asked the same
    /// about the final scene's rewards: although the engine lists them, Qwen4 35B A3B left "Quest completed, reward from the
    /// watch and the townsfolk" out of 3 conclusions out of 10, twice paying a smaller sum itself instead.
    /// </summary>
    public string? MissedRewards(GmResponse response)
    {
        if (Adventure is null || Session.Adventure is not { } progress || progress.Completed && !Director.Concluding
            || Reader.DerivedActions(response).Any(a => Director.PlannedTypes.Contains(a.Type)))
            return null;
        var change = Director.Concluding ? null : AdventureActions.Resolve(response.Scene, Adventure, progress);
        var next = change?.Next;
        if (next is null && !Director.Concluding)
            return Concludes(response, change) ? ChoiceNotAsked(response, progress) : null;
        // One way of a choice named: the other is not missed.
        var chosen = AdventureActions.AvailableRewards(Adventure, progress).Select(r => r.Reward)
            .Where(r => r.Choice is not null && response.Rewards?.Any(named => Adventure.SameLabel(r.Label, named)) == true).Select(r => r.Choice).ToList();
        var left = AdventureActions.AvailableRewards(Adventure, progress)
            .Where(r => (r.Reward.Choice is null || !chosen.Contains(r.Reward.Choice)) && response.Rewards?.Any(named => Adventure.SameLabel(r.Reward.Label, named)) != true)
            .Select(r => r.Reward.Label[Language]).ToList();
        if (left.Count == 0)
            return null;
        var current = Adventure.FindScene(progress.SceneId)!;
        var scene = current.Title[Language];
        var labels = string.Join(", ", left.Select(l => Language.Pick($"« {l} »", $"\"{l}\"")));
        var won = AdventureActions.OnlyOne(Adventure, progress, Language) + WonFights(current, progress);
        if (next is null)
            return Language.Pick(
                $"l'aventure se conclut sans ces récompenses prévues : {labels}. Si le personnage a atteint leur objectif, mets-les dans « rewards » (le moteur les paie : retire tout paiement de ta part pour la même chose) ; sinon renvoie ta réponse telle quelle : elles seront perdues.",
                $"the adventure concludes without these planned rewards: {labels}. If the character reached their objective, put them in \"rewards\" (the engine pays them: remove any payment of yours for the same thing); otherwise send your answer back unchanged: they will be forgone.") + won;
        if (AdventureTasks.OpenTask(Adventure, progress, current) is { } task)
            return Language.Pick(
                $"ta réponse quitte la scène « {scene} » pour « {next.Title[Language]} » alors que sa tâche, « {task.Title[Language]} », n'est pas faite ({labels}). Si le personnage a atteint cet objectif, mets-le dans « rewards » ; sinon renvoie ta réponse telle quelle : la tâche restera à faire, et il pourra revenir.",
                $"your answer leaves the scene \"{scene}\" for \"{next.Title[Language]}\" while its task, \"{task.Title[Language]}\", is not done ({labels}). If the character reached that objective, put it in \"rewards\"; otherwise send your answer back unchanged: the task will stay to do, and they may come back.") + won;
        return Language.Pick(
            $"ta réponse quitte la scène « {scene} » pour « {next.Title[Language]} » sans attribuer ces récompenses prévues : {labels}. Si le personnage a atteint leur objectif dans cette scène, mets-les dans « rewards » ; sinon renvoie ta réponse telle quelle : elles seront perdues.",
            $"your answer leaves the scene \"{scene}\" for \"{next.Title[Language]}\" without granting these planned rewards: {labels}. If the character reached their objective in this scene, put them in \"rewards\"; otherwise send your answer back unchanged: they will be forgone.") + won;
    }

    /// <summary>The answer, which stays in the scene, ends the adventure there.</summary>
    private bool Concludes(GmResponse response, AdventureActions.SceneChange? change) => change is { End: true } || Applier.ClosesAdventureQuest(response.Actions)
        || Adventure!.FindScene(Session.Adventure!.SceneId)!.IsFinal && response.Actions.Any(a => a.Type is WorldActions.EndScene or WorldActions.EndChapter);

    /// <summary>The ways of a choice still open that the answer names none of; null: none.</summary>
    private IReadOnlyList<string>? OpenChoice(GmResponse response, AdventureProgress progress) => AdventureActions.OpenChoices(Adventure!, progress, Language)
        .FirstOrDefault(choice => !choice.Any(label => response.Rewards?.Any(named => WorldState.SameName(named, label)) == true));

    /// <summary>
    /// The answer kept although it concludes before the choice left to the player was ever put to them: the conclusion waits one turn, and
    /// both ways are suggested. Told so by <see cref="MissedRewards"/>, Qwen4 35B A3B asked the question in its narration and concluded all
    /// the same (2026-12-29). Once only: the story may leave no such choice. Not for a quest that fails.
    /// </summary>
    /// <returns>The answer without its conclusion and what the GM is told of it, or null when there is nothing to hold back.</returns>
    public (GmResponse Response, string Report)? HeldConclusion(GmResponse response)
    {
        if (Adventure is null || Session.Adventure is not { Completed: false, ChoicePut: false } progress || Director.Concluding
            || OpenChoice(response, progress) is not { } open)
            return null;
        if (response.Suggestions?.Any(s => open.Any(way => Likeness.SameSuggestion(s, way) || Likeness.SameReason(s, way))) == true)
            progress.ChoicePut = true;
        var change = AdventureActions.Resolve(response.Scene, Adventure, progress);
        if (change.Next is not null || change.Error is not null || !Concludes(response, change)
            || response.Actions.Any(a => Adventure.Quest is { } own && WorldActions.FailsQuest(a, own.Title[Language])))
            return null;
        progress.ChoicePut = true;
        var held = response with
        {
            Scene = Adventure.FindScene(progress.SceneId)!.Title[Language],
            Actions = [.. response.Actions.Where(a => a.Type is not (WorldActions.EndScene or WorldActions.EndChapter)
                && !(Adventure.Quest is { } quest && WorldActions.ClosesQuest(a, quest.Title[Language])))],
            Suggestions = [.. open],
        };
        var ways = string.Join(Language.Pick(" ou ", " or "), open.Select(o => Language.Pick($"« {o} »", $"\"{o}\"")));
        return (held, Language.Pick(
            $"L'aventure ne se conclut pas encore : le joueur choisit d'abord, {ways}. Quand il aura répondu, mets l'issue choisie dans « rewards » et conclus.",
            $"The adventure does not conclude yet: the player chooses first, {ways}. Once they have answered, put the way they chose in \"rewards\" and conclude."));
    }

    /// <summary>
    /// For <see cref="MissedRewards"/>: the answer concludes the adventure while a choice left to the player
    /// (<see cref="AdventureReward.Choice"/>) is still open and no way of it is named. Qwen4 35B A3B and Haiku concluded as soon as
    /// the bounty was paid, whatever the scene's notes said.
    /// </summary>
    private string? ChoiceNotAsked(GmResponse response, AdventureProgress progress)
    {
        var open = OpenChoice(response, progress);
        if (open is null)
            return null;
        return Language.Pick(
            $"ta réponse conclut l'aventure sans que le joueur ait fait son choix : {string.Join(" ou ", open.Select(o => $"« {o} »"))}. S'il a déjà choisi, mets dans « rewards » l'issue choisie. Sinon ne conclus pas encore (laisse « scene » sur la scène actuelle, sans update_quest ni end_chapter) : pose-lui la question et mets les deux possibilités dans « suggestions ». Si l'histoire ne lui laisse plus ce choix (le personnage n'en sait rien), renvoie ta réponse telle quelle.",
            $"your answer concludes the adventure before the player made their choice: {string.Join(" or ", open.Select(o => $"\"{o}\""))}. If they already chose, put the way they chose in \"rewards\". Otherwise do not conclude yet (leave \"scene\" on the current scene, without update_quest or end_chapter): put the question to them and both ways in \"suggestions\". If the story leaves them no such choice any more (the character knows nothing of it), send your answer back unchanged.");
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
            var amounts = Likeness.Amounts(action.Arguments);
            if (amounts.Count == 0)
                continue;
            // An advance told as such is taken off the reward, not paid besides it.
            if (Quests.AdvanceOf(action) is { Whole: false })
                continue;
            bool Matches(AdventureReward r) => r.Grants.Concat(r.Promised ?? []).Any(g => g.TryGetProperty("type", out var type) && type.GetString() == action.Type
                && Likeness.SameAmounts(amounts, Likeness.Amounts(g)));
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

        bool PlannedHere(string type, List<(string, decimal)> amounts) =>
            Adventure.FindScene(progress.SceneId)?.Rewards is { } text && Languages.All.Any(l => text[l].Contains(type, StringComparison.Ordinal)
                && amounts.All(a => Regex.IsMatch(text[l], $@"(?<![\d.,]){a.Item2.ToString(System.Globalization.CultureInfo.InvariantCulture)}(?![\d.,]\d|\d)")));
    }

    /// <summary>
    /// One-shot net: an action giving the character an item (<see cref="GmActionDefinition.GrantsItem"/>) that is a unique item of
    /// the content (adventure or world, quantity 1) the character already carries — e.g. a chalice stolen, then "bought" again.
    /// </summary>
    private string? ItemAlreadyHeld(GmResponse response)
    {
        var carried = PartyCarriedItems.Select(i => i[Language]).ToList();
        foreach (var action in response.Actions.Where(a => Catalog.Actions.Any(d => d.Type == a.Type && d.GrantsItem)))
        {
            if (action.GetText("item") is not { } item)
                continue;
            if (!carried.Any(c => WorldState.SameName(c, item)))
                continue;
            // The content's item is still somewhere in the world (Pell's rope, which the engine takes from the place once given):
            // the one the character carries is another (a rope bought at the start).
            if (Session.World.Locations.Any(l => l.Items.Any(i => i.Id is not null && WorldState.SameName(i.Name, item))))
                continue;
            bool unique = Adventure?.Scenes.SelectMany(s => s.Items).Any(i => i.Quantity == 1 && WorldState.SameName(i.Name[Language], item)) == true
                || Session.Setting?.Resolve()?.Locations.SelectMany(l => l.Items).Any(i => i.Quantity == 1 && WorldState.SameName(i.Name[Language], item)) == true;
            // Qwen4 35B A3B gave the chalice the player handed to Ysolde (5 of its 20 send-backs of this kind): the reverse action is named.
            if (unique)
                return Language.Pick(
                    $"{action.Type} : le personnage a déjà « {item} », un objet unique de l'histoire : retire cette action (il ne l'obtient pas une seconde fois). {action.Type} donne un objet au personnage : s'il le remet ou le donne à quelqu'un, c'est l'inverse, l'action des règles qui lui retire un objet. S'il en reçoit vraiment un autre, renvoie ta réponse telle quelle.",
                    $"{action.Type}: the character already has \"{item}\", a unique item of the story: remove this action (they do not get it a second time). {action.Type} gives an item to the character: if they hand it over or give it to someone, it is the reverse, the rules' action that takes an item from them. If they really receive another one, send your answer back unchanged.");
        }
        return null;
    }

    /// <summary>
    /// One-shot net, outside adventures (there the engine ends the quest and parts with the adventure's followers): the answer
    /// pays the sum an active quest's notes name, or closes a quest, and leaves something of it behind — the quest still active,
    /// or an NPC still following whom nothing says to leave or stay. The peddler escorted to Brumelac paid the 8 GP of the
    /// contract, then followed the hero for days, the quest still in progress.
    /// </summary>
    private string? QuestPaid(GmResponse response)
    {
        if (Adventure is not null)
            return null;
        var active = Session.World.Quests.Where(q => q.Status == QuestStatus.Active).ToList();
        var closed = active.Where(q => response.Actions.Any(a => WorldActions.ClosesQuest(a, q.Title))).ToList();
        // Sums paid by the answer; a quest it closes already is not asked about again.
        var sums = response.Actions.Where(a => a.Type == GmActionNames.GiveMoney).Select(a => a.GetInt("amount")).OfType<int>().ToList();
        var paid = closed.Count > 0 ? null : active.LastOrDefault(q => sums.Any(sum => q.Notes.Any(n => Regex.IsMatch(n, $@"(?<![\d.,]){sum}(?![\d]|[.,]\d)"))));
        if ((paid ?? closed.FirstOrDefault()) is not { } quest)
            return null;
        var followers = Session.World.Npcs.Where(n => n.Following && !n.Companion && n.Status == NpcStatus.Alive
            && !response.Actions.Any(a => a.Type == WorldActions.NpcFollow && a.GetText("name") is { } name && Session.World.FindNpc(name) == n)).Select(n => n.Name).ToList();
        if (paid is null && followers.Count == 0)
            return null;
        var names = string.Join(", ", followers);
        var close = paid is null ? "" : Language.Pick(
            $" Si cet argent est sa récompense, termine-la avec {WorldActions.UpdateQuest} (« {quest.Title} », accomplie).",
            $" If this money is its reward, close it with {WorldActions.UpdateQuest} (\"{quest.Title}\", completed).");
        var part = followers.Count == 0 ? "" : Language.Pick(
            $" {names} accompagne encore le personnage : qui n'était là que pour cette quête s'en va maintenant, ajoute {WorldActions.NpcFollow} (« quitte le personnage ») et raconte son départ.",
            $" Still going along with the character: {names}. Whoever was there only for this quest leaves now: add {WorldActions.NpcFollow} (\"leaves the character\") and narrate the parting.");
        return Language.Pick(
            $"la quête « {quest.Title} » {(paid is null ? "se termine" : "est encore en cours, et tu verses la somme qu'elle annonce")}.{close}{part} Sinon, renvoie ta réponse telle quelle.",
            $"the quest \"{quest.Title}\" {(paid is null ? "ends" : "is still active, and you pay the sum it names")}.{close}{part} Otherwise, send your answer back unchanged.");
    }

    /// <summary>How many player inputs back <see cref="RepeatedGift"/> looks for the same gift.</summary>
    private const int RecentGiftInputs = 5;

    /// <summary>
    /// One-shot net: an action giving an item the party received a few inputs ago and still carries. Once a scene has ended, the
    /// GM only has its summary: the supplies the priestess handed over were given again by the peddler waiting outside. Not an
    /// item lying at the current place: that one is another. A net: more of the same may really be received.
    /// </summary>
    private string? RepeatedGift(GmResponse response)
    {
        var recent = Session.Log.OfType<ActionApplied>().Where(e => Session.Turn - e.Turn <= RecentGiftInputs && Gives(e.Action)).ToList();
        if (recent.Count == 0)
            return null;
        var carried = PartyCarriedItems;
        foreach (var action in response.Actions.Where(Gives))
        {
            var item = action.GetText("item")!;
            if (recent.LastOrDefault(e => CountedName.SameItem(e.Action!.GetText("item")!, item)) is not { } earlier
                || !carried.Any(c => Languages.All.Any(l => CountedName.SameItem(c[l], item)))
                || Session.World.CurrentLocation?.Items.Any(i => CountedName.SameItem(i.Name, item)) == true)
                continue;
            var input = Session.Log.OfType<PlayerActed>().LastOrDefault(e => e.Turn == earlier.Turn)?.Text;
            var when = input is null ? "" : Language.Pick($", quand le joueur a dit « {input} »", $", when the player said \"{input}\"");
            return Language.Pick(
                $"{action.Type} « {item} » : le personnage a déjà reçu cet objet il y a peu ({earlier.Note[Language]}{when}) et le porte toujours. Si c'est le même don, il a déjà eu lieu : retire cette action et celles qui s'y rapportent, et ne raconte pas ce don une seconde fois, ni de la part d'un autre PNJ. S'il en reçoit vraiment d'autres, renvoie ta réponse telle quelle.",
                $"{action.Type} \"{item}\": the character already received this item a short while ago ({earlier.Note[Language]}{when}) and still carries it. If it is the same gift, it has already happened: remove this action and those that go with it, and do not narrate the gift a second time, nor from another NPC. If they really receive more, send your answer back unchanged.");
        }
        return null;

        bool Gives(GmAction? action) => action?.GetText("item") is not null && Catalog.Actions.Any(d => d.Type == action.Type && d.GrantsItem);
    }

    /// <summary>
    /// One-shot net (reported as <see cref="GmAnswerRejected.RepeatedReward"/>): a rule-system action paying again the price of a
    /// recruit who joined in this scene — the engine took it with recruit_companion (<see cref="Npc.RecruitCost"/>), and
    /// models narrate the coins handed over afterwards. Within the hire's own answer the payment is dropped instead
    /// (<see cref="Recruits.HirePayments"/>).
    /// </summary>
    private string? RepeatsHirePrice(GmResponse response)
    {
        if (response.Actions.Any(a => a.Type == EngineActions.RecruitCompanion))
            return null;
        var hired = Recruits.HiredThisScene().ToList();
        foreach (var action in response.Actions.Where(a => !WorldActions.Types.Contains(a.Type)))
            if (hired.FirstOrDefault(n => Likeness.SamePayment(action, n.RecruitCost!)) is { } npc)
                return Language.Pick(
                    $"{action.Type} paie de nouveau l'embauche de {npc.Name} : le moteur a déjà pris son prix ({Recruits.HirePrice(npc.RecruitCost!, Language)}) quand il a rejoint le groupe. Retire cette action. S'il s'agit d'un autre paiement, renvoie ta réponse telle quelle.",
                    $"{action.Type} pays {npc.Name}'s hire again: the engine already took their price ({Recruits.HirePrice(npc.RecruitCost!, Language)}) when they joined the party. Remove this action. If it is another payment, send your answer back unchanged.");
        return null;
    }

    /// <summary>
    /// One-shot net (<see cref="GmAnswerRejected.UnaskedRoll"/>): "roll" announces dice or a fight that nothing asks for, so the
    /// narration is only the setup of an outcome that never comes (8 turns out of 9 on the Bramble Path,
    /// 2026-12-24). Not after a roll of the engine: the answer narrates its result and "roll" is merely mislabelled.
    /// </summary>
    private string? UnaskedRoll(GmResponse response) =>
        !Reader.AnnouncesUnaskedDice(response) || Session.Log.SinceInput().Any(e => e is RollResolved)
            ? null
            : Dialogue.UnaskedDice(response.Roll!, Language.Pick(
                "s'il n'y a rien à tirer, raconte jusqu'au bout ce que donne l'action du joueur et ce qu'il découvre, avec les actions qui vont avec (un changement de lieu, par exemple)",
                "if there is nothing to roll for, narrate the player's action through to what comes of it and what they find, with the actions that go with it (a change of place, for instance)"));

    /// <summary>
    /// One-shot net (<see cref="GmAnswerRejected.InventedRoll"/>): the narration told a roll and its result (its dice lines, already
    /// taken out: <see cref="GmResponse.DiceWritten"/>) while the engine rolled nothing since the player's last input. After a real
    /// roll, the lines only repeat what the engine showed.
    /// </summary>
    private string? InventedRoll(GmResponse response) =>
        response.DiceWritten is not { } dice || !DiceLines.TellsARoll(dice)
            || Session.Log.SinceInput().Any(e => e is RollResolved)
            ? null
            : Language.Pick(
                $"ta narration annonce un jet que le moteur n'a pas lancé (« {dice.ReplaceLineEndings(" ")} ») : toi, tu ne lances jamais les dés. Si l'issue est incertaine, demande le jet par son action (« roll » : « {GmResponse.RollChoices(Language)[1]} ») et arrête ta narration avant le résultat ; sinon, raconte sans jet. N'écris aucune ligne de jet dans la narration : le moteur les affiche.",
                $"your narration tells a roll the engine did not make (\"{dice.ReplaceLineEndings(" ")}\"): you never roll dice. If the outcome is uncertain, ask for the roll with its action (\"roll\": \"{GmResponse.RollChoices(Language)[1]}\") and stop your narration before the result; otherwise, narrate without a roll. Write no dice line in the narration: the engine shows them.");
}
