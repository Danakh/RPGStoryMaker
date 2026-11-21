using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;
using static Rpg.Systems.Srd521.Game.Srd521GameRules;

namespace Rpg.Systems.Srd521.Game;

/// <summary>What the character does with a light source (light_source's "state").</summary>
public enum LightSourceState
{
    InHand,
    OnGround,
    Stowed,
}

/// <summary>
/// Light and sight out of fights: where the character is and how lit it is (<see cref="Perceive"/>), what they see with
/// their lights and Darkvision (<see cref="Vision"/>) — told to the GM on the sheet and in <see cref="Situation"/>, applied
/// to Wisdom (Perception) and Intelligence (Investigation) checks —, light sources held, set down and picked up.
/// </summary>
public sealed partial class Srd521PlayerCharacter
{
    private Surroundings _surroundings = Surroundings.Unknown;

    /// <summary>The light where the character is, before their own lights.</summary>
    public LightLevel Ambient => _surroundings.Light;

    /// <summary>The character is outdoors by day (<see cref="Surroundings.Sunlight"/>).</summary>
    public bool Sunlit => _surroundings.Sunlight;

    /// <summary>
    /// Keeps the place and its light. Items set down at the character's feet (a lamp to free a hand) are taken back when
    /// they leave: a light source lit in hand (a weapon put away if needed), the rest into the pack — to leave something
    /// behind on purpose, the GM uses leave_item. Arriving where the character sees nothing is noticed, with the light
    /// sources in their pack.
    /// </summary>
    public LocalizedText Perceive(Surroundings surroundings)
    {
        var previous = _surroundings;
        _surroundings = surroundings;
        LocalizedText? taken = null;
        if (Sheet.Ground.Count == 0)
        {
            if (Sheet.GroundPlace is not null)
                Sheet = Sheet with { GroundPlace = null };
        }
        else if (Sheet.GroundPlace is null)
            Sheet = Sheet with { GroundPlace = surroundings.Place };
        else if (Sheet.GroundPlace != surroundings.Place && _fight is null)
            taken = TakeBackGround();

        bool arrived = previous != Surroundings.Unknown && previous != surroundings;
        var dark = arrived && _fight is null && !Sheet.Dead && Ambient != LightLevel.Bright && SeenAround(Stats()) == LightLevel.Darkness
            ? DarkNotice() : null;
        if (taken is null && dark is null)
            return LocalizedText.Empty;
        return LocalizedText.Create(l => string.Join(" ", new[] { taken?[l], dark?[l] }.Where(t => t is not null)));
    }

    /// <summary>Takes back everything set down at the character's feet (they are leaving): "En partant, Mira reprend …".</summary>
    private LocalizedText TakeBackGround()
    {
        var notes = new List<LocalizedText>();
        foreach (var entry in Sheet.Ground.ToList())
        {
            var item = catalog.Items.GetValueOrDefault(entry.ItemId);
            for (int i = 0; i < entry.Quantity; i++)
            {
                var (sheet, note) = Equipment.PickUp(Sheet, catalog, entry.ItemId, inHand: i == 0 && Vision.IsLightSource(item));
                Sheet = sheet;
                if (i == 0)
                    notes.Add(note);
            }
        }
        Sheet = Sheet with { Ground = [], GroundPlace = null };
        return LocalizedText.Create(l => l.Pick($"En partant, {Sheet.Name} reprend ce qu'il avait posé au sol. ", $"Leaving, {Sheet.Name} takes back what they had set down. ")
            + string.Join(" ", notes.Select(n => n[l])));
    }

    /// <summary>"Mira ne voit rien ici (Ténèbres) ; dans son sac : Lampe." — or "dans les sacs du groupe : Lampe, Torche (Thorin)".</summary>
    private LocalizedText DarkNotice()
    {
        var unlit = PartyUnlitLights();
        return LocalizedText.Create(l => l.Pick($"{Sheet.Name} ne voit rien ici (Ténèbres, sans lumière ni Vision dans le noir)", $"{Sheet.Name} sees nothing here (Darkness, without light or Darkvision)")
            + (unlit.Count == 0 ? "." : l.Pick(" ; ", "; ") + PackLightsLabel(unlit, l) + "."));
    }

    /// <summary>"dans son sac : Lampe" when they are all the character's, else "dans les sacs du groupe : Lampe, Torche (Mira)".</summary>
    private string PackLightsLabel(IReadOnlyList<(Srd521PlayerCharacter Member, ItemDefinition Item)> unlit, Language l) =>
        (unlit.All(u => u.Member == this) ? l.Pick("dans son sac : ", "in their pack: ") : l.Pick("dans les sacs du groupe : ", "in the party's packs: "))
        + string.Join(", ", unlit.Select(u => OwnedLabel(u.Member, u.Item.Name[l])));

    /// <summary>The light sources in the packs of the living party, the character's first.</summary>
    private IReadOnlyList<(Srd521PlayerCharacter Member, ItemDefinition Item)> PartyUnlitLights() =>
        PartyMembers.SelectMany(m => Vision.UnlitLights(m.Sheet, catalog).Select(i => (m, i))).ToList();

    /// <summary>
    /// In a darkness the character cannot see in, with a light source in a pack: lighting it ("J'allume ma lampe.", or
    /// "Mira, allume ta lampe." when only a companion has one).
    /// </summary>
    public IReadOnlyList<LocalizedText> SuggestedInputs => [.. LightInputs, .. RestInputs];

    private IReadOnlyList<LocalizedText> LightInputs =>
        _fight is null && !Sheet.Dead && Ambient != LightLevel.Bright && SeenAround(Stats()) == LightLevel.Darkness
        // Not a second light of the kind a member already holds lit (a candle burning, another in the pack): it would not
        // light further, and the automatic player sent "I light my candle" again and again (Claude Haiku, 2026-11-21).
        // A light that reaches what the character looks at around them first (Vision.Around): Pip's Burglar's Pack holds
        // candles and a Hooded Lantern, and a candle lights 5 feet.
        // Nor a lamp out of oil with none in the pack (Mira's empty Lamp was offered in every dark scene).
        && PartyUnlitLights().Where(u => !u.Member.Sheet.Inventory.Any(e => e.Equipped && e.ItemId == u.Item.Id)
                && (u.Item is not GearDefinition gear || LightSources.CanBurn(u.Member.Sheet, gear)))
            .OrderByDescending(u => ((u.Item as GearDefinition)?.Light?.Bright ?? 0) >= Vision.Around).ToList() is { Count: > 0 } unlit
            ? [unlit[0] is var (member, item) && member == this
                ? LocalizedText.Create(l => l.Pick($"J'allume ma {Lower(item.Name[l])}.", $"I light my {Lower(item.Name[l])}."))
                : LocalizedText.Create(l => l.Pick($"{member.Name}, allume ta {Lower(item.Name[l])}.", $"{member.Name}, light your {Lower(item.Name[l])}."))]
            : [];

    /// <summary>
    /// A rest when a member of the party has half of their Hit Points or less: a Short Rest while one of the wounded has a
    /// Hit Point Die to spend, else a Long Rest. Worded so that <see cref="MissedIntent"/> hears a rest.
    /// </summary>
    private IReadOnlyList<LocalizedText> RestInputs
    {
        get
        {
            if (_fight is not null || Sheet.Dead)
                return [];
            var wounded = PartyMembers.Where(m => m.Sheet.CurrentHitPoints * 2 <= m.Stats().MaxHitPoints).ToList();
            if (wounded.Count == 0)
                return [];
            return wounded.Any(m => m.Sheet.ExpendedHitDice < m.Sheet.Level)
                ? [new("Je prends un repos court pour panser les blessures.", "I take a short rest to tend the wounds.")]
                : [new("Je m'installe pour une nuit de sommeil (repos long).", "I settle down for a night's sleep (long rest).")];
        }
    }

    private static string Lower(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>How the character sees around them now, with the party's lights and their Darkvision (outside fights).</summary>
    internal LightLevel Sees => SeenAround(Stats());

    /// <summary>Whether the character is in a fight (the fight tells what each combatant sees).</summary>
    internal bool InFightNow => _fight is not null;

    /// <summary>"voit normalement", "Lumière faible (Vision dans le noir 18 m)", "rien (Ténèbres)": what the character sees, for the party's sight line.</summary>
    internal string SightSummary(Language l)
    {
        var stats = Stats();
        var darkvision = stats.Darkvision > 0 ? l.Pick($" (Vision dans le noir {RulesText.Distance(stats.Darkvision, l)})", $" (Darkvision {RulesText.Distance(stats.Darkvision, l)})") : "";
        return SeenAround(stats) switch
        {
            LightLevel.Bright => l.Pick("voit normalement", "sees normally") + darkvision,
            LightLevel.Dim => l.Pick("voit en Lumière faible", "sees in Dim Light") + darkvision,
            _ => l.Pick("ne voit rien", "sees nothing"),
        };
    }

    /// <summary>How the character sees what is around them (a room, <see cref="Vision.Around"/>): bright, dim, or nothing.</summary>
    private LightLevel SeenAround(CharacterStats stats) =>
        Vision.Seen(Vision.LightAt(Ambient, PartyLights(), Vision.Around), stats.Darkvision, Vision.Around);

    /// <summary>
    /// The lights around the character: their own, then their living companions' (the party stands together), named after
    /// the companion who brings them ("Lampe (Mira)").
    /// </summary>
    private IReadOnlyList<CarriedLight> PartyLights()
    {
        var lights = Vision.Lights(Sheet, catalog).ToList();
        foreach (var member in PartyMembers.Where(p => p != this))
            lights.AddRange(Vision.Lights(member.Sheet, catalog).Select(x => x with
            {
                Name = LocalizedText.Create(l => OwnedLabel(member, x.Name[l])),
                Held = false,
            }));
        // Followers carrying a light (npc_light) stand with the party too.
        foreach (var follower in Followers)
            if (follower.Npc.Light is { } light && Vision.FollowerLight(follower.Name, light, catalog) is { } carried)
                lights.Add(carried);
        return lights;
    }

    /// <summary>For the GM, when the place is not brightly lit: the light, the character's lights and Darkvision, what they see.</summary>
    private string? SightLine(CharacterStats stats, Language l)
    {
        if (Ambient == LightLevel.Bright)
            return null;
        var lights = PartyLights();
        var parts = new List<string> { Vision.Name(Ambient)[l] + l.Pick(" ici", " here") };
        parts.AddRange(lights.Select(x => Vision.Describe(x)[l]));
        if (stats.Darkvision > 0)
            parts.Add(l.Pick($"Vision dans le noir {RulesText.Distance(stats.Darkvision, l)}", $"Darkvision {RulesText.Distance(stats.Darkvision, l)}"));
        var seen = SeenAround(stats);
        parts.Add(seen switch
        {
            LightLevel.Bright => l.Pick("il voit normalement autour de lui", "they see normally around them")
                + (lights.Count > 0 && Ambient == LightLevel.Darkness && stats.Darkvision == 0
                    ? l.Pick($", rien au-delà de {RulesText.Distance(lights.Max(x => x.Light.Reach), l)}", $", nothing beyond {RulesText.Distance(lights.Max(x => x.Light.Reach), l)}") : ""),
            LightLevel.Dim => (lights.Count == 0 && Ambient == LightLevel.Darkness
                    ? l.Pick("il voit en nuances de gris, sans couleurs, ", "they see in shades of gray, without colors, ") : "")
                + l.Pick("Visibilité réduite : Désavantage aux tests de Sagesse (Perception) basés sur la vue", "Lightly Obscured: Disadvantage on Wisdom (Perception) checks relying on sight"),
            _ => l.Pick($"il ne voit RIEN (Aveuglé dès qu'il tente de voir) : décris seulement ce qu'il entend, sent et touche, aucun test qui demande la vue",
                $"they see NOTHING (Blinded when trying to see): only describe what they hear, smell and touch, no check that needs sight"),
        });
        if (seen != LightLevel.Bright && PartyUnlitLights() is { Count: > 0 } unlit)
            parts.Add(PackLightsLabel(unlit, l)
                + (unlit.All(u => u.Member == this)
                    ? l.Pick(" (à allumer : light_source)", " (to light: light_source)")
                    : l.Pick($" (à allumer : light_source, « {GmAction.ActorParameter} » = qui la porte)", $" (to light: light_source, \"{GmAction.ActorParameter}\" = who carries it)")));
        return l.Pick("Vision : ", "Sight: ") + string.Join(" ; ", parts) + ".";
    }

    /// <summary>Stressed at the end of the GM conversation when the character sees nothing.</summary>
    public LocalizedText Situation
    {
        get
        {
            if (Ambient == LightLevel.Bright || Sheet.Dead || _fight is not null)
                return LocalizedText.Empty;
            var stats = Stats();
            return SeenAround(stats) == LightLevel.Darkness
                ? LocalizedText.Create(l => l.Pick(
                    $"{Sheet.Name} est dans les Ténèbres sans lumière ni Vision dans le noir : il ne voit rien, décris seulement ce qu'il entend, sent et touche.",
                    $"{Sheet.Name} is in Darkness without light or Darkvision: they see nothing, only describe what they hear, smell and touch."))
                : LocalizedText.Empty;
        }
    }

    /// <summary>Wisdom (Perception) checks in Dim Light, Perception and Intelligence (Investigation) checks in Darkness: Disadvantage.</summary>
    private void AddSightPenalty(D20TestSetup setup)
    {
        if (Ambient == LightLevel.Bright || setup.Spec.Kind != D20TestKind.AbilityCheck || setup.Spec.Skill is not (Skill.Perception or Skill.Investigation))
            return;
        var seen = SeenAround(Stats());
        if (seen == LightLevel.Darkness)
            setup.AddAdvantage(new("Visibilité nulle (Ténèbres)", "Heavily Obscured (Darkness)"), RollMode.Disadvantage);
        else if (seen == LightLevel.Dim && setup.Spec.Skill == Skill.Perception)
            setup.AddAdvantage(new("Visibilité réduite (Lumière faible)", "Lightly Obscured (Dim Light)"), RollMode.Disadvantage);
    }

    /// <summary>Items set down here, for the GM ("Au sol : Torche (allumée).").</summary>
    private string? GroundLine(Language l) => Sheet.Ground.Count == 0 ? null
        : l.Pick("Posé au sol ici : ", "Set down on the ground here: ") + string.Join(", ", Sheet.Ground.Select(e => GroundLabel(e, l)))
            + l.Pick(" (repris en partant ; pour le laisser ici : leave_item).", " (taken back when leaving; to leave it here: leave_item).");

    private string GroundLabel(InventoryEntry entry, Language l)
    {
        var item = catalog.Items.GetValueOrDefault(entry.ItemId);
        return Quantity(item?.Name[l] ?? entry.ItemId, entry.Quantity) + (Vision.IsLightSource(item) ? l.Pick(" (allumée", " (lit") + BurnTime(item, l) + ")" : "");
    }

    /// <summary>", encore 45 min" for a lit source that burns out; "" otherwise.</summary>
    private string BurnTime(ItemDefinition? item, Language l) =>
        item is GearDefinition gear && LightSources.MinutesLeft(Sheet, gear) is { } left
            ? left == 0 ? l.Pick(", vide", ", empty") : l.Pick(", encore ", ", ") + GameTime.Duration(left)[l] + l.Pick("", " left")
            : "";

    /// <summary>
    /// The sheet's "Light" tile when the place is not brightly lit: how the character sees around them (with their lights,
    /// their companions' and Darkvision); the place's own light in the hint.
    /// </summary>
    private SheetEntry? LightTile(CharacterStats stats)
    {
        if (Ambient == LightLevel.Bright)
            return null;
        var seen = SeenAround(stats);
        var lights = PartyLights();
        return new SheetEntry(new("Lumière", "Light"), Vision.Name(seen), LocalizedText.Create(l => l.Pick("Ici : ", "Here: ") + Vision.Name(Ambient)[l] + ". "
            + seen switch
            {
                LightLevel.Bright => l.Pick("Vous voyez normalement autour de vous", "You see normally around you"),
                LightLevel.Dim => l.Pick("Visibilité réduite : Désavantage aux tests de Sagesse (Perception)", "Lightly Obscured: Disadvantage on Wisdom (Perception) checks"),
                _ => l.Pick("Vous ne voyez rien : prenez une source de lumière en main", "You see nothing: take a light source in hand"),
            } + (lights.Count > 0 ? " — " + string.Join(", ", lights.Select(x => x.Name[l])) : "")));
    }

    /// <summary>Buttons of a light source: out of fights take it in hand lit / set it down; in a fight the same as fight commands.</summary>
    private IReadOnlyList<SheetCommand> LightCommands(ItemDefinition item, bool equipped)
    {
        if (_fight is not { } fight)
            return equipped
                ?
                [
                    new SheetCommand(new("Poser", "Set down"), $"drop {item.Id}", new("Posée au sol, elle reste allumée et éclaire toujours", "Set down on the ground, it stays lit and still lights")),
                    new SheetCommand(new("Éteindre", "Put out"), $"putout {item.Id}", new("Éteinte et rangée dans le sac", "Put out and stowed in the pack")),
                    .. HoodCommand(item, CommandColor.None),
                    .. RefillCommand(item),
                ]
                : [new SheetCommand(new("Allumer", "Light"), $"equip {item.Id}", new("En main (une main), allumée ; range une arme si besoin", "In hand (one hand), lit; puts a weapon away if needed")),
                   .. RefillCommand(item)];
        if (equipped)
            return
            [
                .. fight.CanDrop
                    ? [new SheetCommand(new("Poser", "Set down"), $"drop {item.Id}", new("Gratuit : posée au sol, elle éclaire toujours (une main libérée)", "Free: set down on the ground, it still lights (a hand freed)"))]
                    : Array.Empty<SheetCommand>(),
                .. fight.CanHood ? HoodCommand(item, CommandColor.Green) : [],
            ];
        return HandlingCommand(fight, item, new("Allumer", "Light"), $"draw {item.Id}", new("prendre la source de lumière allumée dans une main libre", "take the light source, lit, in a free hand"));
    }

    /// <summary>"Baisser la capote" / "Relever la capote" for a lit Hooded Lantern; in a fight a Bonus Action (<paramref name="color"/>).</summary>
    private IReadOnlyList<SheetCommand> HoodCommand(ItemDefinition item, CommandColor color)
    {
        if (item is not GearDefinition { Light.Hooded: { } hooded })
            return [];
        var cost = color == CommandColor.None ? LocalizedText.Empty : new LocalizedText("Action Bonus : ", "Bonus Action: ");
        return Sheet.HoodsLowered.Contains(item.Id)
            ? [new SheetCommand(new("Relever la capote", "Raise the hood"), $"hood {item.Id}", LocalizedText.Create(l => cost[l] + l.Pick("elle éclaire de nouveau pleinement", "it lights fully again")), color)]
            : [new SheetCommand(new("Baisser la capote", "Lower the hood"), $"hood {item.Id}", LocalizedText.Create(l => cost[l]
                + l.Pick($"Lumière faible sur {RulesText.Distance(hooded.Reach, l)} seulement (se faire discret)", $"Dim Light within {RulesText.Distance(hooded.Reach, l)} only (keep a low profile)")), color)];
    }

    /// <summary>"Remplir" for a Lamp or lantern that is not full, with a flask of its fuel in the pack (out of fights).</summary>
    private IReadOnlyList<SheetCommand> RefillCommand(ItemDefinition item)
    {
        if (item is not GearDefinition { Light: { Fuel: { } fuel, Minutes: { } full } } source || LightSources.MinutesLeft(Sheet, source) is not { } left || left >= full
            || !Sheet.Inventory.Any(e => e.ItemId == fuel && !e.Equipped))
            return [];
        var fuelName = catalog.Items.GetValueOrDefault(fuel)?.Name ?? LocalizedText.Invariant(fuel);
        return [new SheetCommand(new("Remplir", "Refill"), $"refill {item.Id}", LocalizedText.Create(l => l.Pick(
            $"Verser une flasque de {Lower(fuelName[l])} : {GameTime.Duration(full)[l]} de lumière (ce qui reste dedans est perdu)",
            $"Pour in a flask of {Lower(fuelName[l])}: {GameTime.Duration(full)[l]} of light (what is left in it is lost)")))];
    }

    /// <summary>Buttons of an item lying on the ground.</summary>
    private IReadOnlyList<SheetCommand> GroundCommands(ItemDefinition item)
    {
        if (_fight is not { } fight)
            return
            [
                new SheetCommand(new("Ramasser", "Pick up"), $"pickup {item.Id}", new("En main (une main) ; range une arme si besoin", "In hand (one hand); puts a weapon away if needed")),
                new SheetCommand(new("Éteindre", "Put out"), $"putout {item.Id}", new("Éteinte et rangée dans le sac", "Put out and stowed in the pack")),
            ];
        return HandlingCommand(fight, item, new("Ramasser", "Pick up"), $"pickup {item.Id}", new("la prendre dans une main libre", "take it in a free hand"));
    }

    /// <summary>A fight button taking <paramref name="item"/> in a free hand: a manipulation (green), else the Utilize action (orange).</summary>
    private IReadOnlyList<SheetCommand> HandlingCommand(Fight fight, ItemDefinition item, LocalizedText label, string command, LocalizedText hint)
    {
        if (fight.WeaponHandlingCost is not { } cost || !Equipment.FitsInFreeHands(fight.ResultingSheet, catalog, item))
            return [];
        var (spent, color) = cost == HandlingCost.Manipulation
            ? (new LocalizedText("Manipulation", "Manipulation"), CommandColor.Green)
            : (new LocalizedText("Action : Utilisation", "Action: Utilize"), CommandColor.Orange);
        return [new SheetCommand(label, command, LocalizedText.Create(l => spent[l] + l.Pick(" : ", ": ") + hint[l]), color)];
    }

    /// <summary>Ground entries of the sheet's equipment section.</summary>
    private IEnumerable<SheetEntry> GroundEntries() => Sheet.Ground.Select(e =>
    {
        var item = catalog.Items.GetValueOrDefault(e.ItemId);
        return new SheetEntry(item?.Name ?? LocalizedText.Invariant(e.ItemId),
            LocalizedText.Create(l => (e.Quantity > 1 ? $"×{e.Quantity} — " : "") + l.Pick("au sol", "on the ground") + (Vision.IsLightSource(item) ? l.Pick(", allumée", ", lit") + BurnTime(item, l) : "")))
        {
            Commands = item is null ? [] : GroundCommands(item),
        };
    });

    /// <summary>"Éteindre la torche": a light source in hand or on the ground, put out and stowed in the pack (out of fights).</summary>
    private (CharacterSheet Sheet, LocalizedText Note) PutOut(string name)
    {
        if (Equipment.FindOwned(Sheet, catalog, name) is { } held && Vision.IsLightSource(held) && Sheet.Inventory.Any(e => e.ItemId == held.Id && e.Equipped))
        {
            var (dropped, _) = Equipment.Drop(Sheet, catalog, held.Id);
            return Equipment.PickUp(dropped, catalog, held.Id, inHand: false);
        }
        return Equipment.PickUp(Sheet, catalog, name, inHand: false);
    }

    private LocalizedText? ValidateLightSource(GmAction action)
    {
        if (action.GetText("item") is not { } name)
            return Missing("item");
        if (ParseLightState(action.GetString("state")) is null)
            return Invalid("state", action.GetString("state"));
        var item = Equipment.FindOwned(Sheet, catalog, name) ?? Equipment.FindOnGround(Sheet, catalog, name);
        if (!Vision.IsLightSource(item))
        {
            var owned = Sheet.Inventory.Concat(Sheet.Ground).Select(e => catalog.Items.GetValueOrDefault(e.ItemId)).Where(Vision.IsLightSource).OfType<ItemDefinition>().Distinct().ToList();
            return LocalizedText.Create(l => l.Pick(
                $"{Sheet.Name} n'a pas de source de lumière « {name} ». Sources de lumière possédées : {(owned.Count == 0 ? "aucune" : string.Join(", ", owned.Select(i => i.Name[l])))}.",
                $"{Sheet.Name} has no light source \"{name}\". Light sources owned: {(owned.Count == 0 ? "none" : string.Join(", ", owned.Select(i => i.Name[l])))}."));
        }
        return null;
    }

    private GmActionResult ApplyLightSource(GmAction action)
    {
        var name = action.GetText("item")!;
        var item = (Equipment.FindOwned(Sheet, catalog, name) ?? Equipment.FindOnGround(Sheet, catalog, name))!;
        bool held = Sheet.Inventory.Any(e => e.ItemId == item.Id && e.Equipped);
        bool lying = Sheet.Ground.Any(e => e.ItemId == item.Id);
        bool packed = Sheet.Inventory.Any(e => e.ItemId == item.Id && !e.Equipped);
        (CharacterSheet Sheet, LocalizedText Note)? result = ParseLightState(action.GetString("state")) switch
        {
            LightSourceState.InHand when held => null,
            LightSourceState.InHand => Equipment.Equip(Sheet, catalog, item.Id),
            LightSourceState.OnGround when held => Equipment.Drop(Sheet, catalog, item.Id),
            LightSourceState.OnGround when lying || !packed => null,
            LightSourceState.OnGround => Equipment.Drop(Equipment.Equip(Sheet, catalog, item.Id).Sheet, catalog, item.Id),
            _ when !held && !lying => null,
            _ => PutOut(item.Id),
        };
        if (result is not { } changed)
            return new GmActionApplied(LocalizedText.Empty);
        Sheet = changed.Sheet;
        var note = TendLights(changed.Note);
        Perceive(_surroundings); // what was set down lies here
        return new GmActionApplied(note);
    }

    private static LightSourceState? ParseLightState(string? text) =>
        text is null ? null
        : LightStates.Where(s => SameName(text, s.Label.French) || SameName(text, s.Label.English)).Select(s => (LightSourceState?)s.State).FirstOrDefault();

    /// <summary>Words announcing that a light is lit (normalized, either language).</summary>
    private static readonly HashSet<string> LightingWords = new(StringComparer.Ordinal)
    {
        "allume", "allumer", "allumes", "allumez", "rallume", "rallumer", "light", "lights", "kindle", "kindles", "brandis", "brandit",
    };

    /// <summary>
    /// A light source the character owns but does not hold, named in the player's input with a lighting word ("j'allume une
    /// torche et je descends"), without a light_source action.
    /// </summary>
    private LocalizedText? MissedLight(string[] words, IReadOnlyList<GmAction> actions)
    {
        if (!words.Any(LightingWords.Contains) || actions.Any(a => a.Type == LightSource))
            return null;
        var named = Vision.UnlitLights(Sheet, catalog)
            .Concat(Sheet.Ground.Select(e => catalog.Items.GetValueOrDefault(e.ItemId)).Where(Vision.IsLightSource).OfType<ItemDefinition>())
            .FirstOrDefault(i => new[] { i.Name.French, i.Name.English }.Any(n => Words(n) is { Length: > 0 } w && words.Contains(w[0])));
        // One already burns in hand ("I light my candle" with a candle lit and others in the pack): nothing forgotten.
        if (named is null || Sheet.Inventory.Any(e => e.Equipped && e.ItemId == named.Id))
            return null;
        return LocalizedText.Create(l => l.Pick(
            $"le joueur allume {named.Name[l]} : ajoute l'action {LightSource} (state « {LightStates[0].Label[l]} »). Si le personnage ne l'allume pas, renvoie ta réponse telle quelle.",
            $"the player lights {named.Name[l]}: add the {LightSource} action (state \"{LightStates[0].Label[l]}\"). If the character does not light it, send your answer again unchanged."));
    }
}
