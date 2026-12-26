using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Tactics;

namespace Rpg.Game.Settings;

/// <summary>The place a map is written for, and the fight about to be played there.</summary>
/// <param name="Place">Its name.</param>
/// <param name="Terrain">The land there, in words; null when unknown.</param>
/// <param name="Scene">What is happening there (the adventure scene, the last narration), may be empty.</param>
/// <param name="Fight">Who fights, as the game announces it.</param>
public sealed record MapRequest(string Place, string Description, string? Terrain, LightLevel Light, string Scene, string Fight, Language Language);

/// <summary>A map written for a place, or why there is none.</summary>
public sealed record MapWriting(TacticalMapDefinition? Map, int Attempts, IReadOnlyList<string> Errors);

/// <summary>
/// Writes the map of a place with the author model (<see cref="ModelRole.Author"/>) when a fight on a map breaks out where nobody drew one.
/// Models count characters badly: this one says what there is and on which squares (<see cref="Draft"/>), and the engine draws the rows. The
/// result is checked like a map of the content (<see cref="TacticalMapDefinition.Problems"/>), errors going back to the model up to <c>maxCorrections</c>.
/// </summary>
public static class MapWriter
{
    public const int DefaultMaxCorrections = 1;

    private const int MinWidth = 14, MaxWidth = 26, MinHeight = 10, MaxHeight = 18;

    /// <summary>The kinds of ground as the model names them, and how the map writes them.</summary>
    private static readonly IReadOnlyDictionary<string, char> Grounds = new Dictionary<string, char>
    {
        ["floor"] = '.', ["difficult"] = ',', ["water"] = '~', ["obstacle"] = 'o', ["wall"] = '#', ["door"] = '+', ["open-door"] = '/', ["locked-door"] = '=', ["pit"] = 'v',
    };

    /// <summary>What the model answers. Parts are drawn in order, the later over the earlier.</summary>
    public sealed record Draft(string Theme, int Width, int Height, bool Walled, IReadOnlyList<DraftPart> Parts, string Party, string Foes);

    /// <param name="Name">With its article ("the altar"); empty for what has no name worth telling.</param>
    /// <param name="Light">How far it shines brightly, in squares; 0: no light.</param>
    public sealed record DraftPart(string Name, string Ground, string Squares, int Light = 0);

    public static async Task<MapWriting> WriteAsync(ILlmProvider author, MapRequest request, int maxCorrections = DefaultMaxCorrections, CancellationToken cancellationToken = default)
    {
        var messages = new List<LlmMessage> { LlmMessage.System(Instructions(request.Language)), LlmMessage.User(Material(request)) };
        for (int attempt = 1; ; attempt++)
        {
            var response = await author.CompleteAsync(new LlmRequest([.. messages]) { JsonSchema = Schema }, cancellationToken);
            var (map, errors) = Read(response.Content, request.Language);
            if (map is not null || attempt > maxCorrections)
                return new(map, attempt, errors);
            messages.Add(LlmMessage.Assistant(response.Content));
            messages.Add(LlmMessage.User(ContentAuthoring.Correction(request.Language, errors)));
        }
    }

    /// <summary>The map an answer describes, or what is wrong with it for the model.</summary>
    public static (TacticalMapDefinition? Map, IReadOnlyList<string> Errors) Read(string answer, Language language)
    {
        Draft? draft;
        try
        {
            draft = JsonSerializer.Deserialize<Draft>(ContentAuthoring.ExtractJson(answer) ?? answer, ContentAuthoring.ImportJsonOptions);
        }
        catch (JsonException ex)
        {
            return (null, [$"unreadable JSON: {ex.Message}"]);
        }
        if (draft?.Parts is null || draft.Theme is null || draft.Party is null || draft.Foes is null)
            return (null, ["\"theme\", \"parts\", \"party\" and \"foes\" are required"]);
        if (draft.Width is < MinWidth or > MaxWidth || draft.Height is < MinHeight or > MaxHeight)
            return (null, [$"\"width\" goes from {MinWidth} to {MaxWidth}, \"height\" from {MinHeight} to {MaxHeight}"]);

        var errors = new List<string>();
        var cells = new char[draft.Height, draft.Width];
        for (int y = 0; y < draft.Height; y++)
            for (int x = 0; x < draft.Width; x++)
                cells[y, x] = draft.Walled && (x == 0 || y == 0 || x == draft.Width - 1 || y == draft.Height - 1) ? '#' : '.';
        // What goes over the edge is cut: a wood or a river does not stop there.
        IReadOnlyList<Cell> Inside(string what, string? squares)
        {
            if (CellRange.Parse(squares) is not { } all)
            {
                errors.Add($"{what}: \"{squares}\" is not squares (\"e5\", \"c3:e5\", \"c3:e5, g2\")");
                return [];
            }
            var inside = all.Where(c => c.X < draft.Width && c.Y < draft.Height).ToList();
            if (inside.Count == 0)
                errors.Add($"{what}: \"{squares}\" is off the map, whose last square is {new Cell(draft.Width - 1, draft.Height - 1)}");
            return inside;
        }

        var features = new List<MapFeatureDefinition>();
        var lights = new List<MapLightDefinition>();
        foreach (var part in draft.Parts)
        {
            var name = part.Name?.Trim() ?? "";
            var what = name.Length > 0 ? $"part \"{name}\"" : $"part of {part.Ground}";
            if (part.Ground is null || !Grounds.TryGetValue(part.Ground, out var ground))
            {
                errors.Add($"{what}: unknown ground \"{part.Ground}\" (known: {string.Join(", ", Grounds.Keys)})");
                continue;
            }
            var squares = Inside(what, part.Squares);
            if (squares.Count == 0)
                continue;
            foreach (var cell in squares)
                cells[cell.Y, cell.X] = ground;
            var written = string.Join(", ", squares);
            if (name.Length > 0)
                features.Add(new(LocalizedText.Invariant(name), written));
            // One light in the middle: a fire of four squares is one fire.
            if (part.Light > 0)
                lights.Add(new(squares[squares.Count / 2].ToString(), Math.Min(part.Light, 12), Math.Min(part.Light, 12) * 2));
        }
        var party = Inside("party", draft.Party);
        var foes = Inside("foes", draft.Foes);
        if (errors.Count > 0)
            return (null, errors);

        var map = new TacticalMapDefinition
        {
            Theme = draft.Theme,
            Rows = [.. Enumerable.Range(0, draft.Height).Select(y => new string([.. Enumerable.Range(0, draft.Width).Select(x => cells[y, x])]))],
            Party = string.Join(", ", party),
            Foes = string.Join(", ", foes),
            Features = features,
            Lights = lights,
        };
        errors.AddRange(map.Problems());
        if (errors.Count == 0 && party.Count(c => cells[c.Y, c.X] == '.') < 6)
            errors.Add("party: at least 6 squares of floor, side by side");
        return errors.Count == 0 ? (map, []) : (null, errors);
    }

    private static LlmJsonSchema Schema { get; } = new("battle_map", JsonSerializer.SerializeToElement(new JsonObject
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["theme"] = new JsonObject { ["type"] = "string", ["enum"] = Names(MapThemes.All) },
            ["width"] = Number(MinWidth, MaxWidth),
            ["height"] = Number(MinHeight, MaxHeight),
            ["walled"] = new JsonObject { ["type"] = "boolean" },
            ["parts"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["name"] = Text(),
                        ["ground"] = new JsonObject { ["type"] = "string", ["enum"] = Names(Grounds.Keys) },
                        ["squares"] = Text(),
                        ["light"] = Number(0, 12),
                    },
                    ["required"] = Names(["name", "ground", "squares", "light"]),
                    ["additionalProperties"] = false,
                },
            },
            ["party"] = Text(),
            ["foes"] = Text(),
        },
        ["required"] = Names(["theme", "width", "height", "walled", "parts", "party", "foes"]),
        ["additionalProperties"] = false,
    }));

    private static JsonObject Text() => new() { ["type"] = "string" };
    private static JsonObject Number(int from, int to) => new() { ["type"] = "integer", ["minimum"] = from, ["maximum"] = to };
    private static JsonArray Names(IEnumerable<string> names) => new([.. names.Select(n => (JsonNode)JsonValue.Create(n))]);

    public static string Instructions(Language l) => l.Pick(
        $$"""
        Tu dessines le terrain d'un combat pour un jeu de rôle, vu de dessus, sur une grille de cases de 1,50 m. Tu dis ce qu'il y a et sur quelles cases ; le moteur dessine.

        Cases : la colonne en lettres depuis la gauche (a, b, c… z), puis la ligne depuis le haut (1, 2, 3…). « e5 » est une case, « c3:e5 » un rectangle, « c3:e5, g2 » les deux.

        Réponds par un unique objet JSON :
        - « theme » : le genre de lieu. « width » ({{MinWidth}} à {{MaxWidth}}) et « height » ({{MinHeight}} à {{MaxHeight}}) : sa taille en cases. « walled » : true si des murs l'entourent (intérieur).
        - « parts » : 5 à 14 éléments, dessinés dans l'ordre, les suivants par-dessus. « name » : le nom avec son article (« l'autel », « le puits »), vide pour ce qui n'a rien de remarquable. « ground » : floor (sol libre), difficult (terrain difficile : éboulis, broussailles), water (eau peu profonde), obstacle (bloque le passage, pas la vue : table, rocher bas), wall (bloque le passage et la vue), door, open-door, locked-door, pit (fosse). « squares » : ses cases. « light » : à combien de cases il éclaire vivement (feu 4, torche 4, bougie 1), 0 s'il n'éclaire pas.
        - « party » : le rectangle où commence le groupe, au moins 6 cases libres. « foes » : celui des ennemis, à 5 cases ou plus du groupe, au moins 9 cases libres.

        Règles :
        - Dessine ce que dit la description : ce qui y est nommé doit être sur la carte. N'ajoute que ce qui irait de soi dans un tel lieu.
        - De la place pour bouger : au moins les deux tiers de sol libre, des passages de 2 cases de large, un chemin à pied entre le groupe et les ennemis.
        - Quelques obstacles ou murs où s'abriter, répartis, jamais sur les cases de départ.
        - Ne révèle rien que les personnages ne voient pas (piège, porte dérobée, créature cachée).
        - Les noms en français.
        """,
        $$"""
        You draw the ground of a fight for a roleplaying game, seen from above, on a grid of 5-foot squares. You say what there is and on which squares; the engine draws it.

        Squares: the column in letters from the left (a, b, c… z), then the row from the top (1, 2, 3…). "e5" is a square, "c3:e5" a rectangle, "c3:e5, g2" both.

        Answer with a single JSON object:
        - "theme": the kind of place. "width" ({{MinWidth}} to {{MaxWidth}}) and "height" ({{MinHeight}} to {{MaxHeight}}): its size in squares. "walled": true when walls surround it (indoors).
        - "parts": 5 to 14 elements, drawn in order, the later over the earlier. "name": the name with its article ("the altar", "the well"), empty for what is not worth naming. "ground": floor (free), difficult (rubble, undergrowth), water (shallow), obstacle (stops movement, not sight: a table, a low rock), wall (stops movement and sight), door, open-door, locked-door, pit. "squares": its squares. "light": how many squares away it shines brightly (a fire 4, a torch 4, a candle 1), 0 when it gives no light.
        - "party": the rectangle the party starts in, at least 6 free squares. "foes": the foes', 5 squares or more from the party, at least 9 free squares.

        Rules:
        - Draw what the description says: what it names must be on the map. Add only what goes without saying in such a place.
        - Room to move: at least two thirds of free floor, passages 2 squares wide, a way on foot between the party and the foes.
        - A few obstacles or walls to take cover behind, spread out, never on the starting squares.
        - Reveal nothing the characters do not see (a trap, a secret door, a hidden creature).
        - Names in English.
        """);

    public static string Material(MapRequest request)
    {
        var l = request.Language;
        var sb = new StringBuilder();
        sb.AppendLine(l.Pick($"Le lieu : {request.Place}. {request.Description}", $"The place: {request.Place}. {request.Description}"));
        if (request.Terrain is { Length: > 0 } terrain)
            sb.AppendLine(l.Pick($"Terrain : {terrain}.", $"Terrain: {terrain}."));
        sb.AppendLine(request.Light switch
        {
            LightLevel.Bright => l.Pick("Il y fait clair.", "It is well lit."),
            LightLevel.Dim => l.Pick("La lumière y est faible.", "The light is dim."),
            _ => l.Pick("Il y fait noir, sauf ce que tu éclaires.", "It is dark, but for the lights you set."),
        });
        if (request.Scene.Length > 0)
            sb.AppendLine(l.Pick($"Ce qui s'y passe : {request.Scene}", $"What is happening there: {request.Scene}"));
        sb.AppendLine(l.Pick($"Le combat : {request.Fight}", $"The fight: {request.Fight}"));
        return sb.ToString().TrimEnd();
    }
}
