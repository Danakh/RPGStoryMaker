using System.Text;
using Rpg.Game.Adventures;
using Rpg.Game.Engine;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>Prompts of the game master and the summarizer, written in the game's language.</summary>
public static class GmPrompts
{
    /// <summary>Prefix of engine messages in the conversation, so the GM can tell them apart from the player.</summary>
    public static string EngineTag(Language l) => l.Pick("[Moteur]", "[Engine]");

    /// <summary>
    /// Length of the start of a GM system prompt that does not change during a game (rules, action catalog, the system's
    /// guidelines): everything before the character sheet. Marked for providers with prompt caching.
    /// </summary>
    public static int? StablePrefixLength(string systemPrompt, Language l)
    {
        var index = systemPrompt.IndexOf(l.Pick("## Personnage du joueur", "## Player character"), StringComparison.Ordinal);
        return index > 0 ? index : null;
    }

    /// <param name="adventure">The written adventure the game follows (<see cref="GameSession.Adventure"/>), if any.</param>
    /// <param name="suggestions">The answer has a "suggestions" field (<see cref="GameEngineOptions.SuggestActions"/>).</param>
    /// <param name="worldTools">The GM can call the read-only world tools (<c>rpg-world</c> MCP server): told how to use them.</param>
    /// <param name="party">What the rule system says of the party after the character's sheet (<see cref="IPartyRules.Describe"/>).</param>
    /// <param name="catalog">What the system's catalog is narrowed to (<see cref="IGameRules.Guidelines"/>); null: the whole catalog.</param>
    public static string System(GameSession session, IGameRules rules, IPlayerCharacter character, IReadOnlyList<GmActionDefinition> actions, Adventure? adventure = null,
        bool suggestions = false, bool worldTools = false, IPartyRules? party = null, GmContext? catalog = null, bool opening = false) =>
        SystemParts(session, rules, character, actions, adventure, suggestions, worldTools, party, catalog, opening).Text().TrimEnd();

    /// <summary>The GM system prompt in parts: the sections of <see cref="PromptBudget"/> may be left out to fit the model's context.</summary>
    public static PromptParts SystemParts(GameSession session, IGameRules rules, IPlayerCharacter character, IReadOnlyList<GmActionDefinition> actions, Adventure? adventure = null,
        bool suggestions = false, bool worldTools = false, IPartyRules? party = null, GmContext? catalog = null, bool opening = false, bool adult = false)
    {
        var l = session.Language;
        var parts = new PromptParts();
        var sb = new StringBuilder();
        AppendRules(sb, rules, character.Name, actions, suggestions, l, catalog);

        sb.AppendLine();
        sb.AppendLine(l.Pick("## Personnage du joueur", "## Player character"));
        sb.AppendLine(character.Describe()[l]);
        if (party?.Describe()[l] is { Length: > 0 } partySheet)
            sb.AppendLine(partySheet);

        if (DescribeSetting(session) is { Length: > 0 } setting)
        {
            sb.AppendLine();
            sb.Append(setting);
        }

        if (SessionZero.Section(session, l, character.Name, adult, character.Origin) is { Length: > 0 } sessionZero)
        {
            sb.AppendLine();
            sb.Append(sessionZero);
        }

        sb.AppendLine();
        sb.AppendLine(l.Pick("## Monde", "## World"));
        sb.AppendLine(opening
            ? l.Pick($"Moment : celui que dit le texte d'ouverture (champ « {OpeningConditions.TimeField} »), sinon {World.GameTime.Describe(session.Story.Time)[l]}.",
                $"Time: the one the opening text says (\"{OpeningConditions.TimeField}\" field), else {World.GameTime.Describe(session.Story.Time)[l]}.")
            : l.Pick("Moment : ", "Time: ") + World.GameTime.Describe(session.Story.Time)[l] + ".");
        if (worldTools)
            sb.AppendLine(l.Pick(
                "Ce qui suit est une sélection. Des outils de consultation (lecture seule) donnent le reste : list_known (tous les noms), lookup_npc, lookup_location, find_route, search_facts, et pour l'histoire passée (résumée ici en bref) search_story, read_chapter. Consulte-les avant de faire revenir un PNJ, un lieu, un fait ou un événement passé seulement nommé ou résumé ici ; les changements passent toujours par les actions de ta réponse.",
                "What follows is a selection. Read-only lookup tools give the rest: list_known (every name), lookup_npc, lookup_location, find_route, search_facts, and for the past story (summarized briefly here) search_story, read_chapter. Use them before bringing back an NPC, a place, a fact or a past event only named or summarized here; changes always go through the actions of your answer."));
        IReadOnlyList<string> context = [.. session.Story.CurrentScene.Transcript.Select(e => e.Content)];
        parts.Add(sb.ToString());
        sb.Clear();
        parts.Add(WorldParts(session.World, l, session.Story.CurrentChapter.Number, context));

        var story = StoryParts(session, l, StoryMemory.ContextSubjects(session.World, context));
        if (story.Length() > 0)
        {
            parts.Add(Environment.NewLine + l.Pick("## L'histoire jusqu'ici", "## The story so far") + Environment.NewLine);
            parts.Add(story);
        }

        if (adventure is not null && session.Adventure is { } progress)
            parts.Add(Environment.NewLine + AdventureActions.Prompt(adventure, progress, rules, l, session.World,
                AdventureActions.CheckResults(adventure, progress, session.Log.SinceAdventureScene())));

        return parts;
    }

    /// <summary>
    /// The version of the GM's fixed texts: a short hash of the rules of the prompt, the action catalog, the system's
    /// guidelines and reminder and the answer schema, as a game with these actions sends them (the character's name left out).
    /// Labels the evaluation bench's runs: a change of the prompt gives another fingerprint, without a number to keep by hand.
    /// </summary>
    public static string Fingerprint(IGameRules rules, IReadOnlyList<GmActionDefinition> actions, AI.LlmJsonSchema schema, Language l, bool suggestions)
    {
        var sb = new StringBuilder();
        AppendFingerprint(sb, rules, actions, schema, l, suggestions);
        return Hash(sb);
    }

    /// <summary>
    /// The fingerprint of a rule system's GM texts, the same for every game of the system: computed on a reference game in
    /// both languages, without companions or adventure (the world's and the system's actions, the system's decisions).
    /// </summary>
    /// <param name="quality">The medium quality adds its texts (<see cref="GmQuality"/>): the low one keeps the fingerprints it had.</param>
    public static string Fingerprint(IGameRules rules, bool suggestions, GmQuality quality = GmQuality.Low)
    {
        var sb = new StringBuilder();
        IReadOnlyList<TravelPace> paces = rules.TravelPaces.Count > 0 ? rules.TravelPaces : [TravelPace.Normal];
        foreach (var l in Languages.All)
        {
            IReadOnlyList<GmActionDefinition> actions = [.. WorldActions.Definitions(l, paces, rules.Terrains), .. rules.Actions(l)];
            var schema = GmResponse.Schema(actions, decisions: rules.Decisions(l), suggestions: suggestions, rolls: GmResponse.RollChoices(l));
            AppendFingerprint(sb, rules, actions, schema, l, suggestions);
            sb.AppendLine(Reminder(l, "{character}", suggestions));
            if (suggestions)
                sb.AppendLine(PreviousSuggestions(l, ["{suggestion}"]));
            sb.AppendLine(TimeReminder(l, World.GameTime.StartMinutes));
            sb.AppendLine(OpeningConditions.Instruction(l, World.GameTime.StartMinutes));
            sb.AppendLine(string.Join("|", OpeningConditions.TimeChoices(l)));
            sb.AppendLine(EncounterOpening(l, ["{lines}"]));
            sb.AppendLine(EncounterOver(l, "{report}"));
            if (quality >= GmQuality.Medium)
            {
                sb.AppendLine(Freedom(l, "{character}"));
                sb.AppendLine(HighlightFaithful(l));
                sb.AppendLine(OpeningConditions.SceneInstruction(l, World.GameTime.StartMinutes));
                sb.AppendLine(PartyStates(l, "{states}"));
                sb.AppendLine(AdventureActions.ToDiscover(l, "{parts}"));
                sb.AppendLine(AdventureActions.Elsewhere(l, "{npcs}"));
                sb.AppendLine(AdventureActions.FoesComing(l, "{fights}"));
                if (suggestions)
                    sb.AppendLine(AdventureActions.OpenGoals(l, "{goals}"));
                sb.AppendLine(AdventureActions.DepartureRewards(l, "{rewards}"));
            }
        }
        return Hash(sb);
    }

    private static void AppendFingerprint(StringBuilder sb, IGameRules rules, IReadOnlyList<GmActionDefinition> actions, AI.LlmJsonSchema schema, Language l, bool suggestions)
    {
        AppendRules(sb, rules, "{character}", actions, suggestions, l);
        sb.AppendLine(rules.GmReminder[l]);
        sb.AppendLine(schema.Name).AppendLine(schema.Schema.GetRawText());
    }

    private static string Hash(StringBuilder sb)
    {
        var hash = global::System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString().Replace("\r\n", "\n")));
        return Convert.ToHexStringLower(hash)[..12];
    }

    /// <summary>The start of the GM prompt that does not change during a game: rules of the GM, action catalog, system guidelines.</summary>
    private static void AppendRules(StringBuilder sb, IGameRules rules, string characterName, IReadOnlyList<GmActionDefinition> actions, bool suggestions, Language l,
        GmContext? context = null)
    {
        var suggestionRule = suggestions ? Environment.NewLine + SuggestionRule(l) : "";
        var suggestionFormat = suggestions ? ", \"suggestions\": [ … ]" : "";
        sb.AppendLine(l.Pick(
            $"""
            Tu es le maître du jeu (MJ) d'une partie de jeu de rôle en solo. Il n'y a qu'un joueur, qui incarne {characterName}. Règles : {rules.Name[l]}.
            Un moteur de règles gère tout ce qui est mécanique (dés, inventaire, argent, expérience, état du monde). Toi, tu racontes, tu joues les personnages non-joueurs et tu décides quand les règles s'appliquent.

            Règles du MJ :
            - Écris en français, à la deuxième personne du pluriel : « Vous avancez… », jamais « {characterName} avance… ».
            - Décris le monde, ce que le personnage perçoit, et fais parler les PNJ. Ne décide jamais à la place du joueur de ce que son personnage fait, dit, pense ou ressent : le joueur seul décide de ses actes et de ses réactions.
            - Narration courte et vivante : 1 à 3 paragraphes. Termine en laissant la main au joueur.
            - Quand l'issue d'une action est incertaine et qu'un échec aurait des conséquences, demande un jet (request_check, ou request_save pour résister à un danger) et arrête ta narration AVANT le résultat. Le moteur lance le dé et te donne le résultat ; tu racontes alors la suite. Pas de jet pour ce qui est facile ou impossible.
            - « roll », décidé avant la narration : « jet de dés » quand ta réponse demande un nouveau jet (un test prévu de la scène compris), « combat » quand elle déclenche un combat, sinon « aucun » (aussi quand tu racontes le résultat d'un jet déjà lancé). Avec un jet ou un combat, la narration tient en une ou deux phrases de mise en place, sans l'issue : le moteur lance les dés, puis tu racontes la suite.
            - Ne demande un jet que pour une action que le joueur vient d'annoncer. Après un résultat, décris ses conséquences puis rends la main : n'enchaîne jamais une nouvelle action du personnage à la place du joueur.
            - Ne calcule jamais de résultat et n'invente jamais de jet ; n'écris aucune ligne de jet dans la narration (le moteur les affiche).
            - Tout changement d'état passe par une action : objets gagnés, perdus ou laissés dans un lieu, argent, PX, lieux, PNJ (dont ceux qui accompagnent le personnage ou le quittent : npc_follow), quêtes, faits importants. Ce qui n'est pas dans une action n'existe pas pour le moteur.
            - Crée chaque PNJ (create_npc) la première fois qu'il apparaît, dans une narration qui le montre, puis réutilise exactement les noms connus. Un PNJ ne dit que ce qu'il sait (sa description, « Sait », son secret) et se souvient de ce qu'il a déjà dit : quand il révèle au personnage quelque chose d'important, note-le (npc_told).
            - Le joueur tient un glossaire des lieux et PNJ que le personnage connaît : un nom de lieu ou de PNJ du monde écrit dans la narration (ou dit par un PNJ) y entre. Ne nomme pas ce que le personnage ne connaît pas encore : « une silhouette encapuchonnée » tant qu'elle ne s'est pas présentée, pas son nom.
            - Les messages « {EngineTag(l)} » viennent du moteur (résultats des jets, actions appliquées ou refusées) : respecte-les.
            - Termine la scène (end_scene) quand le lieu ou le moment change nettement, avec le temps qu'elle a duré (« duration ») : le moteur tient l'heure, les repos et les voyages compris.
            - « intents » : ce que tente le joueur dans son dernier message, avec ses mots, une entrée par chose qu'il fait (pas des types d'action). Exemple : « Je lance Assistance puis je persuade le garde » → ["lancer Assistance", "persuader le garde"]. Traite-les dans l'ordre et le plus possible dans la même réponse : chaque entrée reçoit son action ou son jet (un test prévu de la scène reste un test). Quand l'une demande un jet, déclenche un combat ou mène à une autre scène, arrête-toi après elle et mets les suivantes dans « remaining » : le moteur les montre au joueur, qui les redemandera. Ne reporte rien d'autre ; « remaining » est vide quand tout est traité. Sans nouveau message du joueur (résultats, nouvelle scène…), reprends ce qu'il voulait encore faire, ou une liste vide.{suggestionRule}

            Format de réponse : un unique objet JSON {"{"} "intents": [ … ], "roll": "…", "narration": "…", "actions": [ … ], "remaining": [ … ]{suggestionFormat} {"}"}. « actions » peut être vide.
            Actions disponibles (tous les paramètres sont obligatoires) :
            """,
            $"""
            You are the game master (GM) of a solo roleplaying game. There is a single player, who plays {characterName}. Rules: {rules.Name[l]}.
            A rules engine handles everything mechanical (dice, inventory, money, experience, world state). You narrate, play the nonplayer characters and decide when the rules apply.

            GM rules:
            - Write in English, in the second person: "You step forward…", never "{characterName} steps forward…".
            - Describe the world and what the character perceives, and voice the NPCs. Never decide what the player's character does, says, thinks or feels: only the player decides their actions and reactions.
            - Short, vivid narration: 1 to 3 paragraphs. End by handing the turn back to the player.
            - When the outcome of an action is uncertain and failure would matter, request a roll (request_check, or request_save to resist a danger) and stop your narration BEFORE the outcome. The engine rolls and gives you the result; then you narrate what happens. No roll for what is easy or impossible.
            - "roll", decided before the narration: "dice roll" when your answer requests a new roll (a planned check of the scene included), "fight" when it starts a fight, otherwise "none" (also when you narrate the result of a roll already made). With a roll or a fight, the narration is one or two sentences of setup, without the outcome: the engine rolls, then you narrate what follows.
            - Only request a roll for an action the player has just declared. After a result, describe its consequences then hand the turn back: never chain a new action of the character on the player's behalf.
            - Never compute a result and never invent a roll; write no dice line in the narration (the engine shows them).
            - Every change of state goes through an action: items gained, lost or left at a place, money, XP, places, NPCs (including those who go along with the character or leave them: npc_follow), quests, important facts. What is not in an action does not exist for the engine.
            - Create each NPC (create_npc) the first time they appear, in a narration that shows them, then reuse known names exactly. An NPC only says what they know (their description, "Knows", their secret) and remembers what they already said: when they reveal something important to the character, record it (npc_told).
            - The player keeps a glossary of the places and NPCs the character knows of: a name of a place or NPC of the world written in the narration (or said by an NPC) enters it. Do not name what the character does not know yet: "a hooded figure" until they introduce themselves, not their name.
            - "{EngineTag(l)}" messages come from the engine (roll results, applied or rejected actions): respect them.
            - End the scene (end_scene) when the place or time clearly changes, with how long it lasted ("duration"): the engine keeps the time, rests and journeys included.
            - "intents": what the player attempts in their last message, in their words, one entry per thing they do (not action types). Example: "I cast Guidance then persuade the guard" → ["cast Guidance", "persuade the guard"]. Handle them in order and as many as you can in the same answer: each entry gets its action or roll (a planned check of the scene stays a check). When one needs a roll, starts a fight or leads to another scene, stop after it and put the next ones in "remaining": the engine shows them to the player, who will ask again. Defer nothing else; "remaining" is empty when everything is handled. Without a new message from the player (results, new scene…), list what they still wanted to do, or an empty list.{suggestionRule}

            Answer format: a single JSON object {"{"} "intents": [ … ], "roll": "…", "narration": "…", "actions": [ … ], "remaining": [ … ]{suggestionFormat} {"}"}. "actions" may be empty.
            Available actions (every parameter is required):
            """));

        foreach (var action in actions)
        {
            var parameters = string.Join(", ", action.Parameters.Select(p => $"{p.Name} ({p.Description[l]}{EnumValues(p, l)})"));
            sb.AppendLine($"- {action.Type} : {action.Description[l]} {l.Pick("Paramètres", "Parameters")} : {parameters}.");
        }

        sb.AppendLine();
        sb.AppendLine((context is null ? rules.GmGuidelines : rules.Guidelines(context))[l]);
    }

    private static string EnumValues(GmActionParameter parameter, Language l) =>
        parameter.Schema["enum"] is { } values && values.AsArray().Count <= 12
            ? $" : {string.Join(" | ", values.AsArray().Select(v => v!.GetValue<string>()))}"
            : "";

    /// <summary>Most names listed for the places and NPCs of the world that are neither near nor known.</summary>
    public const int MaxListedNames = 40;
    /// <summary>Most facts of the past chapters (neither canon nor of the current chapter) shown in the GM prompt: the latest.</summary>
    public const int MaxOlderFacts = 12;
    /// <summary>Most notes and things known shown per NPC in the GM prompt: the latest.</summary>
    public const int MaxNpcLines = 6;

    /// <summary>
    /// The world for the GM, selected by the engine so that a large world does not flood the prompt: the current place
    /// in detail with what contains it and what is near it, the NPCs met or found nearby in detail; the rest by name only.
    /// </summary>
    /// <param name="chapter">Number of the current chapter: its facts are always shown (0: none).</param>
    /// <param name="context">
    /// The texts of the current scene (the player's messages, the GM's answers): the NPCs, places and quests they name
    /// are described in detail wherever they are (<see cref="Mentioned"/>), and the known NPCs who are elsewhere and not
    /// named are listed in one line. Null: no selection by name, every known NPC in detail (the player's world view).
    /// </param>
    public static string DescribeWorld(WorldState world, Language l, int chapter = 0, IReadOnlyList<string>? context = null) =>
        WorldParts(world, l, chapter, context).Text();

    /// <summary><see cref="DescribeWorld"/> in parts: the names listed without details are the <see cref="PromptBudget.Distant"/> section.</summary>
    private static PromptParts WorldParts(WorldState world, Language l, int chapter, IReadOnlyList<string>? context)
    {
        var parts = new PromptParts();
        var sb = new StringBuilder();
        void Distant(string line)
        {
            parts.Add(sb.ToString());
            sb.Clear();
            parts.Add(line + Environment.NewLine, PromptBudget.Distant);
        }
        var mentioned = context is null ? new HashSet<string>() : Mentioned(world, context);
        // The GM's prompt (with a context) is bounded for long games; the player's view shows everything.
        var bounded = context is not null;
        var none = l.Pick("aucun", "none");
        var here = world.CurrentLocation;
        sb.AppendLine(here is null
            ? l.Pick("Lieu actuel : non défini (utilise change_location).", "Current location: not set (use change_location).")
            : l.Pick($"Lieu actuel : {here.Name}{Ruined(here, l)}{Lit(world.LightOf(here), l)} — {here.Description}", $"Current location: {here.Name}{Ruined(here, l)}{Lit(world.LightOf(here), l)} — {here.Description}"));
        if (bounded && here is not null && world.CurrentTerrain is { } land)
            sb.AppendLine(l.Pick($"Milieu : {land.Name[l]}", $"Terrain: {land.Name[l]}") + (land.Guidance[l].Length > 0 ? " — " + land.Guidance[l] : ""));

        var near = new HashSet<string>(StringComparer.Ordinal);
        if (here is not null)
        {
            near.Add(here.Id);
            if (here.Secret is { } secret)
                sb.AppendLine(l.Pick("  Secret (MJ) : ", "  Secret (GM): ") + secret);
            var visible = here.Items.Where(i => !i.Hidden && !IsCarried(world, i)).ToList();
            // Carried by an NPC of the scene (one gone missing took it along).
            var carried = bounded
                ? here.Items.Where(i => !i.Hidden && IsCarried(world, i) && world.FindNpc(i.Holder!) is not { Status: NpcStatus.Missing }).ToList()
                : [];
            if (visible.Count > 0)
                sb.AppendLine(l.Pick("Objets ici, pas sur le personnage (pick_up_item quand il les prend) : ", "Items here, not on the character (pick_up_item when they take them): ")
                    + string.Join(", ", visible.Select(i => PlacedItemLabel(world, i, l))));
            if (carried.Count > 0)
                sb.AppendLine(l.Pick(
                    "Portés par des PNJ (passent au personnage seulement si le PNJ les donne, les vend ou les perd — volés, pris sur lui vaincu — : alors pick_up_item) : ",
                    "Carried by NPCs (they pass to the character only if the NPC gives, sells or loses them — stolen, taken from them once defeated —: then pick_up_item): ")
                    + string.Join(", ", carried.Select(i => $"{PlacedItemLabel(i)} — {i.Holder}")));
            if (visible.Count == 0 && carried.Count == 0 && here.Furnished)
                sb.AppendLine(l.Pick("Objets ici : aucun.", "Items here: none."));
            // The GM's view only: the spot of what is hidden, never the item (small models reveal what they know).
            var hidden = bounded ? here.Items.Where(i => i.Hidden).ToList() : [];
            if (hidden.Count > 0)
                sb.AppendLine(l.Pick(
                    "Caché ici (MJ seulement, n'en parle pas : le moteur révèle la trouvaille quand le personnage fouille au bon endroit ou réussit le test prévu) : ",
                    "Hidden here (GM only, do not mention it: the engine reveals the find when the character searches the right spot or succeeds at the planned check): ")
                    + string.Join(" ; ", hidden.Select(i => l.Pick("quelque chose ", "something ") + i.Spot + (i.CheckOnly ? l.Pick(" (test prévu)", " (planned check)") : ""))));
            if (bounded && here.Furnished)
                sb.AppendLine(l.Pick("Les objets notables de ce lieu sont ceux-là : n'en invente pas d'autres de valeur.", "These are the notable items of this place: do not invent other valuable ones."));
            var ancestors = world.Ancestors(here).ToList();
            if (ancestors.Count > 0)
                sb.AppendLine(l.Pick("Situé dans : ", "Located in: ") + string.Join(" > ", ancestors.Select(a => a.Name)));
            var nearby = world.Nearby(here).ToList();
            if (nearby.Count > 0)
            {
                sb.AppendLine(l.Pick("À proximité :", "Nearby:"));
                foreach (var (place, travel) in nearby)
                {
                    near.Add(place.Id);
                    var details = string.Join(", ", new[] { string.IsNullOrEmpty(travel) ? null : travel, place.Visited ? null : NotVisited(place, l),
                        place.Destroyed ? WorldActions.DestroyedLabel[l] : null, place.Light == LightLevel.Bright ? null : place.Light.Label()[l] }.OfType<string>());
                    var suffix = details.Length > 0 ? $" ({details})" : "";
                    sb.AppendLine($"- {place.Name}{suffix} : {place.Description}");
                }
            }
        }

        var named = world.Locations.Where(x => !near.Contains(x.Id) && mentioned.Contains(Fact.LocationSubject(x.Id))).ToList();
        if (named.Count > 0)
        {
            sb.AppendLine(l.Pick("Lieux évoqués dans la scène :", "Places named in the scene:"));
            foreach (var place in named)
            {
                near.Add(place.Id);
                var route = here is not null && world.Route(here, place) is { Count: > 0 } stages
                    ? l.Pick(" (par ", " (via ") + string.Join(" → ", stages.Select(s => s.Place.Name + (s.Travel.Length > 0 ? $" : {s.Travel}" : ""))) + ")"
                    : here is null ? "" : l.Pick(" (chemin inconnu)", " (no known way)");
                var details = (place.Visited ? "" : ", " + NotVisited(place, l)) + (place.Destroyed ? ", " + WorldActions.DestroyedLabel[l] : "");
                var secret = place.Secret is { } hidden ? l.Pick($" Secret (MJ) : {hidden}", $" Secret (GM): {hidden}") : "";
                sb.AppendLine($"- {place.Name}{route}{details} : {place.Description}{secret}");
            }
        }

        var others = world.Locations.Where(x => !near.Contains(x.Id) && x.Visited).Select(x => x.Name + Ruined(x, l)).ToList();
        if (others.Count > 0)
            Distant(l.Pick("Autres lieux connus : ", "Other known places: ") + Names([.. others.AsEnumerable().Reverse()]));
        var elsewhere = world.Locations.Where(x => !near.Contains(x.Id) && !x.Visited).Select(x => x.Name + Ruined(x, l) + (x.Known ? HeardOf(l) : "")).ToList();
        if (elsewhere.Count > 0)
            Distant(l.Pick("Autres lieux du monde (pas encore visités) : ", "Other places of the world (not visited yet): ") + Names(elsewhere));

        var party = world.Party.ToList();
        if (party.Count > 0)
            sb.AppendLine(l.Pick("Avec le personnage (le suivent partout) : ", "With the character (they follow everywhere): ") + string.Join(", ", party.Select(n => PartyName(n, l))));
        if (party.Any(n => n.Companion))
            sb.AppendLine(CompanionRule(l));

        bool Close(Npc n) => n.LocationId is not { } at || near.Contains(at) || mentioned.Contains(Fact.NpcSubject(n.Id));
        var allMet = world.Npcs.Where(n => n.Met).ToList();
        // Without a context every known NPC is described; with one, those elsewhere and not named are only listed.
        var met = context is null ? allMet : allMet.Where(Close).ToList();
        sb.AppendLine(l.Pick("PNJ connus :", "Known NPCs:") + (allMet.Count == 0 ? $" {none}" : ""));
        foreach (var npc in met)
            sb.AppendLine(DescribeNpc(world, npc, l, bounded));
        var away = allMet.Except(met)
            .Select(n => $"{n.Name} ({string.Join(", ", new[] { world.LocationById(n.LocationId)?.Name, n.Status == NpcStatus.Alive ? WorldActions.Label(n.Attitude)[l] : WorldActions.Label(n.Status)[l] }.OfType<string>())})")
            .ToList();
        if (away.Count > 0)
            Distant(l.Pick("Autres PNJ connus, ailleurs (détaillés quand on les nomme) : ", "Other known NPCs, elsewhere (detailed once named): ") + Names(away));

        var unmet = world.Npcs.Where(n => !n.Met).ToList();
        var present = unmet.Where(n => (n.Status == NpcStatus.Alive && n.LocationId is { } at && near.Contains(at)) || mentioned.Contains(Fact.NpcSubject(n.Id))).ToList();
        if (present.Count > 0)
        {
            sb.AppendLine(l.Pick(
                "PNJ du monde ici, à proximité ou évoqués, pas encore rencontrés (create_npc avec leur nom exact quand ils entrent en scène) :",
                "NPCs of the world here, nearby or named, not met yet (create_npc with their exact name when they come on stage):"));
            foreach (var npc in present)
                sb.AppendLine(DescribeNpc(world, npc, l, bounded));
        }
        var absent = unmet.Except(present)
            .Select(n => (n.Name, Details: new[] { world.LocationById(n.LocationId)?.Name, n.Status == NpcStatus.Alive ? null : WorldActions.Label(n.Status)[l],
                n.Known ? HeardOf(l).Trim(' ', '(', ')') : null }.OfType<string>().ToList()))
            .Select(n => n.Details.Count > 0 ? $"{n.Name} ({string.Join(", ", n.Details)})" : n.Name)
            .ToList();
        if (absent.Count > 0)
            Distant(l.Pick("Autres PNJ du monde : ", "Other NPCs of the world: ") + Names(absent));

        if (world.Factions.Count > 0)
        {
            sb.AppendLine(l.Pick("Factions :", "Factions:"));
            foreach (var faction in world.Factions)
            {
                var secret = faction.Secret is { } hidden ? l.Pick($" Secret (MJ) : {hidden}", $" Secret (GM): {hidden}") : "";
                sb.AppendLine($"- {faction.Name} : {faction.Description}{secret}{(world.ThreatsShown ? ThreatState(faction, l) : "")}");
            }
        }
        if (world.ThreatsShown && world.Standings.Count > 0)
        {
            sb.AppendLine(l.Pick("Ce que l'on sait du personnage (tenu par le moteur ; les gens réagissent en conséquence) :", "What the character is known for (kept by the engine; people react accordingly):"));
            foreach (var standing in world.Standings)
                sb.AppendLine($"- {standing.Name} : {standing.Level} ({standing.Value}/{standing.Max}){(standing.Description is { } about ? $". {about}" : "")}");
        }

        var closed = bounded ? world.Quests.Where(q => q.Status != QuestStatus.Active).ToList() : [];
        sb.AppendLine(l.Pick("Quêtes :", "Quests:") + (world.Quests.Count == 0 ? l.Pick(" aucune", " none") : world.Quests.Count == closed.Count ? l.Pick(" aucune en cours", " none in progress") : ""));
        foreach (var quest in world.Quests.Except(closed))
        {
            var notes = quest.Notes.Count > 0 ? $" — {string.Join(" ; ", quest.Notes)}" : "";
            sb.AppendLine($"- {quest.Title} [{WorldActions.Label(quest.Status)[l]}]{notes}");
        }
        if (closed.Count > 0)
            Distant(l.Pick("Quêtes closes : ", "Closed quests: ") + Names([.. closed.AsEnumerable().Reverse().Select(q => $"{q.Title} ({WorldActions.Label(q.Status)[l]})")]));

        // Facts: general ones, those about what is near or known (places nearby, NPCs described above, active quests) and those
        // of the current chapter in full; the others only by subject, they come back when their subject matters again.
        var relevant = new HashSet<string>(near.Select(Fact.LocationSubject), StringComparer.Ordinal);
        relevant.UnionWith(met.Concat(present).Select(n => Fact.NpcSubject(n.Id)));
        relevant.UnionWith(world.Quests.Where(q => q.Status == QuestStatus.Active).Select(q => Fact.QuestSubject(q.Id)));
        relevant.UnionWith(mentioned);
        var shown = world.Facts.Where(f => f.Subjects.Count == 0 || f.Subjects.Any(relevant.Contains) || (chapter > 0 && f.Chapter == chapter)).ToList();
        // Long games: the canon and the current chapter's facts in full, only the latest of the older chapters' facts
        // (the others are in the chronicle and the summaries, and come back through their subjects' count below).
        var older = shown.Where(f => f.Chapter > 0 && f.Chapter != chapter).ToList();
        List<Fact> dropped = bounded && older.Count > MaxOlderFacts ? older[..^MaxOlderFacts] : [];
        shown = [.. shown.Except(dropped)];
        if (shown.Count > 0)
        {
            sb.AppendLine(l.Pick("Faits établis :", "Established facts:"));
            foreach (var fact in shown)
            {
                var about = fact.Subjects.Select(world.SubjectName).OfType<string>().ToList();
                sb.AppendLine($"- {fact.Text}" + (about.Count > 0 ? $" [{string.Join(", ", about)}]" : ""));
            }
        }
        var distant = world.Facts.Except(shown).SelectMany(f => f.Subjects).Select(world.SubjectName).OfType<string>()
            .GroupBy(n => n).Select(g => $"{g.Key} ({g.Count()})").ToList();
        if (distant.Count > 0)
            Distant(l.Pick("Autres faits, sur des sujets éloignés (reviennent quand ils comptent à nouveau) : ", "Other facts, about distant subjects (shown again when they matter): ")
                + Names(distant));
        if (dropped.Count(f => f.Subjects.Count == 0) is > 0 and var general)
            Distant(l.Pick($"Et {general} faits généraux plus anciens (repris dans la chronique et les résumés).", $"And {general} older general facts (kept in the chronicle and the summaries)."));
        parts.Add(sb.ToString());
        return parts;
    }

    /// <summary>Words too common to tell a name apart ("le", "the", "sœur"…): a name is recognized by its other words.</summary>
    internal static readonly HashSet<string> CommonWords = new(StringComparer.Ordinal)
    {
        "le", "la", "les", "un", "une", "des", "du", "de", "au", "aux", "et", "the", "of", "and", "an",
        "soeur", "frere", "pere", "mere", "sister", "brother", "father", "mother", "maitre", "master", "dame", "lady", "sire", "sir",
        "vieux", "vieille", "old", "grand", "grande", "great", "petit", "petite", "little",
    };

    /// <summary>
    /// The subjects (<see cref="Fact"/>: NPCs, places, quests) named in <paramref name="texts"/>: a word of their name
    /// (3 letters or more, not a common word) appears there, case and accents ignored.
    /// </summary>
    public static HashSet<string> Mentioned(WorldState world, IEnumerable<string> texts) => new WorldNames(world).In(texts);

    /// <summary><see cref="Mentioned"/> for many texts: the names of the world are cut into words once.</summary>
    public sealed class WorldNames(WorldState world)
    {
        private readonly (string Subject, string[] Words)[] _names =
        [
            .. world.Npcs.Select(n => (Fact.NpcSubject(n.Id), Distinctive(n.Name))),
            .. world.Locations.Select(x => (Fact.LocationSubject(x.Id), Distinctive(x.Name))),
            .. world.Quests.Select(q => (Fact.QuestSubject(q.Id), Distinctive(q.Title))),
        ];

        private static string[] Distinctive(string name) => [.. TextKeys.Words(name).Where(w => w.Length >= 3 && !CommonWords.Contains(w))];

        /// <summary>The subjects named in <paramref name="texts"/>.</summary>
        public HashSet<string> In(IEnumerable<string> texts)
        {
            var words = texts.SelectMany(TextKeys.Words).ToHashSet(StringComparer.Ordinal);
            return [.. _names.Where(n => n.Words.Any(words.Contains)).Select(n => n.Subject)];
        }
    }

    public static string PlacedItemLabel(PlacedItem item) =>
        (item.Quantity > 1 ? $"{item.Name} ×{item.Quantity}" : item.Name) + (item.Spot is { } spot ? $" ({spot})" : "");

    /// <summary>An item lying here: one whose holder is dead lies on their body.</summary>
    public static string PlacedItemLabel(WorldState world, PlacedItem item, Language l) =>
        item.Holder is { } holder && world.FindNpc(holder) is { Status: NpcStatus.Dead } npc
            ? (item.Quantity > 1 ? $"{item.Name} ×{item.Quantity}" : item.Name) + l.Pick($" (sur le corps de {npc.Name})", $" (on {npc.Name}'s body)")
            : PlacedItemLabel(item);

    /// <summary>
    /// The item is carried by an NPC who is still alive (or not met yet), or gone missing with it: not lying here
    /// (<see cref="PlacedItem.Holder"/>).
    /// </summary>
    public static bool IsCarried(WorldState world, PlacedItem item) =>
        item.Holder is { } holder && world.FindNpc(holder) is not { Status: NpcStatus.Dead };

    /// <summary>
    /// For the end of the GM conversation: who goes along with the character, and the known NPCs named in
    /// <paramref name="context"/> who are not with them (small models bring back a companion sent away). Empty when there is neither.
    /// </summary>
    public static string Party(WorldState world, Language l, IReadOnlyList<string> context)
    {
        var party = world.Party.ToList();
        var mentioned = Mentioned(world, context);
        var away = world.Npcs
            .Where(n => n.Met && n.Status == NpcStatus.Alive && !n.Following && n.LocationId is { } at && at != world.CurrentLocationId
                && mentioned.Contains(Fact.NpcSubject(n.Id)))
            .Select(n => $"{n.Name} ({world.LocationById(n.LocationId)!.Name})")
            .ToList();
        if (party.Count == 0 && away.Count == 0)
            return "";
        // Where they are, too: a model told only "with the character" still left a companion behind at an earlier place.
        var here = world.CurrentLocation?.Name is { } place ? l.Pick($", ici ({place})", $", here ({place})") : "";
        var with = party.Count > 0
            ? l.Pick($"Avec le personnage{here} : {string.Join(", ", party.Select(n => PartyName(n, l)))}.", $"With the character{here}: {string.Join(", ", party.Select(n => PartyName(n, l)))}.")
            : l.Pick("Aucun PNJ n'accompagne le personnage.", "No NPC goes along with the character.");
        var absent = away.Count > 0
            ? l.Pick($" Pas ici (ni ne parlent ni n'agissent) : {string.Join(", ", away)}.", $" Not here (they neither speak nor act): {string.Join(", ", away)}.")
            : "";
        return with + absent;
    }

    /// <summary>An NPC of the party, "(compagnon)" for a companion of the player character, "(Torche allumée)" for a light it carries.</summary>
    private static string PartyName(Npc npc, Language l) =>
        (npc.Companion ? npc.Name + l.Pick(" (compagnon)", " (companion)") : npc.Name)
        + (npc.Light is { } light ? l.Pick($" ({light} allumée)", $" ({light}, lit)") : "");

    /// <summary>How the GM treats the player character's companions.</summary>
    public static string CompanionRule(Language l) => l.Pick(
        "Les compagnons du personnage le suivent toujours et combattent à ses côtés : leurs combats sont joués par le moteur (start_combat les inclut d'office, n'en fais pas des adversaires). Tu peux les faire parler, réagir et aider dans la narration, mais ils ne décident ni n'agissent à la place du joueur, ne le quittent pas et ne meurent pas hors des combats. Quand le joueur demande à un compagnon de faire quelque chose qui relève des règles (un test, un sort, un objet), émets l'action avec « by » = le nom du compagnon : ses compétences, sorts et objets sont utilisés ; « by » = le personnage pour ce que fait le personnage lui-même.",
        "The character's companions always follow them and fight at their side: their fights are played by the engine (start_combat includes them, never make them foes). You may have them speak, react and help in the narration, but they neither decide nor act for the player, never leave them and do not die outside fights. When the player asks a companion to do something the rules handle (a check, a spell, an item), emit the action with \"by\" = the companion's name: their skills, spells and items are used; \"by\" = the character for what the character does themselves.");

    /// <summary>A place of the world the character has not been to: whether they know of it (campaign glossary).</summary>
    private static string NotVisited(Location place, Language l) =>
        place.Known ? l.Pick("connu du personnage, pas encore visité", "known to the character, not visited yet") : l.Pick("pas encore visité", "not visited yet");

    /// <summary>An NPC or place not met or visited that the character has heard of.</summary>
    private static string HeardOf(Language l) => l.Pick(" (connu de nom)", " (known by name)");

    private static string Ruined(Location place, Language l) => place.Destroyed ? $" ({WorldActions.DestroyedLabel[l]})" : "";

    private static string Lit(LightLevel light, Language l) => light == LightLevel.Bright ? "" : $" ({light.Label()[l]})";

    private static string Names(IReadOnlyList<string> names) =>
        names.Count <= MaxListedNames ? string.Join(", ", names) : string.Join(", ", names.Take(MaxListedNames)) + ", …";

    /// <summary>
    /// What the GM is told of an NPC who would join the party (<see cref="Npc.RecruitClass"/>, a world's or an adventure's):
    /// recruit_companion with their class, their terms, their price.
    /// </summary>
    public static string RecruitOffer(string recruitClass, string? terms, GmAction? price, Language l) =>
        l.Pick($" Se joindrait au groupe comme compagnon si on le lui demande (recruit_companion, {recruitClass}){(terms is null ? "" : " : " + terms)}.",
            $" Would join the party as a companion if asked (recruit_companion, {recruitClass}){(terms is null ? "" : ": " + terms)}.")
        + HirePrice(price, l);

    /// <summary>
    /// A recruit's price (<see cref="Npc.RecruitCost"/>) for the GM: what the engine takes when they join; empty without a price.
    /// </summary>
    private static string HirePrice(GmAction? cost, Language l) => cost is not { } price ? "" : l.Pick(
        $" Prix de l'embauche : {ActionValues(price)}, pris par le moteur avec recruit_companion (n'ajoute aucune action pour le payer ; refusé si le personnage ne peut pas payer).",
        $" Price of the hire: {ActionValues(price)}, taken by the engine with recruit_companion (add no action to pay it; refused if the character cannot pay).");

    /// <summary>An action's values without its type ("10 gp"), when the rule system does not describe it.</summary>
    public static string ActionValues(GmAction action) => action.Arguments.ValueKind != global::System.Text.Json.JsonValueKind.Object ? ""
        : string.Join(" ", action.Arguments.EnumerateObject().Where(p => p.Name != "type")
            .Select(p => p.Value.ValueKind == global::System.Text.Json.JsonValueKind.String ? p.Value.GetString() : p.Value.GetRawText()));

    /// <summary>A merchant's stock and services for the GM (<see cref="Npc.Shop"/>): sold and bought with buy_item, sell_item and buy_service.</summary>
    public static string ShopOffer(NpcShop shop, Language l)
    {
        var stock = shop.Stock.Where(s => s.Quantity is null or > 0)
            .Select(s => (s.Label ?? s.Item) + (s.Quantity is { } left ? l.Pick($" ×{left}", $" ×{left}") : "")).ToList();
        var sells = shop.Stock.Count == 0 ? l.Pick(" Rend des services contre paiement", " Provides services for pay")
            : stock.Count == 0 ? l.Pick(" Marchand : plus rien à vendre", " Merchant: nothing left to sell")
            : l.Pick($" Marchand, vend : {string.Join(", ", stock)}", $" Merchant, sells: {string.Join(", ", stock)}");
        var paid = shop.Offers.Count == 0 ? ""
            : l.Pick($" ; services (buy_service) : {string.Join(", ", shop.Offers.Select(o => o.Label ?? o.Service))}", $"; services (buy_service): {string.Join(", ", shop.Offers.Select(o => o.Label ?? o.Service))}");
        var services = shop.Services is { Length: > 0 } offered ? l.Pick($" ; autres services : {offered}", $"; other services: {offered}") : "";
        return sells + paid + services + (shop.Stock.Count == 0 ? l.Pick(" (le moteur compte l'argent).", " (the engine counts the money).")
            : l.Pick(" (achats et ventes par buy_item et sell_item, le moteur compte l'argent).", " (purchases and sales through buy_item and sell_item, the engine counts the money)."));
    }

    /// <summary>A faction's threat and the character's reputation with it, for the GM (option threats).</summary>
    private static string ThreatState(Faction faction, Language l)
    {
        var reputation = l.Pick($" Réputation du personnage : {Threat.ReputationLabel(faction.Reputation)[l]}.", $" The character's reputation: {Threat.ReputationLabel(faction.Reputation)[l]}.");
        if (faction.Threat is not { Ended: false } threat)
            return reputation;
        var state = threat.Done
            ? l.Pick($" Menace (MJ) : {threat.Name}, but atteint.", $" Threat (GM): {threat.Name}, goal reached.")
            : l.Pick($" Menace (MJ) : {threat.Name}, étape {threat.Reached}/{threat.Steps.Count} atteinte{(threat.Reached > 0 ? $" ({threat.Steps[threat.Reached - 1]})" : "")}, prochaine : {threat.Steps[threat.Reached]}.",
                $" Threat (GM): {threat.Name}, step {threat.Reached}/{threat.Steps.Count} reached{(threat.Reached > 0 ? $" ({threat.Steps[threat.Reached - 1]})" : "")}, next: {threat.Steps[threat.Reached]}.");
        return state + reputation;
    }

    /// <summary>One NPC in detail: state, attitude, where seen, description, notes, factions, secret, ties, what they know and told.</summary>
    /// <param name="bounded">Only the latest <see cref="MaxNpcLines"/> notes and things known (the GM prompt of a long game).</param>
    public static string DescribeNpc(WorldState world, Npc npc, Language l, bool bounded = false)
    {
        var where = world.LocationById(npc.LocationId)?.Name;
        IEnumerable<string> Latest(List<string> lines) => bounded ? lines.TakeLast(MaxNpcLines) : lines;
        var notes = npc.Notes.Count > 0 ? $" ({string.Join(" ; ", Latest(npc.Notes))})" : "";
        var position = npc.Companion && npc.Status == NpcStatus.Alive ? l.Pick(", compagnon du personnage", ", the character's companion")
            : npc.Following && npc.Status == NpcStatus.Alive ? l.Pick(", avec le personnage", ", with the character")
            : where is null ? ""
            : npc.Met && npc.LocationId == world.CurrentLocationId && npc.Status == NpcStatus.Alive ? l.Pick($", ici : {where}", $", here: {where}")
            : npc.Met ? l.Pick($", vu à : {where}", $", last seen at: {where}")
            : $", {where}";
        if (!npc.Met && npc.Known)
            position += ", " + HeardOf(l).Trim(' ', '(', ')');
        var status = npc.Status == NpcStatus.Alive ? "" : $"{WorldActions.Label(npc.Status)[l]}, ";
        // With the threats option, the character's reputation with the NPC's factions colours how they receive them.
        var factions = npc.Factions.Select(f => world.Factions.FirstOrDefault(x => x.Id == f)).OfType<Faction>()
            .Select(f => world.ThreatsShown && f.Reputation != 0 ? $"{f.Name} ({l.Pick("réputation", "reputation")} : {Threat.ReputationLabel(f.Reputation)[l]})" : f.Name).ToList();
        var member = factions.Count > 0 ? l.Pick($" Membre de : {string.Join(", ", factions)}.", $" Member of: {string.Join(", ", factions)}.") : "";
        var secret = npc.Secret is { } hidden ? l.Pick($" Secret (MJ) : {hidden}", $" Secret (GM): {hidden}") : "";
        var recruit = npc.RecruitClass is { } recruitClass && !npc.Companion && npc.Status == NpcStatus.Alive
            ? RecruitOffer(recruitClass, npc.RecruitTerms, npc.RecruitCost, l)
            : "";
        var shop = npc.Shop is { } trade && npc.Status == NpcStatus.Alive ? ShopOffer(trade, l) : "";
        var sb = new StringBuilder($"- {npc.Name} [{status}{WorldActions.Label(npc.Attitude)[l]}{position}] : {npc.Description}{recruit}{shop}{notes}{member}{secret}");
        var relations = npc.Relations.Select(r => world.Npcs.FirstOrDefault(n => n.Id == r.Npc) is { } other ? $"{other.Name} ({r.Relation})" : null).OfType<string>().ToList();
        if (relations.Count > 0)
            sb.Append(l.Pick(" Liens : ", " Ties: ") + string.Join(", ", relations) + ".");
        if (npc.Knows.Count > 0)
            sb.Append(l.Pick(" Sait : ", " Knows: ") + string.Join(" ; ", Latest(npc.Knows).Select(k => k.TrimEnd('.'))) + ".");
        if (npc.Told.Count > 0)
        {
            var told = npc.Told.TakeLast(WorldActions.MaxToldShown).Select(t => t.Text.TrimEnd('.') + (t.Scene > 0 ? l.Pick($" (scène {t.Scene})", $" (scene {t.Scene})") : ""));
            sb.Append(l.Pick(" A déjà dit au personnage (s'en souvient, ne le contredit pas) : ", " Already told the character (remembers it, does not contradict it): ")
                + string.Join(" ; ", told) + ".");
        }
        return sb.ToString();
    }

    /// <summary>The world and campaign of the game for the GM (tone, history, the campaign's hook and secret background); empty without a world.</summary>
    public static string DescribeSetting(GameSession session)
    {
        if (session.Setting?.World is not { } world)
            return "";
        var l = session.Language;
        var sb = new StringBuilder();
        sb.AppendLine(l.Pick($"## Cadre : {world.Title[l]}", $"## Setting: {world.Title[l]}"));
        sb.AppendLine(world.Description[l]);
        if (session.Setting.Campaign is { } campaign)
        {
            sb.AppendLine(l.Pick($"Campagne : {campaign.Title[l]}", $"Campaign: {campaign.Title[l]}"));
            if (campaign.Hook is { } hook)
                sb.AppendLine(l.Pick("Accroche : ", "Hook: ") + hook[l]);
            if (campaign.Background is { } background)
                sb.AppendLine(l.Pick("Vérité cachée (MJ seulement : le personnage l'ignore ; n'en révèle rien, pas même un nom, tant que l'aventure en cours ne le prévoit pas) : ",
                    "Hidden truth (GM only: the character does not know it; reveal nothing of it, not even a name, until the current adventure says so): ") + background[l]);
            if (campaign is { OpenWorld: not null, Goals.Count: > 0 })
            {
                sb.AppendLine(l.Pick("Buts de la campagne (le moteur en suit l'avancée ; un but secret ne se dit pas au joueur) :", "Goals of the campaign (the engine follows their progress; a secret goal is not told to the player):"));
                foreach (var goal in campaign.Goals)
                {
                    var state = session.Goals.Reached.Contains(goal.Id) ? l.Pick("atteint", "reached") : session.Goals.Lost.Contains(goal.Id) ? l.Pick("hors d'atteinte", "out of reach")
                        : goal.Hidden ? l.Pick("à venir, secret", "ahead, secret") : l.Pick("à venir", "ahead");
                    sb.AppendLine($"- {goal.Title[l]} ({(goal.Final ? l.Pick("but final, ", "final goal, ") : "")}{state}) : {goal.Summary[l]}");
                }
                if (session.Goals.Told)
                    sb.AppendLine(l.Pick("La campagne est terminée et son épilogue raconté : la partie continue librement.", "The campaign is over and its epilogue told: the game goes on freely."));
            }
            if (campaign.Adventures.Count > 1)
            {
                var current = session.Adventure?.AdventureId;
                var titles = campaign.Adventures.Select((id, index) =>
                {
                    var title = session.Setting.FindAdventure(id)?.Title[l] ?? id;
                    var state = session.CompletedAdventures.Contains(id) ? l.Pick("terminée", "completed")
                        : id == current ? l.Pick("en cours", "in progress")
                        : l.Pick("à venir", "upcoming");
                    return $"{index + 1}. {title} ({state})";
                });
                sb.AppendLine(l.Pick("Aventures de la campagne : ", "Adventures of the campaign: ") + string.Join(" ; ", titles));
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// The story so far, bounded (<see cref="StoryMemory"/>): the chronicle of the oldest chapters, the latest chapter
    /// summaries, the digest of the current chapter's oldest scenes, its latest scene summaries, then the past scenes
    /// about <paramref name="subjects"/> (what the current scene is about) whose summary is not shown otherwise.
    /// </summary>
    public static string DescribeStory(GameSession session, Language l, IReadOnlySet<string>? subjects = null) => StoryParts(session, l, subjects).Text();

    /// <summary><see cref="DescribeStory"/> in parts: the sections <see cref="PromptBudget.Chronicle"/>, <see cref="PromptBudget.Scenes"/> and <see cref="PromptBudget.Memories"/>.</summary>
    private static PromptParts StoryParts(GameSession session, Language l, IReadOnlySet<string>? subjects)
    {
        var parts = new PromptParts();
        string Line(string text) => text + Environment.NewLine;
        var story = session.Story;
        if (session.Premise is { } premise)
            parts.Add(Line(l.Pick("Point de départ voulu par le joueur : ", "Starting point chosen by the player: ") + premise));

        if (story.Chronicle is { } chronicle)
            parts.Add(Line(l.Pick($"Chronique des chapitres 1 à {story.ChronicledChapters} : ", $"Chronicle of chapters 1 to {story.ChronicledChapters}: ") + chronicle), PromptBudget.Chronicle);
        foreach (var chapter in StoryMemory.ShownChapters(story))
            parts.Add(Line(l.Pick($"Chapitre {chapter.Number} « {chapter.Title} » : ", $"Chapter {chapter.Number} \"{chapter.Title}\": ") + chapter.Summary), PromptBudget.Chronicle);

        var current = story.CurrentChapter;
        if (current.Digest is { } digest)
            parts.Add(Line(l.Pick("Début du chapitre en cours : ", "Start of the current chapter: ") + digest), PromptBudget.Scenes);
        foreach (var scene in StoryMemory.ShownScenes(current))
            parts.Add(Line(l.Pick($"Scène {scene.Number} « {scene.Title} » : ", $"Scene {scene.Number} \"{scene.Title}\": ") + scene.Summary), PromptBudget.Scenes);

        var recalled = subjects is null ? [] : StoryMemory.Recall(story, session.World, subjects);
        if (recalled.Count > 0)
        {
            parts.Add(Line(l.Pick(
                "Souvenirs (scènes passées liées au lieu ou aux personnages de la scène en cours ; ce qui s'y est passé reste vrai) :",
                "Memories (past scenes about the place or the characters of the current scene; what happened there still holds):")), PromptBudget.Memories);
            foreach (var (chapter, scene) in recalled)
                parts.Add(Line(l.Pick($"- Scène {scene.Number} « {scene.Title} » (chapitre {chapter.Number}) : ", $"- Scene {scene.Number} \"{scene.Title}\" (chapter {chapter.Number}): ") + scene.Summary), PromptBudget.Memories);
        }
        return parts;
    }

    public static string Opening(GameSession session)
    {
        var l = session.Language;
        if (session.World.CurrentLocation is { } start)
            return l.Pick(
                $"{EngineTag(l)} La partie commence à : {start.Name}. Présente la situation de départ du personnage (lieu, ambiance, premier enjeu), puis arrête-toi là où le joueur doit agir (sans le lui dire).",
                $"{EngineTag(l)} The game begins at: {start.Name}. Present the character's starting situation (place, mood, first stake), then stop where the player has to act (without telling them so).");
        return l.Pick(
            $"{EngineTag(l)} La partie commence. Présente la situation de départ du personnage (lieu, ambiance, premier enjeu), utilise change_location pour le lieu de départ, puis arrête-toi là où le joueur doit agir (sans le lui dire).",
            $"{EngineTag(l)} The game begins. Present the character's starting situation (place, mood, first stake), use change_location for the starting place, then stop where the player has to act (without telling them so).");
    }

    /// <summary>The "suggestions" field of the answer (<see cref="GmResponse.Suggestions"/>).</summary>
    private static string SuggestionRule(Language l) => l.Pick(
        $"- « suggestions » : {GmResponse.MaxSuggestions - 1} ou {GmResponse.MaxSuggestions} actions courtes que le joueur pourrait tenter ensuite, à l'infinitif (« examiner l'autel », « interroger le bailli »), variées, sans en raconter l'issue ni révéler de secret ; rien de ce qui est dans « remaining ». Liste vide quand tu demandes un jet ou qu'un combat commence. Ce ne sont que des idées : le joueur reste libre.",
        $"- \"suggestions\": {GmResponse.MaxSuggestions - 1} or {GmResponse.MaxSuggestions} short actions the player could try next (\"examine the altar\", \"question the reeve\"), varied, without narrating their outcome or revealing a secret; nothing already in \"remaining\". Empty list when you request a roll or a fight starts. They are only ideas: the player stays free.");

    /// <summary>Short reminder appended to the last message: small models follow recent instructions better than the system prompt.</summary>
    /// <param name="suggestions">The answer has a "suggestions" field.</param>
    public static string Reminder(Language l, string characterName, bool suggestions = false) => l.Pick(
        $"{EngineTag(l)} Rappel : narration à la deuxième personne (« vous »), sans décider à la place de {characterName} ; un jet seulement pour une action annoncée par le joueur ; « roll » = ce que cette réponse demande (jet ou combat : narration courte, sans l'issue) ; tout objet, argent ou PX gagné ou perdu passe par une action ; « intents » = chaque chose que tente le joueur dans son dernier message (ses mots, chacune traitée par une action ou un jet), « remaining » = celles qui attendent un jet, un combat ou une autre scène{(suggestions ? " ; « suggestions » = idées d'actions suivantes, sans issue" : "")} ; réponse en JSON.",
        $"{EngineTag(l)} Reminder: second-person narration (\"you\"), never deciding for {characterName}; a roll only for an action the player declared; \"roll\" = what this answer requests (roll or fight: short narration, without the outcome); every item, money or XP gained or lost goes through an action; \"intents\" = each thing the player attempts in their last message (their words, each handled by an action or a roll), \"remaining\" = those waiting for a roll, a fight or another scene{(suggestions ? "; \"suggestions\" = ideas for next actions, without outcome" : "")}; answer in JSON.");

    /// <summary>
    /// The suggestions of the previous answer, in the reminder: small models offered the same ones again and again, reworded,
    /// and the automatic player went round in circles.
    /// </summary>
    public static string PreviousSuggestions(Language l, IReadOnlyList<string> previous)
    {
        var list = string.Join(", ", previous.Select(s => l.Pick($"« {s} »", $"\"{s}\"")));
        return l.Pick(
            $"Tes suggestions précédentes : {list} ; propose des pistes nouvelles, nées de ce qui vient de se passer (pas les mêmes reformulées).",
            $"Your previous suggestions: {list}; offer new leads, born of what just happened (not the same ones reworded).");
    }

    /// <summary>
    /// The game's hour, repeated in the reminder: models describe the sky from habit (a sunset at the first scene, a morning
    /// after dusk) while the hour stays deep in the world section of the system prompt.
    /// </summary>
    public static string TimeReminder(Language l, long time) => l.Pick(
        $"Moment : {World.GameTime.Describe(time)[l]} ; le ciel, la lumière du jour et ce que font les gens suivent cette heure (le temps n'avance que par les durées : fin de scène, repos, trajets).",
        $"Time: {World.GameTime.Describe(time)[l]}; the sky, daylight and what people are doing follow this hour (time only moves on through durations: end of scene, rests, journeys).");

    /// <summary>Shown to the player when the GM leaves part of their input for later (<see cref="GmResponse.Remaining"/>).</summary>
    public static LocalizedText Deferred(IReadOnlyList<string> remaining) => LocalizedText.Create(l => l.Pick(
        $"Le MJ s'arrête ici. Reste : {string.Join(" ; ", remaining.Select(r => $"« {r} »"))}.",
        $"The GM stops here. Left for later: {string.Join("; ", remaining.Select(r => $"\"{r}\""))}."));

    /// <summary>For the GM, at the start of a new adventure scene: what the player still wanted to do.</summary>
    public static string StillWanted(Language l, IReadOnlyList<string> remaining) => l.Pick(
        $" Le joueur voulait aussi (pas encore traité) : {string.Join(" ; ", remaining)}.",
        $" The player also wanted (not handled yet): {string.Join("; ", remaining)}.");

    /// <summary>
    /// Opens the scene that follows one cut for its length (<see cref="GameEngineOptions.MaxSceneEntries"/>): the action goes
    /// on where it was, from its last exchange, and the place recorded by the engine is named so a move the GM narrated
    /// without <c>change_location</c> can be caught up.
    /// </summary>
    public static string SceneCarryOver(Language l, string? lastInput, string? lastNarration, string? place)
    {
        var sb = new StringBuilder(l.Pick(
            $"{EngineTag(l)} La scène précédente, devenue trop longue, vient d'être résumée ; l'action continue exactement où elle en était, sans ellipse ni retour en arrière.",
            $"{EngineTag(l)} The previous scene grew too long and was just summarized; the action goes on exactly where it was, without a time skip or going back."));
        if (!string.IsNullOrWhiteSpace(lastInput))
            sb.Append(l.Pick($"\nDernière demande du joueur : « {lastInput.Trim()} »", $"\nThe player's last request: \"{lastInput.Trim()}\""));
        if (!string.IsNullOrWhiteSpace(lastNarration))
            sb.Append(l.Pick($"\nTa dernière narration : « {lastNarration.Trim()} »", $"\nYour last narration: \"{lastNarration.Trim()}\""));
        if (!string.IsNullOrWhiteSpace(place))
            sb.Append(l.Pick(
                $"\nLieu enregistré par le moteur : {place}. Si ta narration a emmené le personnage ailleurs, enregistre ce déplacement (change_location ou travel) dans ta prochaine réponse.",
                $"\nPlace recorded by the engine: {place}. If your narration took the character elsewhere, record that move (change_location or travel) in your next answer."));
        return sb.ToString();
    }

    /// <param name="refused">Actions are refused: the narration has to change with them. Told only of the action, Qwen4 35B A3B took it
    /// out and had the chalice the character never owned "hang at your belt" for three turns (2026-12-28).</param>
    public static string Correction(Language l, IEnumerable<string> errors, bool refused = false) => l.Pick(
        $"{EngineTag(l)} Réponse refusée :\n- {string.Join("\n- ", errors)}\n{(refused ? "Corrige l'action si elle peut l'être. Sinon elle n'a pas lieu et n'est pas vraie dans l'histoire (un objet que le personnage ne possède pas, il ne l'a pas sur lui) : change aussi la narration, qui montre en quelques mots ce qui l'empêche. " : "")}Renvoie la réponse complète corrigée, au format JSON demandé.",
        $"{EngineTag(l)} Answer rejected:\n- {string.Join("\n- ", errors)}\n{(refused ? "Correct the action if it can be. Otherwise it does not happen and is not true in the story (an item the character does not own is not on them): change the narration too, showing in a few words what prevents it. " : "")}Send the whole corrected answer, in the required JSON format.");

    /// <summary>The last try still asks for what the engine refuses: the narration alone, without it.</summary>
    public static string WithoutRefused(Language l, IEnumerable<string> refusals) => l.Pick(
        $"{EngineTag(l)} Le moteur refuse et n'applique pas :\n- {string.Join("\n- ", refusals)}\nCela n'a donc pas lieu. Récris seulement la narration de ta dernière réponse sans cela : montre en quelques mots ce qui l'empêche ou pourquoi le personnage y renonce, garde le reste ; réponse en JSON.",
        $"{EngineTag(l)} The engine refuses and does not apply:\n- {string.Join("\n- ", refusals)}\nSo it does not happen. Write only the narration of your last answer again without it: show in a few words what prevents it or why the character gives it up, keep the rest; answer in JSON.");

    public static string Results(Language l, IEnumerable<string> lines) =>
        $"{EngineTag(l)} " + string.Join("\n", lines);

    /// <summary>
    /// The answer left "suggestions" empty while the player is about to act: asked for alone. Seen on a journey ("set off for
    /// Brumelac"), the only answer of the game without any.
    /// </summary>
    public static string MissingSuggestions(Language l) => l.Pick(
        $"{EngineTag(l)} C'est au joueur d'agir et ta dernière réponse ne lui suggère rien. Réponds seulement avec « suggestions » : {GmResponse.MaxSuggestions - 1} ou {GmResponse.MaxSuggestions} actions courtes qu'il pourrait tenter maintenant, là où se trouve le personnage (après un trajet : au lieu d'arrivée), à l'infinitif, variées, sans issue ni secret ; réponse en JSON.",
        $"{EngineTag(l)} It is the player's turn to act and your last answer suggests nothing. Answer with \"suggestions\" only: {GmResponse.MaxSuggestions - 1} or {GmResponse.MaxSuggestions} short actions they could try now, where the character is (after a journey: at the place of arrival), varied, without outcome or secret; answer in JSON.");

    /// <summary>
    /// The answer did something (a journey, the end of the scene) without a word of narration: the GM tells it. Qwen4 answered
    /// "set off for Brumelac" with travel and end_scene only: the player saw the scene change and nothing else.
    /// </summary>
    public static string SilentAnswer(Language l) => l.Pick(
        $"{EngineTag(l)} Ta dernière réponse n'avait pas de narration : le joueur n'a rien lu. Ses actions acceptées sont déjà appliquées. Raconte maintenant ce qui suit le dernier message du joueur, selon ce que dit le moteur : le trajet et l'arrivée s'il y a eu un déplacement, le lieu où se trouve le personnage, ce qu'il y perçoit.",
        $"{EngineTag(l)} Your last answer had no narration: the player read nothing. Its accepted actions are already applied. Narrate now what follows the player's last message, according to what the engine says: the way and the arrival if there was a move, the place where the character is, what they perceive there.");

    /// <param name="intents">What the player had announced (the intents of the answer that requested the rolls): the GM
    /// handles what comes after the rolls, or leaves it for later, instead of narrating it without its actions.</param>
    /// <param name="done">What was already applied for the same message of the player: done again or undone after the roll by small
    /// models (a book left on the table taken back at once, a second spell slot spent).</param>
    public static string RollResults(Language l, IEnumerable<string> lines, IReadOnlyList<string>? intents = null, IReadOnlyList<string>? done = null)
    {
        var applied = done is { Count: > 0 }
            ? l.Pick($"\nDéjà appliqué pour ce message du joueur, à ne refaire ni défaire : {string.Join(" ; ", done.Select(d => d.Replace('\n', ' ').TrimEnd('.')))}.",
                $"\nAlready applied for this message of the player, to be neither done again nor undone: {string.Join("; ", done.Select(d => d.Replace('\n', ' ').TrimEnd('.')))}.")
            : "";
        var announced = intents is { Count: > 1 }
            ? l.Pick(
                $"\nLe joueur avait annoncé : {string.Join(" ; ", intents)}. Reprends ces intentions dans « intents » ; si l'issue le permet, traite ce qui suit le jet avec ses actions (un départ vers une autre scène passe par le champ scene), sinon mets-le dans « remaining ». Ne raconte pas ce que tu ne traites pas.",
                $"\nThe player had announced: {string.Join("; ", intents)}. Repeat these intents in \"intents\"; if the outcome allows it, handle what comes after the roll with its actions (leaving for another scene goes through the scene field), otherwise put it in \"remaining\". Do not narrate what you do not handle.")
            : "";
        return l.Pick(
            $"{EngineTag(l)} Résultat des jets :\n{string.Join("\n", lines)}\nRaconte la suite en fonction de ces résultats.{applied}{announced}",
            $"{EngineTag(l)} Roll results:\n{string.Join("\n", lines)}\nNarrate what happens according to these results.{applied}{announced}");
    }

    /// <summary>Decisive moments of a fight in progress, for a short narration without actions.</summary>
    public static string EncounterHighlights(Language l, IEnumerable<string> highlights) => l.Pick(
        $"{EngineTag(l)} Combat en cours (résolu par le moteur). Moment décisif :\n- {string.Join("\n- ", highlights)}\nRaconte ce moment en une à trois phrases vivantes, sans changer les résultats ni décrire la suite : le combat continue.",
        $"{EngineTag(l)} Fight in progress (resolved by the engine). Decisive moment:\n- {string.Join("\n- ", highlights)}\nNarrate this moment in one to three vivid sentences, without changing the results or describing what comes next: the fight goes on.");

    /// <summary>
    /// Medium quality (<see cref="GmQuality.Medium"/>), after <see cref="HighlightReminder"/>: Claude Haiku had the wrong member
    /// hit, another weapon, a foe "dead" before the engine said so.
    /// </summary>
    public static string HighlightFaithful(Language l) => l.Pick(
        "Seulement ce que dit le moteur : qui agit sur qui, avec quelle arme ou quel sort, les dégâts, qui tombe ; aucun coup, blessure, mort ou détail de règles de plus, ni d'avance sur la suite.",
        "Only what the engine says: who acts on whom, with which weapon or spell, the damage, who falls; no extra blow, wound, death or rules detail, nor any step ahead.");

    /// <summary>
    /// Medium quality, in the reminder: every model of the bench decided gestures, words and feelings of the character (judge's
    /// "agency" 3 to 3.6), and Claude Haiku repeated its own images from one answer to the next.
    /// </summary>
    public static string Freedom(Language l, string characterName) => l.Pick(
        $"Liberté du joueur : raconte de {characterName} seulement ce que le joueur a annoncé ; aucun geste, parole, pensée, sentiment, promesse ou décision de plus (ni « vous comprenez que… ») : le monde et les PNJ réagissent, le joueur décide. Ne reprends pas les images et formules de tes narrations précédentes.",
        $"Player's freedom: narrate of {characterName} only what the player declared; no extra gesture, word, thought, feeling, promise or decision (nor \"you realize that…\"): the world and the NPCs react, the player decides. Do not reuse the images and phrases of your previous narrations.");

    /// <summary>
    /// Medium quality, in the reminder: who the NPCs following the character are and the state they were left in (Claude Haiku
    /// made a boy of fifteen ten years old, "still tied up" after he was freed). Empty without such an NPC.
    /// </summary>
    public static string PartyStates(WorldState world, Language l)
    {
        var followers = world.Party.Where(n => !n.Companion).ToList();
        if (followers.Count == 0)
            return "";
        var states = followers.Select(n => $"{n.Name} — {n.Description.TrimEnd('.')}" + (n.Notes.Count > 0 ? $" ; {string.Join(" ; ", n.Notes.TakeLast(2).Select(t => t.TrimEnd('.')))}" : ""));
        return PartyStates(l, string.Join(" | ", states));
    }

    public static string PartyStates(Language l, string states) => l.Pick(
        $"PNJ avec le personnage, tels qu'ils sont (âge, état : ne le contredis pas ; un changement d'état — délié, blessé, soigné, rassuré — se note avec update_npc, champ « note ») : {states}.",
        $"NPCs with the character, as they are (age, state: do not contradict it; a change of state — untied, wounded, healed, reassured — is recorded with update_npc, \"note\" field): {states}.");

    /// <summary>Replaces <see cref="Reminder"/> when the GM only narrates a moment of an encounter.</summary>
    public static string HighlightReminder(Language l) => l.Pick(
        $"{EngineTag(l)} Rappel : seulement une courte narration à la deuxième personne (« vous »), « actions » vide ; réponse en JSON.",
        $"{EngineTag(l)} Reminder: only a short second-person narration (\"you\"), empty \"actions\"; answer in JSON.");

    /// <summary>
    /// The fight has just started: what happens between the player's last words and their first turn. Without it the fight
    /// opened silently (the answer that starts it loses its narration), and a player who announced an arrow saw the wolf bite
    /// first with no word of it.
    /// </summary>
    /// <param name="lines">The engine's lines up to the player's first turn (Initiative, the turns of those who act first).</param>
    public static string EncounterOpening(Language l, IEnumerable<string> lines) => l.Pick(
        $"{EngineTag(l)} Le combat commence (résolu par le moteur). Jusqu'au premier tour du joueur :\n{string.Join("\n", lines)}\nRaconte en une à trois phrases ce qui se passe entre ce que le joueur vient d'annoncer et le moment où il peut agir : qui réagit le plus vite (l'ordre d'Initiative) et ce que font ceux qui agissent avant lui, seulement ce que dit le moteur ; si un adversaire agit avant le personnage, celui-ci est pris de vitesse. Ne raconte ni l'action annoncée ni son résultat : le joueur la jouera à son tour. Le combat continue.",
        $"{EngineTag(l)} The fight starts (resolved by the engine). Up to the player's first turn:\n{string.Join("\n", lines)}\nNarrate in one to three sentences what happens between what the player just announced and the moment they can act: who reacts fastest (the Initiative order) and what those acting before them do, only what the engine says; if a foe acts before the character, the character is caught off guard. Narrate neither the announced action nor its result: the player will play it on their turn. The fight goes on.");

    /// <param name="highlights">Decisive moments of the last exchange, not narrated yet.</param>
    /// <param name="course">The engine's lines of the whole fight (the last ones when it was long), <paramref name="omitted"/> left out before them.</param>
    public static string EncounterOver(Language l, string report, IReadOnlyList<string> highlights, IReadOnlyList<string> course, int omitted = 0)
    {
        var told = course.Count > 0
            ? l.Pick("\nDéroulé du combat", "\nCourse of the fight")
                + (omitted > 0 ? l.Pick($" ({omitted} lignes plus anciennes omises)", $" ({omitted} older lines left out)") : "")
                + l.Pick(" :\n", ":\n") + string.Join("\n", course)
            : "";
        var last = highlights.Count > 0
            ? l.Pick("\nDerniers moments décisifs :\n- ", "\nLast decisive moments:\n- ") + string.Join("\n- ", highlights)
            : "";
        return EncounterOver(l, report + told + last);
    }

    /// <summary>
    /// The weapons and spells are those the engine reports: a player who announced a bow shot, then killed the wolf with a
    /// scimitar once it was in melee, was told of an arrow in its throat.
    /// </summary>
    public static string EncounterOver(Language l, string report) => l.Pick(
        $"{EngineTag(l)} Le combat est terminé (résolu par le moteur).\n{report}\nRaconte l'issue du combat et ses conséquences immédiates à partir de ce compte rendu, sans changer les résultats : les armes, sorts et coups sont ceux du moteur, pas ceux que le joueur avait annoncés avant le combat. Puis laisse le joueur décider de la suite.",
        $"{EngineTag(l)} The fight is over (resolved by the engine).\n{report}\nNarrate the outcome of the fight and its immediate consequences from this report, without changing the results: the weapons, spells and blows are the engine's, not those the player announced before the fight. Then let the player decide what to do next.");

    /// <summary>The fight killed the player character: the GM narrates the end, the game is over.</summary>
    public static string CharacterDied(Language l, string report, string characterName) => l.Pick(
        $"{EngineTag(l)} Le combat est terminé (résolu par le moteur).\n{report}\nLe personnage du joueur, {characterName}, a succombé : la partie est terminée. Raconte sa fin en un court épilogue (ce que devient ce que le personnage laisse derrière lui, et ceux qu'il voulait aider), sans le ramener à la vie ni proposer de suite.",
        $"{EngineTag(l)} The fight is over (resolved by the engine).\n{report}\n{characterName} is dead: the game is over. Narrate their end in a short epilogue (what becomes of what they leave behind and of those they wanted to help), without bringing them back to life or offering a sequel.");

    public static string SummarizerSystem(Language l) => l.Pick(
        "Tu résumes des extraits d'une partie de jeu de rôle. Écris en français, au passé, à la troisième personne, en 3 à 6 phrases. Conserve les noms propres, les lieux, les objets obtenus ou perdus, les indices, les décisions du personnage et les résultats importants. Pas d'introduction ni de commentaire : seulement le résumé.",
        "You summarize excerpts of a roleplaying game. Write in English, in the past tense, in the third person, in 3 to 6 sentences. Keep proper names, places, items gained or lost, clues, the character's decisions and important outcomes. No introduction or comment: only the summary.");

    public static string SceneToSummarize(Language l, Scene scene, string characterName)
    {
        var sb = new StringBuilder(l.Pick("Scène à résumer :\n", "Scene to summarize:\n"));
        foreach (var entry in scene.Transcript)
        {
            switch (entry.Role)
            {
                case TranscriptRole.Player:
                    sb.AppendLine($"{characterName} ({l.Pick("joueur", "player")}) : {entry.Content}");
                    break;
                case TranscriptRole.GameMaster:
                    var narration = GmResponse.TryParse(entry.Content, out var response, out _) ? response.Narration : entry.Content;
                    sb.AppendLine($"{l.Pick("MJ", "GM")} : {narration}");
                    break;
                case TranscriptRole.Engine:
                    sb.AppendLine(entry.Content);
                    break;
            }
        }
        return sb.ToString();
    }

    public static string ChapterToSummarize(Language l, Chapter chapter)
    {
        var sb = new StringBuilder(l.Pick("Résumés des scènes du chapitre, à condenser en un résumé du chapitre :\n", "Summaries of the chapter's scenes, to condense into a chapter summary:\n"));
        if (chapter.Digest is { } digest)
            sb.AppendLine(l.Pick("- Début du chapitre : ", "- Start of the chapter: ") + digest);
        foreach (var scene in StoryMemory.ShownScenes(chapter))
            sb.AppendLine($"- {scene.Title} : {scene.Summary}");
        return sb.ToString();
    }

    /// <summary>System prompt of the summarizer when it folds old summaries into one (<see cref="StoryMemory"/>).</summary>
    public static string CondenseSystem(Language l) => l.Pick(
        "Tu tiens la mémoire d'une longue partie de jeu de rôle. Tu condenses des résumés en un seul texte, en français, au passé, à la troisième personne, en 6 à 10 phrases. Garde ce qui peut encore compter : noms exacts des personnages et des lieux, alliés et ennemis, promesses et dettes, morts, objets importants, secrets découverts, questions restées ouvertes. Laisse tomber le détail des combats et des déplacements. Pas d'introduction ni de commentaire : seulement le texte.",
        "You keep the memory of a long roleplaying game. You condense summaries into a single text, in English, in the past tense, in the third person, in 6 to 10 sentences. Keep what may still matter: exact names of characters and places, allies and enemies, promises and debts, deaths, important items, secrets uncovered, open questions. Drop the details of fights and journeys. No introduction or comment: only the text.");

    /// <summary>The oldest scenes of the current chapter, to fold into its digest.</summary>
    public static string ScenesToCondense(Language l, string? digest, IEnumerable<Scene> scenes)
    {
        var sb = new StringBuilder(l.Pick("Début du chapitre, à condenser en un seul résumé :\n", "Start of the chapter, to condense into a single summary:\n"));
        if (digest is not null)
            sb.AppendLine(l.Pick("- Déjà condensé : ", "- Already condensed: ") + digest);
        foreach (var scene in scenes)
            sb.AppendLine($"- {scene.Title} : {scene.Summary}");
        return sb.ToString();
    }

    /// <summary>The oldest chapters, to fold into the chronicle.</summary>
    public static string ChaptersToCondense(Language l, string? chronicle, IEnumerable<Chapter> chapters)
    {
        var sb = new StringBuilder(l.Pick("Chapitres passés, à condenser en une seule chronique :\n", "Past chapters, to condense into a single chronicle:\n"));
        if (chronicle is not null)
            sb.AppendLine(l.Pick("- Chronique jusqu'ici : ", "- Chronicle so far: ") + chronicle);
        foreach (var chapter in chapters)
            sb.AppendLine(l.Pick($"- Chapitre {chapter.Number} « {chapter.Title} » : ", $"- Chapter {chapter.Number} \"{chapter.Title}\": ") + chapter.Summary);
        return sb.ToString();
    }
}
