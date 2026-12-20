using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>Bringing a dead member of the party back: the GM's resurrect action and the player's command (see <see cref="Srd521Party"/>).</summary>
public sealed partial class Srd521PlayerCharacter
{
    private static bool IsPriest(string text) => SameName(text, Srd521Party.PriestCaster) || RulesText.Normalize(text) is "pretre" or "pretresse" or "priestess";

    private LocalizedText? ValidateResurrect(GmAction action, out Srd521PlayerCharacter? dead, out SpellDefinition? spell, out Srd521PlayerCharacter? caster)
    {
        spell = null;
        caster = null;
        dead = Group.FindFallen(action.GetText("target"));
        if (dead is null)
            return LocalizedText.Create(l => l.Pick(
                $"« {action.GetText("target")} » n'est pas un mort du groupe ({string.Join(", ", Group.Fallen.Select(m => m.Name).DefaultIfEmpty(l.Pick("personne", "nobody")))}).",
                $"\"{action.GetText("target")}\" is not a dead member of the party ({string.Join(", ", Group.Fallen.Select(m => m.Name).DefaultIfEmpty(l.Pick("nobody", "nobody")))})."));
        spell = Spellcasting.Find(catalog, action.GetString("spell"));
        if (spell is null || !Resurrection.TargetsDead(spell))
            return LocalizedText.Create(l => l.Pick(
                $"sort inconnu ou qui ne ramène pas un mort : « {action.GetString("spell")} » (Retour à la vie, Rappel à la vie, Réincarnation, Résurrection suprême, Doux repos).",
                $"unknown spell, or one that does not bring back the dead: \"{action.GetString("spell")}\" (Revivify, Raise Dead, Reincarnate, True Resurrection, Gentle Repose)."));
        var casterName = action.GetText("caster") ?? Srd521Party.PriestCaster;
        if (!IsPriest(casterName))
        {
            caster = Group.FindLiving(casterName);
            if (caster is null && Group.FindFallen(casterName) is not null)
                return LocalizedText.Create(l => l.Pick($"{casterName} est mort et ne peut pas lancer de sort.", $"{casterName} is dead and cannot cast spells."));
        }
        return Group.CheckResurrect(caster, spell, dead, out _);
    }

    private GmActionResult ApplyResurrect(GmAction action)
    {
        if (ValidateResurrect(action, out var dead, out var spell, out var caster) is { } error)
            return new GmActionRejected(error);
        // Reincarnate rolls the new species, and a scroll beyond the reader's slots asks an ability check: the player confirms the roll like any other.
        Group.CheckResurrect(caster, spell!, dead!, out var plan);
        if (spell!.Effect is SpellSpecialEffect { Id: Resurrection.ReincarnateEffect } || plan?.ScrollCheckDc is not null)
            return new GmRollRequired(LocalizedText.Create(l => plan?.ScrollCheckDc is { } dc
                ? l.Pick($"Parchemin de {spell.Name[l]} sur {dead!.Name} : test de {RulesText.OfAbility(plan.Spell.Ability)} (DD {dc})", $"Scroll of {spell.Name[l]} over {dead!.Name}: {RulesText.Name(plan.Spell.Ability)[l]} check (DC {dc})")
                : l.Pick($"{spell.Name[l]} sur {dead!.Name} : 1d10 pour la nouvelle espèce", $"{spell.Name[l]} on {dead!.Name}: 1d10 for the new species")));
        var (failure, done) = Group.Resurrect(caster, spell, dead!, NoDice.Instance);
        return failure is not null ? new GmActionRejected(failure) : done!;
    }

    private GmRollResolution ResolveResurrect(GmAction action, IRandomSource random)
    {
        ValidateResurrect(action, out var dead, out var spell, out var caster);
        var (failure, done) = Group.Resurrect(caster, spell!, dead!, random);
        if (failure is not null)
            throw new LocalizedException(failure);
        return new GmRollResolution(done!.Note, done.Note, true) { Elapsed = done.Elapsed };
    }

    /// <summary>
    /// "resurrect &lt;caster|priest&gt; &lt;spell&gt; &lt;dead member&gt;": the player's command, on the hero's sheet (the dead are not
    /// on their own sheet's party). Null when <paramref name="words"/> is not that command.
    /// </summary>
    private LocalizedText? ResurrectCommand(string[] words, IRandomSource? random)
    {
        if (words.Length == 0 || RulesText.Normalize(words[0]) is not ("ressusciter" or "resurrect" or "ramener"))
            return null;
        var parts = words.Length > 1 ? words[1].Split(' ', StringSplitOptions.RemoveEmptyEntries) : [];
        if (parts.Length < 3)
            throw new LocalizedException("ressusciter <lanceur|prêtre> <sort> <mort> (ex. ressusciter mira revivify thorin)", "resurrect <caster|priest> <spell> <dead member> (e.g. resurrect mira revivify thorin)");
        var spell = Spellcasting.Find(catalog, parts[1]) ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Sort inconnu : « {parts[1]} ».", $"Unknown spell: \"{parts[1]}\".")));
        var dead = Group.FindFallen(string.Join(' ', parts.Skip(2))) ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick(
            $"« {string.Join(' ', parts.Skip(2))} » n'est pas un mort du groupe.", $"\"{string.Join(' ', parts.Skip(2))}\" is not a dead member of the party.")));
        Srd521PlayerCharacter? caster = null;
        if (!IsPriest(parts[0]))
            caster = Group.FindLiving(parts[0]) ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick($"« {parts[0]} » ne peut pas lancer le sort.", $"\"{parts[0]}\" cannot cast the spell.")));
        var (failure, done) = Group.Resurrect(caster, spell, dead, random ?? NoDice.Instance);
        return failure is not null ? throw new LocalizedException(failure) : done!.Note;
    }

    /// <summary>The dead of the party and what can bring each back, with the commands that do it: a section of the hero's sheet.</summary>
    private SheetSection? FallenSection()
    {
        if (!ReferenceEquals(Group.Hero, this))
            return null;
        var fallen = Group.Fallen.ToList();
        if (fallen.Count == 0)
            return null;
        var entries = fallen.Select(dead =>
        {
            var options = Group.BringBackOptions(dead);
            var minutes = dead.Sheet.MinutesDead;
            return new SheetEntry(LocalizedText.Invariant(dead.Name),
                LocalizedText.Create(l => (dead == Group.Hero ? l.Pick("le personnage est mort", "the character is dead") : l.Pick("mort", "dead"))
                    + (minutes is { } m ? l.Pick($", depuis {Rpg.Game.World.GameTime.Duration(m)[l]}", $", for {Rpg.Game.World.GameTime.Duration(m)[l]}") : "")),
                LocalizedText.Create(l => l.Pick("Peut revenir : ", "Can come back: ") + Group.BringBackText(dead)[l]))
            {
                Commands = [.. options.Select(o => new SheetCommand(
                    LocalizedText.Create(l => $"{o.Spell.Name[l]} ({o.Caster?.Name ?? l.Pick("prêtre PNJ", "NPC priest")}{(o.Scroll ? l.Pick(", parchemin", ", scroll") : "")})"),
                    $"resurrect {(o.Caster?.Name.Split(' ')[0] ?? Srd521Party.PriestCaster)} {o.Spell.Id} {dead.Name.Split(' ')[0]}",
                    o.Scroll ? LocalizedText.Create(l => l.Pick("Parchemin de sort : ni emplacement ni composante", "Spell Scroll: no slot, no component"))
                        : o.Caster is null ? LocalizedText.Create(l => l.Pick($"Prix : {Money.Gp(o.CostGp).Format(l)} (service et composante)", $"Price: {Money.Gp(o.CostGp).Format(l)} (service and component)"))
                        : LocalizedText.Create(l => l.Pick($"Composant : {Money.Gp(o.CostGp).Format(l)}", $"Component: {Money.Gp(o.CostGp).Format(l)}"))))],
            };
        }).ToList();
        return new SheetSection(new("Morts du groupe", "The party's dead"), entries);
    }
}
