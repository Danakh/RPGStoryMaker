using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// A family of the GM's actions: what it offers now, what each of its actions checks and what it does. A new action of the
/// engine is written in one class, listed once in <see cref="ActionCatalog"/>.
/// </summary>
internal abstract class ActionFamily(GameEngine engine) : EnginePart(engine)
{
    /// <summary>The actions offered to the GM as the game stands, in the order of the prompt.</summary>
    public abstract IEnumerable<GmActionDefinition> Definitions();

    /// <summary>What <see cref="Definitions"/> depends on that play changes, as a text: the catalog is built again when it differs.</summary>
    public virtual string Offer => "";

    /// <summary>
    /// An action of the family that is not always offered but that the GM may name all the same: <see cref="Validate"/> then
    /// says why it cannot be done. Any other action that is not offered is unknown.
    /// </summary>
    public virtual bool Knows(string type) => false;

    /// <summary>Why <paramref name="action"/> cannot be done; null when it can.</summary>
    /// <param name="world">The world as the earlier actions of the same answer leave it: a copy, to which a family whose actions
    /// change the world applies them, so that an answer may create an NPC and update it right away.</param>
    public abstract LocalizedText? Validate(GmAction action, WorldState world);

    /// <summary>Does <paramref name="action"/> in the game.</summary>
    public abstract GmActionResult Apply(GmAction action);
}
