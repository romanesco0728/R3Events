using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace R3EventsGenerator.Tests.Shared.Utilities;

public static class CSharpGeneratorRunnerCore
{
#if NET9_0_OR_GREATER
    private static readonly System.Threading.Lock SyncRoot = new();
#else
    private static readonly object SyncRoot = new();
#endif
    private static Compilation? baseCompilation;

    /// <summary>
    /// Ensures a baseline Roslyn compilation is initialized exactly once.
    /// </summary>
    public static void InitializeCompilation()
    {
        if (baseCompilation is not null)
        {
            return;
        }

        lock (SyncRoot)
        {
            if (baseCompilation is not null)
            {
                return;
            }

            baseCompilation = CreateBaseCompilation();
        }
    }

    /// <summary>
    /// Runs the source generator and returns all generator and compilation diagnostics.
    /// </summary>
    public static Diagnostic[] RunGenerator(
        string source,
        LanguageVersion languageVersion,
        string[]? preprocessorSymbols,
        AnalyzerConfigOptionsProvider? options,
        NullableContextOptions nullableContextOptions = NullableContextOptions.Disable)
    {
        InitializeCompilation();
        var initializedCompilation = baseCompilation
            ?? throw new InvalidOperationException("The baseline compilation was not initialized.");

        preprocessorSymbols ??= ["NET8_0_OR_GREATER"];
        var parseOptions = new CSharpParseOptions(languageVersion, preprocessorSymbols: preprocessorSymbols);
        var driver = CSharpGeneratorDriver.Create(new global::R3EventsGenerator.R3EventsGenerator())
            .WithUpdatedParseOptions(parseOptions);

        if (options is not null)
        {
            driver = (CSharpGeneratorDriver)driver.WithUpdatedAnalyzerConfigOptions(options);
        }

        var compilation = initializedCompilation
            .WithOptions(((CSharpCompilationOptions)initializedCompilation.Options).WithNullableContextOptions(nullableContextOptions))
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText(source, parseOptions));
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var newCompilation, out var diagnostics);

        return diagnostics.Concat(newCompilation.GetDiagnostics()).ToArray();
    }

    /// <summary>
    /// Runs the source generator and returns generated source texts.
    /// </summary>
    public static string[] RunGeneratorAndGetGeneratedSources(
        string source,
        LanguageVersion languageVersion,
        string[]? preprocessorSymbols,
        AnalyzerConfigOptionsProvider? options,
        NullableContextOptions nullableContextOptions = NullableContextOptions.Disable)
    {
        InitializeCompilation();
        var initializedCompilation = baseCompilation
            ?? throw new InvalidOperationException("The baseline compilation was not initialized.");

        preprocessorSymbols ??= ["NET8_0_OR_GREATER"];
        var parseOptions = new CSharpParseOptions(languageVersion, preprocessorSymbols: preprocessorSymbols);
        var driver = CSharpGeneratorDriver.Create(new global::R3EventsGenerator.R3EventsGenerator())
            .WithUpdatedParseOptions(parseOptions);

        if (options is not null)
        {
            driver = (CSharpGeneratorDriver)driver.WithUpdatedAnalyzerConfigOptions(options);
        }

        var compilation = initializedCompilation
            .WithOptions(((CSharpCompilationOptions)initializedCompilation.Options).WithNullableContextOptions(nullableContextOptions))
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText(source, parseOptions));
        driver = (CSharpGeneratorDriver)driver.RunGenerators(compilation);
        var runResult = driver.GetRunResult();

        return runResult.Results
            .SelectMany(static result => result.GeneratedSources)
            .Select(static generated => generated.SourceText.ToString())
            .ToArray();
    }

    /// <summary>
    /// Runs tracked incremental generator steps and returns reason summaries per tracked key.
    /// </summary>
    public static (string Key, string Reasons)[][] GetIncrementalGeneratorTrackedStepsReasons(
        string keyPrefixFilter,
        LanguageVersion languageVersion,
        params string[] sources)
    {
        InitializeCompilation();

        var parseOptions = new CSharpParseOptions(languageVersion);
        var driver = CSharpGeneratorDriver.Create(
                [new global::R3EventsGenerator.R3EventsGenerator().AsSourceGenerator()],
                driverOptions: new GeneratorDriverOptions(
                    IncrementalGeneratorOutputKind.None,
                    trackIncrementalGeneratorSteps: true))
            .WithUpdatedParseOptions(parseOptions);

        var generatorResults = sources
            .Select(source =>
            {
                var compilation = baseCompilation!.AddSyntaxTrees(CSharpSyntaxTree.ParseText(source, parseOptions));
                driver = driver.RunGenerators(compilation);
                return driver.GetRunResult().Results[0];
            })
            .ToArray();

        return generatorResults
            .Select((result, index) =>
            {
                var trackedSteps = result.TrackedSteps
                    .Where(step =>
                        step.Key.StartsWith(keyPrefixFilter, global::System.StringComparison.Ordinal) ||
                        step.Key == "SourceOutput")
                    .Select(step =>
                    {
                        if (step.Key == "SourceOutput")
                        {
                            var values = step.Value.Where(value =>
                                value.Inputs[0].Source.Name?.StartsWith(keyPrefixFilter, global::System.StringComparison.Ordinal) ??
                                false);

                            return (
                                step.Key,
                                Reasons: string.Join(
                                    ", ",
                                    values.SelectMany(value => value.Outputs).Select(output => output.Reason).ToArray())
                            );
                        }

                        return (
                            Key: step.Key.Substring(keyPrefixFilter.Length),
                            Reasons: string.Join(
                                ", ",
                                step.Value.SelectMany(value => value.Outputs).Select(output => output.Reason).ToArray())
                        );
                    })
                    .OrderBy(item => item.Key)
                    .ToArray();

                var previousRunHadTrackedSteps = index > 0 && generatorResults[index - 1].TrackedSteps
                    .Any(step =>
                        step.Key.StartsWith(keyPrefixFilter, global::System.StringComparison.Ordinal) ||
                        step.Key == "SourceOutput");

                // Roslyn omits tracked steps when a subsequent run reuses every cached result.
                // Only infer an unchanged run if the previous run recorded a matching step.
                return previousRunHadTrackedSteps && trackedSteps.Length == 0
                    ? new[] { (Key: "NoTrackedSteps", Reasons: "Unchanged") }
                    : trackedSteps;
            })
            .ToArray();
    }

    /// <summary>
    /// Creates a baseline compilation with framework and R3 references.
    /// </summary>
    private static Compilation CreateBaseCompilation()
    {
        var systemAssemblies = global::System.AppDomain.CurrentDomain
            .GetAssemblies()
            .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
            .Select(assembly => assembly.Location)
            .Where(path =>
            {
                var fileName = Path.GetFileName(path);
                return fileName.StartsWith("System", global::System.StringComparison.Ordinal) ||
                       fileName is "mscorlib.dll" or "netstandard.dll";
            })
            .Distinct(global::System.StringComparer.OrdinalIgnoreCase);

        var references = systemAssemblies
            .Append(global::System.Reflection.Assembly.Load("System.ValueTuple").Location)
            .Append(typeof(global::R3.Observable).Assembly.Location)
            .Append(typeof(global::R3Events.R3EventAttribute).Assembly.Location)
            .Select(path => MetadataReference.CreateFromFile(path))
            .ToArray();

        return CSharpCompilation.Create(
            "generatortest",
            references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }
}
