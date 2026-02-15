namespace StoryMaker.Localization;

public abstract class LocalizedStrings
{
    public virtual string NarratorInitialPrompt => "You are a narrator in a story. The world is: {0}. The players are: {1}. Describe the initial situation.";
    public virtual string NarratorNextPrompt => "Given the current situation in the world: {0}, and the actions taken by players: {1}, describe what happens next.";
    public virtual string CoordinatorPreviousActions => " Previous actions in this round: ";
    public virtual string PlayerInfoFormat => "{0}: {1}";
    public virtual string ActionFormat => "{0}: {1}";
    public virtual string ActionsSeparator => "; ";
}

public class EnglishLocalizedStrings : LocalizedStrings
{
    // Uses the defaults
}

public class FrenchLocalizedStrings : LocalizedStrings
{
    public override string NarratorInitialPrompt => "Vous êtes un narrateur dans une histoire. Le monde est : {0}. Les joueurs sont : {1}. Décrivez la situation initiale.";
    public override string NarratorNextPrompt => "Étant donné la situation actuelle dans le monde : {0}, et les actions prises par les joueurs : {1}, décrivez ce qui se passe ensuite.";
    public override string CoordinatorPreviousActions => " Actions précédentes dans ce tour : ";
}