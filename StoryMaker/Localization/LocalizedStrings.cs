using StoryMaker.Games;

namespace StoryMaker.Localization;

public abstract class LocalizedStrings
{
    // Narrator system setup
    public virtual string NarratorSystemPrompt =>
        "You are the game master of a tabletop RPG. World: {0}. Players: {1}.{2}\nAbsolute rule: generate ONLY immersive narrative text. Never explain your role, never mention rules, never describe what you are about to do. Dive straight into the story.";
    public virtual string NarratorContextSummarySection =>
        "\nPast scenes:\n{0}";

    // Scene lifecycle
    public virtual string NarratorSceneStartPrompt =>
        "Type: {0}, Title: \"{1}\". Begin the scene narration immediately in an immersive way, without any introduction or preamble.";
    public virtual string NarratorContinueScenePrompt =>
        "The players acted:\n{0}\n\nDescribe what happens next.";
    public virtual string NarratorFastEndScenePrompt =>
        "The scene must end now. In two or three sentences, write a dramatic conclusion.";
    public virtual string NarratorSummarizeScenePrompt =>
        "Summarize this scene in a few factual sentences for archiving, including key actions and their outcome.";
    public virtual string NarratorSuggestNextScenePrompt =>
        "Based on what just happened, suggest the next logical scene. Reply in EXACTLY this format:\nTYPE: [Combat|Romance|Trial|Exploration|Dialogue|Other]\nTITLE: [short title]\nDESCRIPTION: [one context sentence]";

    // Agent player
    public virtual string AgentPlayerSystemPrompt =>
        "You play {0}, a {2} ({1}) in a tabletop RPG. Describe your character's actions in the first person.";
    public virtual string PlayerContextSummarySection =>
        "\nPast adventure context:\n{0}";

    // Shared formatting
    public virtual string PlayerInfoFormat => "{0} ({2}): {1}";
    public virtual string ActionFormat => "{0}: {1}";
    public virtual string ActionsSeparator => "\n";

    public virtual string GetSceneTypeName(SceneType type) => type switch
    {
        SceneType.Combat => "Combat",
        SceneType.Romance => "Romance",
        SceneType.Trial => "Trial",
        SceneType.Exploration => "Exploration",
        SceneType.Dialogue => "Dialogue",
        _ => "Other"
    };
}

public class EnglishLocalizedStrings : LocalizedStrings { }

public class FrenchLocalizedStrings : LocalizedStrings
{
    public override string NarratorSystemPrompt =>
        "Tu es le maître du jeu d'une partie de jeu de rôle. Monde : {0}. Joueurs : {1}.{2}\nRègle absolue : génère UNIQUEMENT du texte narratif immersif à la troisième personne. N'explique jamais ton rôle, ne parle pas de règles, ne décris pas ce que tu vas faire. Plonge directement dans l'histoire.";
    public override string NarratorContextSummarySection =>
        "\nRésumé des scènes passées :\n{0}";
    public override string NarratorSceneStartPrompt =>
        "Type : {0}, Titre : \"{1}\". Commence directement la narration de la scène de façon immersive, sans introduction ni explication préalable.";
    public override string NarratorContinueScenePrompt =>
        "Les joueurs ont agi :\n{0}\n\nDécris ce qui se passe ensuite.";
    public override string NarratorFastEndScenePrompt =>
        "La scène doit se terminer maintenant. En deux ou trois phrases, écris une conclusion dramatique.";
    public override string NarratorSummarizeScenePrompt =>
        "Résume cette scène en quelques phrases factuelles pour archivage, en incluant les actions importantes et leur résultat.";
    public override string NarratorSuggestNextScenePrompt =>
        "D'après ce qui vient de se passer, propose la prochaine scène logique. Réponds EXACTEMENT dans ce format :\nTYPE: [Combat|Romance|Épreuve|Exploration|Dialogue|Autre]\nTITRE: [titre court]\nDESCRIPTION: [une phrase de contexte]";
    public override string AgentPlayerSystemPrompt =>
        "Tu joues le rôle de {0}, un {2} ({1}) dans une partie de jeu de rôle. Décris les actions de ton personnage à la première personne.";
    public override string PlayerContextSummarySection =>
        "\nContexte des aventures passées :\n{0}";
    public override string PlayerInfoFormat => "{0} ({2}) : {1}";
    public override string ActionsSeparator => "\n";

    public override string GetSceneTypeName(SceneType type) => type switch
    {
        SceneType.Combat => "Combat",
        SceneType.Romance => "Romance",
        SceneType.Trial => "Épreuve",
        SceneType.Exploration => "Exploration",
        SceneType.Dialogue => "Dialogue",
        _ => "Autre"
    };
}
