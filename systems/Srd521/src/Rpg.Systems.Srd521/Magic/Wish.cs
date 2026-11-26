using Rpg.Systems.Srd521.Characters;

namespace Rpg.Systems.Srd521.Magic;

/// <summary>
/// Wish (milestone 2c). The SRD's "simplest use" — duplicating a spell of level 8 or lower, free of its normal requirements
/// including costly components — goes through the normal casting path (<see cref="Combat.Fight.CastWishSpell"/>), limited by
/// the game's rule to a spell with no costly component and a combat effect the engine plays. Every other use (object creation,
/// instant health, resistance, spell immunity, feat swap, roll redo, reshape reality) is cast plainly and narrated by the GM
/// (<see cref="Combat.Fight.AlterReality"/>).
/// <para>
/// The stress of a non-duplicate use is applied deterministically where the SRD gives numbers: Strength becomes
/// <see cref="WeakStrength"/> for 2d4 days (<see cref="WeaknessEffect"/>, read by <see cref="CharacterEvaluator"/>), the next
/// spells cast take Necrotic damage per level until the next Long Rest (<see cref="StressEffect"/>, applied in
/// <see cref="Combat.Fight.CastSpell"/> and <see cref="Combat.Fight.CastWishSpell"/>; cleared by <see cref="Rests.LongRest"/>),
/// and there is a 33 percent chance the character can never cast Wish again (<see cref="CharacterSheet.WishExhausted"/>,
/// permanent). The game's rule: the SRD's optional faster recovery (a full day of rest shortens the weakness by 2 days
/// instead of 1) is not modeled — the weakness simply runs out on the clock like any other timed effect.
/// </para>
/// </summary>
public static class Wish
{
    /// <summary>The spell id, and the special effect id of its "alter reality" uses.</summary>
    public const string Id = "wish";

    /// <summary>Weakened by the stress: Strength becomes <see cref="WeakStrength"/> (<c>Characters.CharacterEvaluator</c>), on the clock for 2d4 days.</summary>
    public const string WeaknessEffect = "ability:wish-weakness";

    /// <summary>Stressed: the next spells cast deal Necrotic damage per level (<c>Combat.Fight.CastSpell</c>), until the next Long Rest.</summary>
    public const string StressEffect = "ability:wish-stress";

    /// <summary>The Strength score imposed by the stress.</summary>
    public const int WeakStrength = 3;

    public static bool IsWeak(CharacterSheet sheet) => sheet.Effect(WeaknessEffect) is not null;

    public static bool IsStressed(CharacterSheet sheet) => sheet.Effect(StressEffect) is not null;
}
