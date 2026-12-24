using System.Text.Json.Serialization;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>How an option is set: on or off, one value among choices, or a free text.</summary>
public enum GameOptionKind
{
    Toggle,
    Choice,
    Text,
}

/// <summary>The tone the player asked for at session zero (<see cref="GameOptions.Tone"/>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GameTone>))]
public enum GameTone { Unset, Dark, Heroic, Light }

/// <summary>What the story dwells on (<see cref="GameOptions.Pace"/>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GamePace>))]
public enum GamePace { Unset, Fights, Exploration, Dialogue }

/// <summary>What befalls a hero who would die (<see cref="GameOptions.Lethality"/>); <see cref="Standard"/> = the rule system's own rule.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GameLethality>))]
public enum GameLethality { Standard, Captured, LeftForDead, Story }

/// <summary>The difficulty of fights (<see cref="GameOptions.Difficulty"/>): the rule system adjusts the foes (<see cref="Rules.IPartyRules.Configure"/>); <see cref="Standard"/> = as written.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GameDifficulty>))]
public enum GameDifficulty { Standard, Easier, Harder }

/// <summary>
/// The options of one game, kept in its save (<see cref="GameSession.Options"/>): chosen when the game is created, changed
/// during play (<see cref="GameEngine.SetOption(string, string, bool)"/>, logged as <see cref="OptionChanged"/>). Every solo play tool is an option,
/// **off by default** (the first choice, an empty text): a game without options plays as before. A new option = a property +
/// its <see cref="Definitions"/> entry.
/// </summary>
public sealed class GameOptions
{
    /// <summary>The solo oracle: an input starting with "?" is a closed question the engine answers with the dice (<see cref="Story.Oracle"/>).</summary>
    public bool Oracle { get; set; }

    /// <summary>With the oracle, a question asked without a likelihood ("? …") has its likelihood judged by the GM model.</summary>
    public bool GmLikelihood { get; set; }

    /// <summary>
    /// Random events drawn by the engine for the GM to weave in: at the start of a scene (a d10 within half the chaos factor)
    /// and, with the oracle, on a double within the chaos factor.
    /// </summary>
    public bool RandomEvents { get; set; }

    /// <summary>The events written in the world and the campaign (<see cref="Settings.SettingEvent"/>): people met who may become a hero alone's first companion.</summary>
    public bool StoryEvents { get; set; }

    /// <summary>Threats of the world whose clocks advance with time and the character's failures, and the reputation with factions.</summary>
    public bool Threats { get; set; }

    public GameTone Tone { get; set; }

    public GamePace Pace { get; set; }

    /// <summary>Lines: subjects that never appear in the story (free text).</summary>
    public string Lines { get; set; } = "";

    /// <summary>Veils: subjects that may happen, off screen only (free text).</summary>
    public string Veils { get; set; } = "";

    public GameLethality Lethality { get; set; }

    public GameDifficulty Difficulty { get; set; }

    /// <summary>The "X card": the player may have the GM rewrite its last narration, avoiding its subject.</summary>
    public bool XCard { get; set; }

    /// <summary>The judge model checks the GM's answers: the oracle's answer kept, the lines and veils respected.</summary>
    public bool JudgeChecks { get; set; }

    /// <summary>
    /// The rolls the GM asks for are made without waiting for the player. The engine still keeps them pending: the application
    /// (web, CLI) confirms them by itself, each a turn of its own as when the player clicks.
    /// </summary>
    public bool AutoRolls { get; set; }

    /// <summary>The player may see and correct what the GM remembers (facts, notes, summaries).</summary>
    public bool MemoryEditing { get; set; }

    /// <summary>Named save points the game can be branched from (a new game going on from there; the original stays).</summary>
    public bool Branches { get; set; }

    /// <summary>Iron mode: no going back (undo, regenerated narration, save points). Once on, it stays on.</summary>
    public bool IronMode { get; set; }

    /// <summary>
    /// Fights in formation: two rows of three a side, each fighter in turn, the player commanding every member of the party. Only with a
    /// rule system that plays it (<see cref="GameOptionDefinition.PerSystem"/>). A fight in progress does not change mode.
    /// </summary>
    public bool FormationFights { get; set; }

    /// <summary>
    /// Fights on a map, square by square, the player commanding every member of the party. Only with a rule system that plays it
    /// (<see cref="GameOptionDefinition.PerSystem"/>). A fight in progress does not change mode.
    /// </summary>
    public bool TacticalCombat { get; set; }

    /// <summary>Adult content: the player attested their majority; only with a model declared to allow it.</summary>
    public bool Adult { get; set; }

    public const string OracleId = "oracle", GmLikelihoodId = "gm-likelihood", RandomEventsId = "random-events", StoryEventsId = "story-events", ThreatsId = "threats",
        ToneId = "tone", PaceId = "pace", LinesId = "lines", VeilsId = "veils", LethalityId = "lethality", DifficultyId = "difficulty",
        XCardId = "x-card", JudgeChecksId = "judge-checks", AutoRollsId = "auto-rolls", MemoryEditingId = "memory-editing", BranchesId = "branches", IronModeId = "iron-mode",
        FormationFightsId = "formation-fights", TacticalCombatId = "tactical-combat", AdultId = "adult";

    /// <summary>The values of a toggle.</summary>
    public const string On = "on", Off = "off";

    private static readonly LocalizedText Oracles = new("Oracle et imprévus", "Oracle and surprises");
    private static readonly LocalizedText SessionZero = new("Session zéro", "Session zero");
    private static readonly LocalizedText World = new("Monde vivant", "Living world");
    private static readonly LocalizedText Control = new("Contrôle de la partie", "Control of the game");
    private static readonly LocalizedText Fights = new("Combats", "Fights");
    private static readonly LocalizedText Campaign = new("Options de campagne", "Campaign options");

    /// <summary>
    /// The options offered to players, in order: every option but the hidden ones (<see cref="GameOptionDefinition.Hidden"/>), which are
    /// unknown to <see cref="Find"/>, the API, the web and the CLI. Adult content is hidden until milestone 7.
    /// </summary>
    public static IReadOnlyList<GameOptionDefinition> Definitions => _offered ??= [.. All.Where(d => !d.Hidden)];

    private static IReadOnlyList<GameOptionDefinition>? _offered;

    /// <summary>The options offered in a game of <paramref name="rules"/>: those of every game, and the per-system ones it plays (<see cref="Rules.IGameRules.OwnOptions"/>).</summary>
    public static IReadOnlyList<GameOptionDefinition> For(Rules.IGameRules rules) => [.. Definitions.Where(d => d.IsPlayedBy(rules))];

    /// <summary>These options are all played by <paramref name="rules"/>.</summary>
    /// <exception cref="LocalizedException">An option is on that this rule system does not have.</exception>
    public void CheckFor(Rules.IGameRules rules)
    {
        foreach (var definition in Definitions.Where(d => d.IsOn(this)))
            definition.CheckFor(rules);
    }

    /// <summary>Every option, hidden ones included, in the order shown to the player.</summary>
    private static IReadOnlyList<GameOptionDefinition> All { get; } =
    [
        Toggle(OracleId, Oracles, new("Oracle", "Oracle"),
            new("Une saisie qui commence par « ? » (?+ probable, ?- improbable…) pose une question fermée : le moteur répond oui ou non aux dés, et le MJ raconte avec cette réponse.",
                "An input starting with \"?\" (?+ likely, ?- unlikely…) asks a closed question: the engine answers yes or no with the dice, and the GM narrates with that answer."),
            o => o.Oracle, (o, on) => o.Oracle = on),
        Toggle(GmLikelihoodId, Oracles, new("Probabilité estimée par le MJ", "Likelihood judged by the GM"),
            new("Avec l'oracle, une question posée sans probabilité (« ? … ») est évaluée par le MJ (un court appel au modèle) avant les dés.",
                "With the oracle, a question asked without a likelihood (\"? …\") is judged by the GM (a short model call) before the dice."),
            o => o.GmLikelihood, (o, on) => o.GmLikelihood = on),
        Toggle(RandomEventsId, Oracles, new("Événements aléatoires", "Random events"),
            new("Le moteur tire des événements imprévus (un PNJ agit, une menace approche, un rebondissement…) au début des scènes et sur les doubles de l'oracle ; le MJ doit les faire survenir. Plus tout réussit au personnage, plus ils sont fréquents (facteur de chaos).",
                "The engine draws unforeseen events (an NPC acts, a threat draws near, a twist…) at the start of scenes and on the oracle's doubles; the GM must make them happen. The more everything succeeds for the character, the more often they come (chaos factor)."),
            o => o.RandomEvents, (o, on) => o.RandomEvents = on),
        Toggle(StoryEventsId, World, new("Événements scénarisés", "Story events"),
            new("Les événements écrits dans le monde ou la campagne surviennent en ville, pendant une quête ou au donjon : une rencontre, un appel à l'aide, et leurs suites plus tard. Un héros seul rencontre ainsi, surtout à ses débuts, quelqu'un qui peut devenir son compagnon.",
                "The events written in the world or the campaign happen in town, during a quest or in the dungeon: a meeting, a call for help, and what comes of them later. A hero alone thus meets, early on above all, someone who may become their companion."),
            o => o.StoryEvents, (o, on) => o.StoryEvents = on),
        Toggle(ThreatsId, World, new("Menaces et réputation", "Threats and reputation"),
            new("Les factions du monde poursuivent leurs buts : leurs horloges avancent avec le temps et les échecs du personnage, et chaque étape atteinte change le monde. Le MJ tient la réputation du personnage auprès de chaque faction.",
                "The world's factions pursue their goals: their clocks advance with time and the character's failures, and each step reached changes the world. The GM keeps the character's reputation with each faction."),
            o => o.Threats, (o, on) => o.Threats = on),
        Choice(ToneId, SessionZero, new("Ton", "Tone"), new("Le ton général que le MJ donne à l'histoire.", "The overall tone the GM gives the story."),
            o => o.Tone, (o, v) => o.Tone = v,
            (GameTone.Unset, new("non précisé", "not set")), (GameTone.Dark, new("sombre", "dark")), (GameTone.Heroic, new("héroïque", "heroic")), (GameTone.Light, new("léger", "light"))),
        Choice(PaceId, SessionZero, new("Rythme", "Pace"), new("Ce que l'histoire met en avant.", "What the story puts forward."),
            o => o.Pace, (o, v) => o.Pace = v,
            (GamePace.Unset, new("équilibré", "balanced")), (GamePace.Fights, new("combats", "fights")), (GamePace.Exploration, new("exploration", "exploration")), (GamePace.Dialogue, new("dialogues", "dialogue"))),
        Text(LinesId, SessionZero, new("Lignes (jamais)", "Lines (never)"),
            new("Sujets qui n'apparaissent jamais dans l'histoire, séparés par des virgules (par exemple : araignées, violence envers les enfants, torture).",
                "Subjects that never appear in the story, separated by commas (for example: spiders, violence against children, torture)."),
            o => o.Lines, (o, v) => o.Lines = v),
        Text(VeilsId, SessionZero, new("Voiles (hors champ)", "Veils (off screen)"),
            new("Sujets qui peuvent arriver, mais seulement hors champ, sans détails (par exemple : mort d'un proche, scènes intimes).",
                "Subjects that may happen, but only off screen, without details (for example: death of a loved one, intimate scenes)."),
            o => o.Veils, (o, v) => o.Veils = v),
        Choice(LethalityId, SessionZero, new("Létalité", "Lethality"),
            new("Ce qui arrive au héros qui devrait mourir : la règle du système (mort possible), capturé, laissé pour mort, ou mode histoire (jamais de mort).",
                "What befalls a hero who should die: the system's rule (death possible), captured, left for dead, or story mode (never death)."),
            o => o.Lethality, (o, v) => o.Lethality = v,
            (GameLethality.Standard, new("règle du système", "system's rule")), (GameLethality.Captured, new("capturé", "captured")),
            (GameLethality.LeftForDead, new("laissé pour mort", "left for dead")), (GameLethality.Story, new("mode histoire", "story mode"))),
        Choice(DifficultyId, SessionZero, new("Difficulté des combats", "Difficulty of fights"),
            new("Les combats tels qu'écrits, plus faciles ou plus difficiles : le système ajuste le nombre d'adversaires.",
                "Fights as written, easier or harder: the system adjusts the number of foes."),
            o => o.Difficulty, (o, v) => o.Difficulty = v,
            (GameDifficulty.Standard, new("tels qu'écrits", "as written")), (GameDifficulty.Easier, new("plus faciles", "easier")),
            (GameDifficulty.Harder, new("plus difficiles", "harder"))),
        Toggle(XCardId, SessionZero, new("Carte X", "X card"),
            new("Un bouton (ou /x) fait réécrire au MJ sa dernière narration en évitant son sujet, qui ne reviendra plus.",
                "A button (or /x) has the GM rewrite its last narration avoiding its subject, which will not come back."),
            o => o.XCard, (o, on) => o.XCard = on),
        Toggle(AutoRollsId, Control, new("Lancer les dés automatiquement", "Roll the dice automatically"),
            new("Les jets demandés par le MJ sont lancés aussitôt, sans attendre votre clic, et le MJ raconte la suite.",
                "The rolls the GM asks for are made at once, without waiting for your click, and the GM goes on with the story."),
            o => o.AutoRolls, (o, on) => o.AutoRolls = on),
        Toggle(JudgeChecksId, Control, new("Vérifications par le juge", "Checks by the judge"),
            new("Le modèle juge relit les réponses du MJ : la réponse de l'oracle tenue, les lignes et voiles respectés (un appel de plus par réponse concernée).",
                "The judge model rereads the GM's answers: the oracle's answer kept, the lines and veils respected (one more call per answer concerned)."),
            o => o.JudgeChecks, (o, on) => o.JudgeChecks = on),
        Toggle(MemoryEditingId, Control, new("Mémoire corrigeable", "Correctable memory"),
            new("Voir ce que le MJ retient de la partie (faits, notes sur les PNJ, résumés) et le corriger : chaque correction est tenue pour vraie.",
                "See what the GM remembers of the game (facts, notes on NPCs, summaries) and correct it: each correction is taken as true."),
            o => o.MemoryEditing, (o, on) => o.MemoryEditing = on),
        Toggle(BranchesId, Control, new("Points de sauvegarde et branches", "Save points and branches"),
            new("Nommer des points de sauvegarde et en repartir dans une nouvelle partie (une branche), l'originale restant intacte. Sans effet en mode fer.",
                "Name save points and go on from one in a new game (a branch), the original staying intact. No effect in iron mode."),
            o => o.Branches, (o, on) => o.Branches = on),
        Toggle(IronModeId, Control, new("Mode fer", "Iron mode"),
            new("Aucun retour en arrière : ni annulation, ni narration régénérée, ni point de sauvegarde. Une fois activé, il ne peut plus être désactivé.",
                "No going back: no undo, no regenerated narration, no save point. Once on, it cannot be turned off."),
            o => o.IronMode, (o, on) => o.IronMode = on) with { OneWay = true },
        Toggle(FormationFightsId, Fights, new("Combats en formation (JRPG)", "Fights in formation (JRPG)"),
            new("Chaque camp aligne une rangée avant et une rangée arrière de trois places ; au-delà, on attend en réserve qu'une place se libère. Chacun agit à son tour, et vous commandez tous les membres du groupe. Un combat en cours ne change pas de mode.",
                "Each side has a front row and a back row of three places; beyond that, fighters wait in reserve for a free place. Everyone acts in turn, and you command every member of the party. A fight in progress does not change mode."),
            o => o.FormationFights, (o, on) => o.FormationFights = on) with { PerSystem = true },
        Toggle(TacticalCombatId, Fights, new("Combat tactique sur carte", "Tactical combat on a map"),
            new("Les combats se jouent sur une carte quadrillée, comme un jeu de figurines : déplacements case par case, murs, abris et terrain difficile, et vous commandez tous les membres du groupe et leurs créatures invoquées. Un combat en cours ne change pas de mode.",
                "Fights are played on a gridded map, like a miniatures game: moves square by square, walls, cover and difficult terrain, and you command every member of the party and the creatures they summon. A fight in progress does not change mode."),
            o => o.TacticalCombat, (o, on) => o.TacticalCombat = on) with { PerSystem = true },
        Toggle(AdultId, Campaign, new("Contenu adulte", "Adult content"),
            new("Réservé aux joueurs majeurs, avec un modèle déclaré compatible dans ses réglages. Les lignes et voiles restent appliqués, et les interdits absolus aussi (aucun mineur, rien de non consenti).",
                "For adult players only, with a model declared compatible in its settings. Lines and veils still apply, and so do the absolute prohibitions (no minor, nothing non-consensual)."),
            o => o.Adult, (o, on) => o.Adult = on) with { RequiresAttestation = true, Hidden = true },
    ];

    /// <summary>The option <paramref name="id"/> (case and dashes ignored: "random-events", "randomEvents").</summary>
    /// <exception cref="LocalizedException">Unknown option.</exception>
    public static GameOptionDefinition Find(string id) =>
        Definitions.FirstOrDefault(d => Key(d.Id) == Key(id))
        ?? throw new LocalizedException(
            $"Option inconnue : {id}. Options : {string.Join(", ", Definitions.Select(d => d.Id))}.",
            $"Unknown option: {id}. Options: {string.Join(", ", Definitions.Select(d => d.Id))}.");

    /// <summary>
    /// Options from entries "id" (a toggle on) or "id=value" (a choice, a text, a toggle "on"/"off"); every other option off.
    /// An option asking for an attestation (<see cref="GameOptionDefinition.RequiresAttestation"/>) needs <paramref name="attested"/>.
    /// </summary>
    /// <exception cref="LocalizedException">An unknown option, an invalid value, or a missing attestation.</exception>
    public static GameOptions With(IEnumerable<string> entries, bool attested = false)
    {
        var options = new GameOptions();
        foreach (var entry in entries.Select(e => e.Trim()).Where(e => e.Length > 0))
        {
            var (definition, value) = Parse(entry);
            definition.Check(value, attested);
            definition.Set(options, value);
        }
        return options;
    }

    /// <summary>An entry "id" (a toggle on, an empty text) or "id=value": its option and value.</summary>
    /// <exception cref="LocalizedException">Unknown option.</exception>
    private static (GameOptionDefinition Definition, string Value) Parse(string entry)
    {
        int equals = entry.IndexOf('=');
        var definition = Find(equals < 0 ? entry : entry[..equals].Trim());
        return (definition, equals < 0 ? (definition.Kind == GameOptionKind.Toggle ? On : "") : entry[(equals + 1)..].Trim());
    }

    /// <summary>
    /// The options a campaign or an adventure asks for (<see cref="Settings.CampaignDefinition.Options"/>, <see cref="Adventures.Adventure.Options"/>),
    /// set where the player left them off: what the player chose wins. Checked when the content is validated (<see cref="ContentError"/>).
    /// </summary>
    public GameOptions Requesting(IEnumerable<string> entries)
    {
        foreach (var entry in entries.Where(e => ContentError(e) is null))
        {
            var (definition, value) = Parse(entry.Trim());
            if (!definition.IsOn(this))
                definition.Set(this, value);
        }
        return this;
    }

    /// <summary>Why content cannot ask for <paramref name="entry"/> (developer-facing): unknown, a bad value, or an option the player alone turns on (adult content, iron mode, a system's way of playing fights).</summary>
    public static string? ContentError(string entry)
    {
        try
        {
            var (definition, value) = Parse(entry.Trim());
            if (definition.RequiresAttestation || definition.OneWay || definition.PerSystem)
                return $"option \"{definition.Id}\" is the player's alone";
            definition.Check(value, attested: false);
            return null;
        }
        catch (LocalizedException ex)
        {
            return $"option \"{entry}\": {ex.Text.English}";
        }
    }

    /// <summary>The entries of the options that are not off ("id" for a toggle on, "id=value" otherwise): <see cref="With"/> reads them back.</summary>
    public IReadOnlyList<string> Enabled => [.. Definitions.Where(d => d.IsOn(this)).Select(d => d.Kind == GameOptionKind.Toggle ? d.Id : $"{d.Id}={d.Get(this)}")];

    /// <summary>Whether the option <paramref name="id"/> is not off.</summary>
    public bool IsOn(string id) => Find(id).IsOn(this);

    private static string Key(string id) => id.Replace("-", "").Replace("_", "").ToLowerInvariant();

    private static GameOptionDefinition Toggle(string id, LocalizedText group, LocalizedText name, LocalizedText description,
        Func<GameOptions, bool> get, Action<GameOptions, bool> set) =>
        new(id, group, name, description, GameOptionKind.Toggle, o => get(o) ? On : Off, (o, v) => set(o, v == On), Off,
            [new(On, new("activé", "on")), new(Off, new("désactivé", "off"))]);

    private static GameOptionDefinition Choice<T>(string id, LocalizedText group, LocalizedText name, LocalizedText description,
        Func<GameOptions, T> get, Action<GameOptions, T> set, params (T Value, LocalizedText Name)[] choices) where T : struct, Enum =>
        new(id, group, name, description, GameOptionKind.Choice, o => ChoiceId(get(o)),
            (o, v) => set(o, choices.First(c => ChoiceId(c.Value) == v).Value), ChoiceId(choices[0].Value),
            [.. choices.Select(c => new GameOptionChoice(ChoiceId(c.Value), c.Name))]);

    private static GameOptionDefinition Text(string id, LocalizedText group, LocalizedText name, LocalizedText description,
        Func<GameOptions, string> get, Action<GameOptions, string> set) =>
        new(id, group, name, description, GameOptionKind.Text, get, (o, v) => set(o, v.Trim()), "", []);

    /// <summary>A choice's id: its enum value in kebab case ("left-for-dead").</summary>
    private static string ChoiceId<T>(T value) where T : struct, Enum =>
        string.Concat(value.ToString().Select((c, i) => char.IsUpper(c) && i > 0 ? "-" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}

/// <summary>One value an option may take, with its name in both languages.</summary>
public sealed record GameOptionChoice(string Id, LocalizedText Name);

/// <summary>
/// One option of a game: its id (stable: CLI, API), the group it is shown in, its name and description in both languages,
/// its kind, how to read and set its value (a string: "on"/"off", a choice's id, a text) and its value when off.
/// </summary>
public sealed record GameOptionDefinition(string Id, LocalizedText Group, LocalizedText Name, LocalizedText Description, GameOptionKind Kind,
    Func<GameOptions, string> Get, Action<GameOptions, string> Set, string Default, IReadOnlyList<GameOptionChoice> Choices)
{
    /// <summary>Once on, it cannot be turned off (iron mode).</summary>
    public bool OneWay { get; init; }

    /// <summary>Turning it on needs the player's attestation (adult content: of their majority).</summary>
    public bool RequiresAttestation { get; init; }

    /// <summary>Not offered for now (adult content, until milestone 7): the engine keeps its code, players cannot turn it on.</summary>
    public bool Hidden { get; init; }

    /// <summary>Offered only with the rule systems that play it (<see cref="Rules.IGameRules.OwnOptions"/>).</summary>
    public bool PerSystem { get; init; }

    /// <summary>Whether the option exists in a game of <paramref name="rules"/>.</summary>
    public bool IsPlayedBy(Rules.IGameRules rules) => !PerSystem || rules.OwnOptions.Contains(Id);

    /// <exception cref="LocalizedException">The rule system does not have this option.</exception>
    public void CheckFor(Rules.IGameRules rules)
    {
        if (!IsPlayedBy(rules))
            throw new LocalizedException(
                $"L'option « {Name.French} » n'existe pas avec ce système de règles ({rules.Name.French}).",
                $"The option \"{Name.English}\" does not exist with this rule system ({rules.Name.English}).");
    }

    /// <summary>Whether the option is not off.</summary>
    public bool IsOn(GameOptions options) => Get(options) != Default;

    /// <summary>Longest text accepted.</summary>
    public const int MaxText = 500;

    /// <summary>Checks a value before it is set.</summary>
    /// <exception cref="LocalizedException">An invalid value, or a missing attestation.</exception>
    public void Check(string value, bool attested)
    {
        if (Kind != GameOptionKind.Text && Choices.All(c => c.Id != value))
            throw new LocalizedException(
                $"Option {Id} : valeur inconnue « {value} » ({string.Join(", ", Choices.Select(c => c.Id))}).",
                $"Option {Id}: unknown value \"{value}\" ({string.Join(", ", Choices.Select(c => c.Id))}).");
        if (Kind == GameOptionKind.Text && value.Length > MaxText)
            throw new LocalizedException($"Option {Id} : {MaxText} caractères au plus.", $"Option {Id}: {MaxText} characters at most.");
        if (RequiresAttestation && value != Default && !attested)
            throw new LocalizedException(
                $"Option {Id} : réservée aux joueurs majeurs, qui doivent l'attester.",
                $"Option {Id}: for adult players only, who must attest it.");
    }

    /// <summary>The current value's name, in the language asked (a text as it is).</summary>
    public string ValueName(GameOptions options, Language language) =>
        Kind == GameOptionKind.Text ? Get(options) : Choices.First(c => c.Id == Get(options)).Name[language];
}
