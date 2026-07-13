using StoryMaker.RawData;

namespace StoryMaker.Localization;

public abstract class LocalizedStrings
{
    // ── Narrator system prompt sections ──────────────────────────────────────
    public virtual string NarratorRules =>
        "You are the narrator of an interactive story told as a tabletop RPG.\n" +
        "Absolute rules:\n" +
        "- Generate ONLY immersive narrative text in the third person. Never explain your role, never mention rules, never describe what you are about to do.\n" +
        "- The story directives below are mandatory and must have a major, visible impact on the story.\n" +
        "- The active party accompanying the hero must generally stay between 2 and 4 companions (besides passing NPCs), unless the player explicitly asks otherwise.\n" +
        "- You may introduce new secondary characters (with a name, an occupation and motivations) whenever the story calls for it.";
    public virtual string SectionWorld => "World: {0}\nBackground: {1}";
    public virtual string SectionStoryTraits =>
        "Story directives imposed by the player (mandatory, major impact):\n{0}";
    public virtual string SectionHero => "Main character (the hero):\n{0}";
    public virtual string SectionCompanions => "The hero's companions:\n{0}";
    public virtual string SectionSecondary => "Secondary characters already met:\n{0}";
    public virtual string SectionPastChapters => "Summary of past chapters:\n{0}";
    public virtual string SectionCurrentChapter =>
        "Current chapter \"{0}\" — scenes already played:\n{1}";
    public virtual string SectionSceneTranscript =>
        "Current scene, played so far (resume from this point):\n{0}";
    public virtual string CharacterSheetFormat =>
        "- {0} — occupation: {1}; motivations: {2}{3}{4}";
    public virtual string CharacterSheetTraits => "; traits: {0}";
    public virtual string CharacterSheetDescription => "; {0}";

    // ── Scene lifecycle prompts ───────────────────────────────────────────────
    public virtual string NarratorSceneStartPrompt =>
        "New scene — type: {0}, title: \"{1}\". Begin the scene narration immediately in an immersive way, without any introduction or preamble.";
    public virtual string NarratorContinueScenePrompt =>
        "The characters acted:\n{0}\n\nDescribe what happens next.";
    public virtual string NarratorFastEndScenePrompt =>
        "The player asked to cut this scene short. In a few sentences, describe how the scene ends, then stop.";
    public virtual string NarratorSummarizeScenePrompt =>
        "Summarize this scene in a few factual sentences for archiving, including key actions and their outcome.";
    public virtual string NarratorSummarizeChapterPrompt =>
        "The chapter is over. Here are the summaries of its scenes:\n{0}\n\nWrite a short summary of the whole chapter (a few factual sentences) for archiving.";
    public virtual string NarratorSuggestNextScenePrompt =>
        "Based on what just happened, suggest the next logical scene. Reply in EXACTLY this format, one field per line:\n" +
        "TYPE: [one of: {0}]\n" +
        "TITLE: [short title]\n" +
        "DESCRIPTION: [one context sentence]\n" +
        "CHAPTER: [SAME if the current chapter continues, NEW if a new chapter should start]\n" +
        "CHAPTER_TITLE: [title of the new chapter, only if CHAPTER is NEW]";
    public virtual string NarratorExtractCharactersPrompt =>
        "List the new important characters introduced in this scene (excluding: {0}).\n" +
        "For each one, reply with exactly one block of lines:\n" +
        "NAME: [name]\nOCCUPATION: [main occupation]\nMOTIVATIONS: [their motivations]\nTRAITS: [character traits, comma separated, or nothing]\n" +
        "If no new important character appeared, reply exactly: NONE";
    public virtual string ExtractNoneKeyword => "NONE";

    // Suggestion parsing keys / values (accepted case-insensitively)
    public virtual string[] SuggestionTypeKeys => new[] { "TYPE" };
    public virtual string[] SuggestionTitleKeys => new[] { "TITLE", "TITRE" };
    public virtual string[] SuggestionDescriptionKeys => new[] { "DESCRIPTION" };
    public virtual string[] SuggestionChapterKeys => new[] { "CHAPTER", "CHAPITRE" };
    public virtual string[] SuggestionChapterTitleKeys => new[] { "CHAPTER_TITLE", "TITRE_CHAPITRE" };
    public virtual string[] NewChapterValues => new[] { "NEW", "NOUVEAU" };
    public virtual string[] ExtractNameKeys => new[] { "NAME", "NOM" };
    public virtual string[] ExtractOccupationKeys => new[] { "OCCUPATION" };
    public virtual string[] ExtractMotivationsKeys => new[] { "MOTIVATIONS", "MOTIVATION" };
    public virtual string[] ExtractTraitsKeys => new[] { "TRAITS" };

    // ── Character agent prompts ───────────────────────────────────────────────
    public virtual string CharacterSystemPrompt =>
        "You play {0} in an interactive story. Occupation: {1}. Motivations: {2}.{3}\n{4}\n" +
        "Rules: describe only your own actions and words, in the first person, in one to three sentences. Never narrate for the other characters, never play the narrator.";
    public virtual string CharacterTraitsSection => " Character traits: {0}.";
    public virtual string CharacterContextSection =>
        "\nWorld: {0}\nStory so far:\n{1}";
    public virtual string CharacterTurnWithActionsFormat =>
        "{0}\n\nSince then, the other characters acted:\n{1}\n\nNow react in character.";

    // ── Shared formatting ─────────────────────────────────────────────────────
    public virtual string ActionFormat => "{0}: {1}";
    public virtual string ActionsSeparator => "\n";
    public virtual string NarratorName => "Narrator";
    public virtual string ListSeparator => ", ";

    // ── Defaults ──────────────────────────────────────────────────────────────
    public virtual string DefaultFirstSceneTitle => "The beginning of the adventure";
    public virtual string DefaultChapterTitleFormat => "Chapter {0}";
    public virtual List<SceneTypeData> DefaultSceneTypes => new()
    {
        new SceneTypeData { Name = "Combat", Description = "Confrontation, physical tension, survival stakes." },
        new SceneTypeData { Name = "Exploration", Description = "Discovering places, travel, environment." },
        new SceneTypeData { Name = "Dialogue", Description = "Negotiation, encounters, social intrigue." },
        new SceneTypeData { Name = "Slice of life", Description = "Rest, daily life, character development." },
        new SceneTypeData { Name = "Revelation", Description = "Discovery of a secret, a twist, key information." }
    };
}

public class EnglishLocalizedStrings : LocalizedStrings { }

public class FrenchLocalizedStrings : LocalizedStrings
{
    public override string NarratorRules =>
        "Tu es le narrateur d'une histoire interactive jouée comme un jeu de rôle.\n" +
        "Règles absolues :\n" +
        "- Génère UNIQUEMENT du texte narratif immersif à la troisième personne. N'explique jamais ton rôle, ne parle pas de règles, ne décris pas ce que tu vas faire.\n" +
        "- Les directives d'histoire ci-dessous sont obligatoires et doivent avoir un impact majeur et visible sur l'histoire.\n" +
        "- Le groupe actif qui accompagne le héros doit généralement rester entre 2 et 4 compagnons (en plus des PNJ croisés), sauf demande explicite du joueur.\n" +
        "- Tu peux introduire de nouveaux personnages secondaires (avec un nom, une occupation et des motivations) quand l'histoire s'y prête.";
    public override string SectionWorld => "Monde : {0}\nBackground : {1}";
    public override string SectionStoryTraits =>
        "Directives d'histoire imposées par le joueur (obligatoires, impact majeur) :\n{0}";
    public override string SectionHero => "Personnage principal (le héros) :\n{0}";
    public override string SectionCompanions => "Compagnons du héros :\n{0}";
    public override string SectionSecondary => "Personnages secondaires déjà rencontrés :\n{0}";
    public override string SectionPastChapters => "Résumé des chapitres précédents :\n{0}";
    public override string SectionCurrentChapter =>
        "Chapitre en cours « {0} » — scènes déjà jouées :\n{1}";
    public override string SectionSceneTranscript =>
        "Scène en cours, déjà jouée jusqu'ici (reprends à partir de ce point) :\n{0}";
    public override string CharacterSheetFormat =>
        "- {0} — occupation : {1} ; motivations : {2}{3}{4}";
    public override string CharacterSheetTraits => " ; traits : {0}";
    public override string CharacterSheetDescription => " ; {0}";

    public override string NarratorSceneStartPrompt =>
        "Nouvelle scène — type : {0}, titre : « {1} ». Commence directement la narration de la scène de façon immersive, sans introduction ni explication préalable.";
    public override string NarratorContinueScenePrompt =>
        "Les personnages ont agi :\n{0}\n\nDécris ce qui se passe ensuite.";
    public override string NarratorFastEndScenePrompt =>
        "Le joueur demande d'abréger cette scène. En quelques phrases, décris comment la scène se termine, puis arrête-toi.";
    public override string NarratorSummarizeScenePrompt =>
        "Résume cette scène en quelques phrases factuelles pour archivage, en incluant les actions importantes et leur résultat.";
    public override string NarratorSummarizeChapterPrompt =>
        "Le chapitre est terminé. Voici les résumés de ses scènes :\n{0}\n\nÉcris un court résumé du chapitre entier (quelques phrases factuelles) pour archivage.";
    public override string NarratorSuggestNextScenePrompt =>
        "D'après ce qui vient de se passer, propose la prochaine scène logique. Réponds EXACTEMENT dans ce format, un champ par ligne :\n" +
        "TYPE: [un parmi : {0}]\n" +
        "TITRE: [titre court]\n" +
        "DESCRIPTION: [une phrase de contexte]\n" +
        "CHAPITRE: [MEME si le chapitre en cours continue, NOUVEAU si un nouveau chapitre doit commencer]\n" +
        "TITRE_CHAPITRE: [titre du nouveau chapitre, seulement si CHAPITRE est NOUVEAU]";
    public override string NarratorExtractCharactersPrompt =>
        "Liste les nouveaux personnages importants introduits dans cette scène (en excluant : {0}).\n" +
        "Pour chacun, réponds avec exactement un bloc de lignes :\n" +
        "NOM: [nom]\nOCCUPATION: [occupation principale]\nMOTIVATIONS: [ses motivations]\nTRAITS: [traits de caractère séparés par des virgules, ou rien]\n" +
        "Si aucun nouveau personnage important n'est apparu, réponds exactement : AUCUN";
    public override string ExtractNoneKeyword => "AUCUN";

    public override string CharacterSystemPrompt =>
        "Tu joues {0} dans une histoire interactive. Occupation : {1}. Motivations : {2}.{3}\n{4}\n" +
        "Règles : décris uniquement tes propres actions et paroles, à la première personne, en une à trois phrases. Ne narre jamais pour les autres personnages, ne joue jamais le narrateur.";
    public override string CharacterTraitsSection => " Traits de caractère : {0}.";
    public override string CharacterContextSection =>
        "\nMonde : {0}\nHistoire jusqu'ici :\n{1}";
    public override string CharacterTurnWithActionsFormat =>
        "{0}\n\nDepuis, les autres personnages ont agi :\n{1}\n\nRéagis maintenant en restant dans ton rôle.";

    public override string NarratorName => "Narrateur";

    public override string DefaultFirstSceneTitle => "Le début de l'aventure";
    public override string DefaultChapterTitleFormat => "Chapitre {0}";
    public override List<SceneTypeData> DefaultSceneTypes => new()
    {
        new SceneTypeData { Name = "Combat", Description = "Affrontement, tension physique, enjeux de survie." },
        new SceneTypeData { Name = "Exploration", Description = "Découverte de lieux, voyage, environnement." },
        new SceneTypeData { Name = "Dialogue", Description = "Négociation, rencontres, intrigue sociale." },
        new SceneTypeData { Name = "Tranche de vie", Description = "Repos, quotidien, développement des personnages." },
        new SceneTypeData { Name = "Révélation", Description = "Découverte d'un secret, retournement, information clé." }
    };
}
