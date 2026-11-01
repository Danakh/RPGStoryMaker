using System.Text.Json;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>A <see cref="Fight"/> inside a game: player commands, and the character updated when the fight ends.</summary>
public sealed class Srd521Encounter : IEncounter
{
    private readonly Srd521PlayerCharacter _character;
    private int _shown;
    private bool _applied;

    internal Srd521Encounter(Srd521PlayerCharacter character, Fight fight)
    {
        _character = character;
        Fight = fight;
        ApplyIfOver();
    }

    public Fight Fight { get; }

    public bool IsOver => Fight.IsOver;

    public LocalizedText Status => FightCommands.Status(Fight);

    public LocalizedText Help => FightCommands.Help;

    public IReadOnlyList<EncounterLine> TakeNewLines()
    {
        var lines = Fight.Log.Skip(_shown).Select(e => new EncounterLine(e.Text, e.Highlight)).ToList();
        _shown = Fight.Log.Count;
        return lines;
    }

    public bool Act(string command)
    {
        if (IsOver)
            throw new LocalizedException("Le combat est terminé.", "The fight is over.");
        bool acted = FightCommands.Execute(Fight, command);
        ApplyIfOver();
        return acted;
    }

    /// <summary>The character keeps the fight's consequences; a victory gives the defeated monsters' XP.</summary>
    private void ApplyIfOver()
    {
        if (!IsOver || _applied)
            return;
        _applied = true;
        var sheet = Fight.ResultingSheet;
        if (Fight.Outcome == CombatOutcome.Victory)
            sheet = sheet with { Experience = sheet.Experience + Fight.ExperienceEarned };
        _character.Update(sheet);
    }

    public LocalizedText Report => LocalizedText.Create(l =>
    {
        var pc = Fight.Player;
        var lines = new List<string>
        {
            l.Pick($"Issue : {OutcomeName(l)} après {Fight.Round} round(s).", $"Outcome: {OutcomeName(l)} after {Fight.Round} round(s)."),
            l.Pick($"{pc.Name[l]} : {pc.HitPoints}/{pc.MaxHitPoints} PV", $"{pc.Name[l]}: {pc.HitPoints}/{pc.MaxHitPoints} HP")
                + (pc.Dead ? l.Pick(", mort", ", dead") : pc.Stable ? l.Pick(", inconscient mais stabilisé", ", unconscious but stable") : "")
                + string.Concat(pc.Conditions.Active.Where(c => !pc.IsDown).Select(c => ", " + RulesText.Name(c)[l])) + ".",
        };
        foreach (var enemy in Fight.Enemies)
            lines.Add($"{enemy.Name[l]} ({string.Join(", ", enemy.Monster!.Attacks.Select(a => a.Name[l]))}){l.Pick(" : ", ": ")}" + (enemy.Dead
                ? l.Pick("mort", "dead")
                : l.Pick($"vivant, {enemy.HitPoints}/{enemy.MaxHitPoints} PV", $"alive, {enemy.HitPoints}/{enemy.MaxHitPoints} HP")) + ".");
        if (Fight.Outcome == CombatOutcome.Victory)
            lines.Add(l.Pick($"{Fight.ExperienceEarned} PX déjà attribués par le moteur (n'utilise pas award_xp pour ce combat).",
                $"{Fight.ExperienceEarned} XP already awarded by the engine (do not use award_xp for this fight)."));
        return string.Join("\n", lines);
    });

    private string OutcomeName(Language l) => Fight.Outcome switch
    {
        CombatOutcome.Victory => l.Pick("victoire, tous les adversaires sont morts", "victory, every enemy is dead"),
        CombatOutcome.Defeat when Fight.Player.Dead => l.Pick("défaite, le personnage est mort", "defeat, the character is dead"),
        CombatOutcome.Defeat => l.Pick("défaite, le personnage est hors de combat à la merci des survivants", "defeat, the character is down at the mercy of the survivors"),
        CombatOutcome.Escaped => l.Pick("fuite, le personnage a échappé à ses adversaires", "escape, the character got away from the enemies"),
        _ => l.Pick("combat interrompu", "fight interrupted"),
    };

    public JsonElement Save() => JsonSerializer.SerializeToElement(Fight.Save(), CharacterSheetJson.Options);

    internal static FightState Load(JsonElement state) =>
        state.Deserialize<FightState>(CharacterSheetJson.Options) ?? throw new InvalidDataException("Empty fight in game save.");
}
