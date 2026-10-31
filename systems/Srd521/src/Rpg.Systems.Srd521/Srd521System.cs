using Rpg.Core.Systems;
using Rpg.Localization;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521;

/// <summary>System Reference Document 5.2.1 (fifth edition compatible rules), English and official French translation.</summary>
public sealed class Srd521System : IRuleSystem
{
    public const string SystemId = "srd-5.2.1";

    public static Srd521System Instance { get; } = new();

    public string Id => SystemId;

    public LocalizedText Name { get; } = new("SRD 5.2.1 (compatible 5E)", "SRD 5.2.1 (5E compatible)");

    public LocalizedText Description { get; } = new(
        "Règles de la cinquième édition (version 2024) issues du Document de Référence du Système 5.2.1.",
        "Fifth edition rules (2024 version) from the System Reference Document 5.2.1.");

    /// <summary>Official attribution statements, verbatim from the legal page of each document.</summary>
    public LocalizedText Attribution { get; } = new(
        "Cette œuvre inclut du matériel issu du System Reference Document 5.2.1 (« SRD 5.2.1 ») de Wizards of the Coast LLC, disponible à l’adresse https://www.dndbeyond.com/srd. Le SRD 5.2.1 est régi par la Licence Creative Commons Attribution 4.0 International, disponible à l’adresse https://creativecommons.org/licenses/by/4.0/legalcode.",
        "This work includes material from the System Reference Document 5.2.1 (“SRD 5.2.1”) by Wizards of the Coast LLC, available at https://www.dndbeyond.com/srd. The SRD 5.2.1 is licensed under the Creative Commons Attribution 4.0 International License, available at https://creativecommons.org/licenses/by/4.0/legalcode.");

    public IReadOnlyList<ReferenceDocument> Documents { get; } =
    [
        new(Language.English, new("System Reference Document 5.2.1", "System Reference Document 5.2.1"), "systems/Srd521/docs/SRD_CC_v5.2.1.pdf"),
        new(Language.French, new("Document de Référence du Système 5.2.1", "Document de Référence du Système 5.2.1 (French)"), "systems/Srd521/docs/FR_SRD_CC_v5.2.1.pdf"),
    ];

    /// <summary>The validated content catalog (loaded once).</summary>
    public RulesCatalog Catalog => ContentLoader.LoadSrd();

    public void Initialize() => _ = Catalog;
}
