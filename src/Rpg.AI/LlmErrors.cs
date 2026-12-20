using Rpg.Localization;

namespace Rpg.AI;

/// <summary>
/// A model failure during a game, said to the player: what went wrong (the provider's message), what to do about it (by
/// <see cref="LlmFailure"/>), and that the game did not change — a failed GM call leaves the save untouched.
/// </summary>
public static class LlmErrors
{
    /// <param name="viaBridge">The models come from the player's Soroto bridge (the server): the advice points there.</param>
    /// <param name="inGame">A game turn failed: the player is told the game did not change.</param>
    public static LocalizedText Explain(LlmException error, bool viaBridge = false, bool inGame = true) => LocalizedText.Create(l => string.Join(" ",
        new[] { error.Text[l].Trim(), Hint(error.Failure, viaBridge)[l], !inGame || error.Failure == LlmFailure.Refused ? "" : l.Pick("La partie n'a pas changé : renvoyez votre dernière action.", "The game did not change: send your last action again.") }.Where(p => p.Length > 0)));

    /// <summary>What to do about a failure, in one or two sentences.</summary>
    public static LocalizedText Hint(LlmFailure failure, bool viaBridge = false) => failure switch
    {
        LlmFailure.Unreachable => viaBridge
            ? new("Vérifiez que le pont Soroto est lancé et connecté, et que son modèle répond (bouton « Tester »).",
                "Check that the Soroto bridge is running and connected, and that its model answers (\"Test\" button).")
            : new("Vérifiez que le serveur du modèle est lancé (LM Studio : « lms server start », Ollama…) et son adresse (--url).",
                "Check that the model's server is running (LM Studio: \"lms server start\", Ollama…) and its address (--url)."),
        LlmFailure.Timeout => new("Le modèle a mis trop de temps : essayez un modèle plus léger, ou un délai plus long (--timeout, ou le réglage du pont).",
            "The model took too long: try a lighter model, or a longer timeout (--timeout, or the bridge's setting)."),
        LlmFailure.Unauthorized => new("La clé d'API est absente ou refusée : vérifiez-la dans les réglages du modèle.",
            "The API key is missing or refused: check it in the model's settings."),
        LlmFailure.NotFound => new("Modèle introuvable : vérifiez son nom, ou chargez-le dans LM Studio.",
            "Model not found: check its name, or load it in LM Studio."),
        LlmFailure.RateLimited => new("Limite d'usage atteinte chez le fournisseur : attendez un peu, ou changez de modèle.",
            "The provider's usage limit is reached: wait a little, or switch models."),
        LlmFailure.Unavailable => new("Le service du modèle est indisponible pour le moment : réessayez dans un instant.",
            "The model's service is unavailable for now: try again in a moment."),
        LlmFailure.Refused => new(
            "Le même texte sera refusé de nouveau : reformulez votre action, ou confiez la partie à un autre modèle. La partie n'a pas changé.",
            "The same text will be declined again: reword your action, or hand the game to another model. The game did not change."),
        LlmFailure.CannotRun => new("La commande du modèle est introuvable : installez Claude Code ou Codex et connectez-vous (« claude », « codex login »).",
            "The model's command cannot be found: install Claude Code or Codex and sign in (\"claude\", \"codex login\")."),
        _ => LocalizedText.Empty,
    };
}
