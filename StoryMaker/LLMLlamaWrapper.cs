using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace StoryMaker;

/// <summary>
/// Wrapper service for interacting with LLamaSharp models.
/// This class attempts to discover a usable model type in the LLamaSharp assembly and
/// expose a simple async GenerateAsync method. It intentionally uses reflection to allow
/// working across LLamaSharp versions; you can replace this with a typed implementation
/// when you settle on a single package version.
/// </summary>
public class LLMLlamaWrapper
{
    private readonly string _modelPath;
    private object? _modelInstance;
    private MethodInfo? _generateMethod;
    private string? _initError;
    private string? _assemblyDiagnostics;

    public bool IsInitialized => string.IsNullOrEmpty(_initError);
    public string? InitError => _initError;
    public string? AssemblyDiagnostics => _assemblyDiagnostics;

    public static LLMLlamaWrapper CreateDarkChampion()
    {
        return new LLMLlamaWrapper("../models/L3.2-8X3B-MOE-Dark-Champion-Inst-18.4B-uncen-ablit_D_AU-Q4_k_s.gguf");
    }

    public LLMLlamaWrapper(string modelPath)
    {
        _modelPath = modelPath;
        TryInitialize();
    }

    private void TryInitialize()
    {
        try
        {
            var asm = Assembly.Load("LLamaSharp");
            if (asm == null) throw new Exception("Impossible de charger l'assembly LLamaSharp.");

            Type? chosenType = null;
            ConstructorInfo? chosenCtor = null;
            MethodInfo? chosenStaticLoader = null;

            var genMethodNames = new[] { "Generate", "Infer", "Run", "CreateCompletion", "CreateCompletionAsync", "GenerateAsync", "Complete", "Predict" };

            foreach (var t in asm.GetExportedTypes())
            {
                if (!t.IsClass || t.IsAbstract) continue;

                var gen = t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                    .FirstOrDefault(m => genMethodNames.Contains(m.Name, StringComparer.OrdinalIgnoreCase) && m.GetParameters().Length >= 1);

                if (gen == null) continue;

                var ctorWithString = t.GetConstructor(new[] { typeof(string) });
                var paramless = t.GetConstructor(Type.EmptyTypes);

                // Accept static loader methods that take a single string parameter; the return type
                // may be the same concrete type or a compatible type. We'll capture the MethodInfo
                // and if needed adjust the chosen type to the method's return type.
                var staticLoader = t.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(m => m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string));

                if (ctorWithString != null || paramless != null || staticLoader != null)
                {
                    // If static loader returns a different type, prefer that return type as the
                    // concrete model type we will interact with.
                    chosenType = staticLoader != null && staticLoader.ReturnType != typeof(void) ? staticLoader.ReturnType : t;
                    chosenCtor = ctorWithString ?? paramless;
                    chosenStaticLoader = staticLoader;
                    _generateMethod = gen;
                    break;
                }
            }

            if (chosenType == null || _generateMethod == null)
                throw new Exception("Type de modèle LLamaSharp introuvable ou incapable de générer du texte (vérifie la version du package).");

            if (chosenCtor != null && chosenCtor.GetParameters().Length == 1 && chosenCtor.GetParameters()[0].ParameterType == typeof(string))
            {
                _modelInstance = chosenCtor.Invoke(new object[] { _modelPath });
            }
            else if (chosenStaticLoader != null)
            {
                _modelInstance = chosenStaticLoader.Invoke(null, new object[] { _modelPath })!;
            }
            else if (chosenCtor != null)
            {
                _modelInstance = chosenCtor.Invoke(Array.Empty<object>());
                var prop = chosenType.GetProperty("ModelPath") ?? chosenType.GetProperty("Path") ?? chosenType.GetProperty("Model");
                if (prop != null && prop.CanWrite)
                {
                    prop.SetValue(_modelInstance, _modelPath);
                }
                else
                {
                    var loadMethod = chosenType.GetMethod("Load", BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
                    if (loadMethod != null && loadMethod.GetParameters().Length == 1 && loadMethod.GetParameters()[0].ParameterType == typeof(string))
                    {
                        loadMethod.Invoke(_modelInstance, new object[] { _modelPath });
                    }
                }
            }
            else
            {
                throw new Exception("Impossible d'instancier le type modèle LLamaSharp.");
            }
        }
        catch (Exception ex)
        {
            try
            {
                var asm = Assembly.Load("LLamaSharp");
                var types = string.Join("; ", asm.GetExportedTypes().Select(t => t.FullName));
                _assemblyDiagnostics = types;
            }
            catch { _assemblyDiagnostics = null; }

            _initError = ex.Message + (string.IsNullOrEmpty(_assemblyDiagnostics) ? "" : "; available types: " + _assemblyDiagnostics);
        }
    }

    public async Task<string> GenerateAsync(string prompt, int maxTokens = 256, int timeoutMs = 30000)
    {
        if (!IsInitialized) throw new Exception("LLamaSharp non initialisé: " + _initError);

        var mi = _generateMethod!;
        var pars = mi.GetParameters();
        object?[] args;

        if (pars.Length == 1 && pars[0].ParameterType == typeof(string))
        {
            args = new object?[] { prompt };
        }
        else
        {
            args = new object?[pars.Length];
            for (int i = 0; i < pars.Length; i++)
            {
                var p = pars[i];
                if (p.ParameterType == typeof(string)) args[i] = prompt;
                else if (p.ParameterType == typeof(int)) args[i] = maxTokens;
                else if (p.ParameterType == typeof(float) || p.ParameterType == typeof(double)) args[i] = 0.7f;
                else args[i] = Type.Missing;
            }
        }

        try
        {
            var result = mi.Invoke(_modelInstance!, args);

            if (result is Task task)
            {
                await task.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs));
                var resProp = task.GetType().GetProperty("Result");
                var res = resProp?.GetValue(task);
                return res?.ToString() ?? string.Empty;
            }

            return result?.ToString() ?? string.Empty;
        }
        catch (TargetInvocationException tie)
        {
            throw new Exception("Erreur lors de l'appel à LLamaSharp: " + tie.InnerException?.Message, tie.InnerException);
        }
    }
}
