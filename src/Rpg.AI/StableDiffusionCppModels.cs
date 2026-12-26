using System.Text.Json;
using System.Text.Json.Nodes;

namespace Rpg.AI;

/// <summary>A file of a recommended image model: the recipe slot it fills, its path under sd-server's model folder, where to get it.</summary>
public sealed record ImageModelFile(string Slot, string Path, string Url, double SizeGb);

/// <summary>
/// An image model recommended for portraits with stable-diffusion.cpp: its files, and the settings it draws best with (written in
/// its recipe, which sd-server applies when a request leaves them out).
/// </summary>
/// <param name="Description">In English (written in the recipe); <paramref name="French"/> for the French interface.</param>
public sealed record RecommendedImageModel(string Id, string Name, string Description, string French, string License, string Link,
    IReadOnlyList<ImageModelFile> Files, int Width, int Height, int Steps, double CfgScale, string Sampler, string? Scheduler = null)
{
    public double SizeGb => Files.Sum(f => f.SizeGb);

    /// <summary>The recipe to save as <c>models/recipes/&lt;id&gt;.json</c> (sd-server's user recipe format, schema 1).</summary>
    public string Recipe()
    {
        var slots = new JsonArray();
        foreach (var file in Files)
            slots.Add(new JsonObject { ["id"] = file.Slot, ["required"] = file.Slot is not "vae" });
        if (Files.Any(f => f.Slot == "vae"))
            slots.Add(new JsonObject { ["id"] = "tae", ["required"] = false });
        var defaults = new JsonObject
        {
            ["width"] = Width, ["height"] = Height, ["cfg_scale"] = CfgScale, ["sampling_method"] = Sampler, ["steps"] = Steps,
        };
        if (Scheduler is not null)
            defaults["scheduler"] = Scheduler;
        var models = new JsonObject();
        foreach (var file in Files)
            models[file.Slot] = file.Path;
        var recipe = new JsonObject
        {
            ["schema_version"] = 1,
            ["id"] = Id,
            ["name"] = Name,
            ["description"] = Description,
            ["model_url"] = Link,
            ["size_multiple"] = 16,
            ["slots"] = slots,
            ["models"] = models,
            ["defaults"] = defaults,
        };
        if (Files.Any(f => f.Slot == "vae") && Files.Any(f => f.Slot == "diffusion_model"))
            recipe["required_any"] = new JsonArray(new JsonArray("vae", "tae"));
        return recipe.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}

/// <summary>
/// The image models recommended for Soroto's portraits on a 16 GB graphics card, tried on 2026-12-22 (RX 9060 XT, Vulkan): times
/// once loaded, at 768 × 960 — DreamShaper ≈ 6 s, Z-Image ≈ 13 s, FLUX.1 schnell ≈ 10 s; the first picture after a change of model
/// adds 30 to 90 s of loading. Shown by the image assistant of the LLM page with their files and recipes.
/// </summary>
public static class StableDiffusionCppModels
{
    private const string Hf = "https://huggingface.co/";
    private const string FluxVae = Hf + "Comfy-Org/z_image_turbo/resolve/main/split_files/vae/ae.safetensors";

    public static RecommendedImageModel DreamShaperXlLightning { get; } = new("soroto-dreamshaper-xl-lightning", "DreamShaper XL Lightning",
        "SDXL, painterly, fastest (6 steps); tends to draw humans: dwarves come out as tall women.",
        "SDXL, peint, le plus rapide (6 étapes) ; dessine volontiers des humains : les naines sortent grandes et fines.", "openrail++",
        Hf + "Lykon/dreamshaper-xl-lightning",
        [
            new("model", "checkpoints/DreamShaperXL_Lightning-SFW.safetensors", Hf + "Lykon/dreamshaper-xl-lightning/resolve/main/DreamShaperXL_Lightning-SFW.safetensors", 6.9),
            new("vae", "vae/sdxl_vae.safetensors", Hf + "madebyollin/sdxl-vae-fp16-fix/resolve/main/sdxl_vae.safetensors", 0.3),
        ],
        768, 960, 6, 2, "euler_a", "sgm_uniform");

    public static RecommendedImageModel ZImageTurbo { get; } = new("soroto-z-image-turbo", "Z-Image Turbo",
        "Alibaba's 6B model, oil-painting look, follows the description best (tusks, ears, hair); 8 steps.",
        "Le modèle 6B d’Alibaba, aspect peinture à l’huile, le plus fidèle à la description (défenses, oreilles, cheveux) ; 8 étapes.", "Apache 2.0",
        Hf + "Tongyi-MAI/Z-Image-Turbo",
        [
            new("diffusion_model", "diffusion_models/z_image_turbo-Q8_0.gguf", Hf + "leejet/Z-Image-Turbo-GGUF/resolve/main/z_image_turbo-Q8_0.gguf", 6.6),
            new("llm", "text_encoders/Qwen3-4B-Instruct-2507-Q8_0.gguf", Hf + "unsloth/Qwen3-4B-Instruct-2507-GGUF/resolve/main/Qwen3-4B-Instruct-2507-Q8_0.gguf", 4.3),
            new("vae", "vae/ae.safetensors", FluxVae, 0.3),
        ],
        768, 960, 8, 1, "euler");

    public static RecommendedImageModel Flux1Schnell { get; } = new("soroto-flux1-schnell", "FLUX.1 schnell",
        "Black Forest Labs, illustration look, 4 steps; heavier to load.",
        "Black Forest Labs, aspect illustration, 4 étapes ; plus long à charger.", "Apache 2.0",
        Hf + "black-forest-labs/FLUX.1-schnell",
        [
            new("diffusion_model", "diffusion_models/flux1-schnell-q4_k.gguf", Hf + "leejet/FLUX.1-schnell-gguf/resolve/main/flux1-schnell-q4_k.gguf", 6.9),
            new("clip_l", "text_encoders/clip_l.safetensors", Hf + "comfyanonymous/flux_text_encoders/resolve/main/clip_l.safetensors", 0.2),
            new("t5xxl", "text_encoders/t5-v1_1-xxl-encoder-Q8_0.gguf", Hf + "city96/t5-v1_1-xxl-encoder-gguf/resolve/main/t5-v1_1-xxl-encoder-Q8_0.gguf", 5.1),
            new("vae", "vae/ae.safetensors", FluxVae, 0.3),
        ],
        768, 960, 4, 1, "euler");

    public static IReadOnlyList<RecommendedImageModel> All { get; } = [ZImageTurbo, DreamShaperXlLightning, Flux1Schnell];

    /// <summary>Where Windows builds of sd-server are published (Vulkan: AMD, Intel and NVIDIA cards; CUDA: NVIDIA).</summary>
    public const string Releases = "https://github.com/leejet/stable-diffusion.cpp/releases/latest";
}
