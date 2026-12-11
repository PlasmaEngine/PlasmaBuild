// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Compiles .module.cs, .target.cs, .workspace.cs, and .pb.cs rule files using Roslyn.
/// </summary>
public sealed class RuleCompiler
{
    private const int CacheFormatVersion = 3;
    private readonly string _cacheDirectory;
    private List<MetadataReference>? _references;

    internal bool MetadataReferencesInitialized => _references != null;
    
    public RuleCompiler(string? cacheDirectory = null)
    {
        _cacheDirectory = cacheDirectory ?? Path.Combine(Path.GetTempPath(), "PlasmaBuild", "RuleCache");
        Directory.CreateDirectory(_cacheDirectory);
        
    }
    
    /// <summary>
    /// Compiles and loads rule files from a project directory.
    /// </summary>
    public async Task<CompiledRules> CompileRulesAsync(string projectRoot, CancellationToken ct = default)
    {
        WorkspaceVersionRequirement.EnsureSatisfied(projectRoot);
        ParsedRuleFilesForTypeMap = false;
        var ruleFiles = FindRuleFiles(projectRoot);
        var moduleFiles = ruleFiles.ModuleFiles;
        var targetFiles = ruleFiles.TargetFiles;
        var workspaceFiles = ruleFiles.WorkspaceFiles;
        var helperFiles = ruleFiles.HelperFiles;
        
        if (moduleFiles.Count == 0 && targetFiles.Count == 0 && workspaceFiles.Count == 0 && helperFiles.Count == 0)
        {
            throw new InvalidOperationException($"No rule files found in '{projectRoot}'.");
        }
        
        var allFiles = ruleFiles.AllFiles.ToList();
        
        // Check if we have a valid cached assembly
        var cacheKey = ComputeCacheKey(allFiles, GetRuleRuntimeIdentity());
        var cachedAssemblyPath = Path.Combine(_cacheDirectory, $"{cacheKey}.dll");
        
        Assembly assembly;
        Dictionary<string, string> ruleFileByTypeName;
        if (File.Exists(cachedAssemblyPath) && IsCacheValid(cachedAssemblyPath, allFiles))
        {
            assembly = LoadAssembly(cachedAssemblyPath);
            ruleFileByTypeName = RuleCacheStore.TryReadTypeMap(cachedAssemblyPath) ?? ParseRuleFileMap(cachedAssemblyPath, allFiles);
            RuleCacheStore.MarkUsed(cachedAssemblyPath);
        }
        else
        {
            (assembly, ruleFileByTypeName) = await CompileFilesAsync(allFiles, cachedAssemblyPath, ct);
        }

        RuleCacheStore.Prune(_cacheDirectory, cachedAssemblyPath);
        return new CompiledRules(assembly, moduleFiles, targetFiles, workspaceFiles, helperFiles, ruleFileByTypeName);
    }

    /// <summary>
    /// Whether the last <see cref="CompileRulesAsync"/> call parsed the rule files to map rule types to their files.
    /// A cache hit reads the map stored with the cached assembly instead.
    /// </summary>
    internal bool ParsedRuleFilesForTypeMap { get; private set; }

    /// <summary>
    /// Finds rule files in one walk, skipping files in <c>Platforms/&lt;Name&gt;/</c> folders for platforms that are
    /// not registered (for example a console whose plugin is not installed).
    /// </summary>
    private static RuleFileSet FindRuleFiles(string projectRoot)
    {
        var found = RuleFileSearch.FindRuleFiles(projectRoot);
        return new RuleFileSet(
            Available(found.ModuleFiles),
            Available(found.TargetFiles),
            Available(found.WorkspaceFiles),
            Available(found.HelperFiles));

        string[] Available(IReadOnlyList<string> files) => files
            .Where(file => PlatformFolders.IsRuleFileAvailable(Path.GetRelativePath(projectRoot, file)))
            .ToArray();
    }

    private Dictionary<string, string> ParseRuleFileMap(string cachedAssemblyPath, IEnumerable<string> files)
    {
        var map = BuildRuleFileMap(files.Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: file)));
        RuleCacheStore.WriteTypeMap(cachedAssemblyPath, map);
        return map;
    }

    private Dictionary<string, string> BuildRuleFileMap(IEnumerable<SyntaxTree> trees)
    {
        ParsedRuleFilesForTypeMap = true;
        var result = new Dictionary<string, string>();

        foreach (var tree in trees)
        {
            var file = tree.FilePath;
            var root = tree.GetCompilationUnitRoot();

            foreach (var classDeclaration in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                var namespaceName = GetNamespaceName(classDeclaration);
                var fullName = string.IsNullOrEmpty(namespaceName)
                    ? classDeclaration.Identifier.Text
                    : $"{namespaceName}.{classDeclaration.Identifier.Text}";

                result[fullName] = file;
                result[classDeclaration.Identifier.Text] = file;
            }
        }

        return result;
    }

    private static string? GetNamespaceName(SyntaxNode node)
    {
        for (var current = node.Parent; current != null; current = current.Parent)
        {
            switch (current)
            {
                case BaseNamespaceDeclarationSyntax namespaceDeclaration:
                    return namespaceDeclaration.Name.ToString();
            }
        }

        return null;
    }
    
    private async Task<(Assembly Assembly, Dictionary<string, string> RuleFileByTypeName)> CompileFilesAsync(
        List<string> files,
        string outputPath,
        CancellationToken ct)
    {
        var syntaxTrees = new List<SyntaxTree>();
        
        foreach (var file in files)
        {
            var code = await File.ReadAllTextAsync(file, ct);
            var syntaxTree = CSharpSyntaxTree.ParseText(
                code,
                CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp12),
                path: file);
            syntaxTrees.Add(syntaxTree);
        }
        
        var assemblyName = $"PlasmaBuildRules_{Guid.NewGuid():N}";
        
        var compilation = CSharpCompilation.Create(
            assemblyName,
            syntaxTrees,
            _references ??= BuildMetadataReferences(),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: Microsoft.CodeAnalysis.OptimizationLevel.Release,
                allowUnsafe: false));
        
        using var ms = new MemoryStream();
        var result = compilation.Emit(ms, cancellationToken: ct);
        
        if (!result.Success)
        {
            var errors = result.Diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(RuleDiagnosticFormatter.Format)
                .ToList();
            var versionHint = WorkspaceVersionRequirement.DescribeCompileFailure(
                Path.GetDirectoryName(files[0]) ?? ".",
                result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id));

            throw new RuleCompilationException(
                $"Failed to compile rule files:\n{string.Join("\n", errors)}{versionHint}",
                result.Diagnostics);
        }

        // Save to cache: the type map first, so a cached assembly always has one.
        var ruleFileByTypeName = BuildRuleFileMap(syntaxTrees);
        RuleCacheStore.WriteTypeMap(outputPath, ruleFileByTypeName);
        await RuleCacheStore.WriteAssemblyAsync(outputPath, ms.ToArray(), ct);
        
        // Load from memory
        ms.Seek(0, SeekOrigin.Begin);
        return (AssemblyLoadContext.Default.LoadFromStream(ms), ruleFileByTypeName);
    }
    
    private Assembly LoadAssembly(string path)
    {
        return AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
    }
    
    private List<MetadataReference> BuildMetadataReferences()
    {
        var references = new List<MetadataReference>();
        
        // Add core assemblies
        var trustedAssemblies = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")?.ToString();
        if (trustedAssemblies != null)
        {
            foreach (var assembly in trustedAssemblies.Split(Path.PathSeparator))
            {
                if (File.Exists(assembly))
                {
                    try
                    {
                        references.Add(MetadataReference.CreateFromFile(assembly));
                    }
                    catch
                    {
                        // Skip problematic assemblies
                    }
                }
            }
        }
        
        // Add PlasmaBuild.Core assembly
        var coreAssembly = typeof(ModuleRules).Assembly;
        references.Add(MetadataReference.CreateFromFile(coreAssembly.Location));

        // Platform plugins may expose types (SDK paths, settings) to platform rule files.
        foreach (var pluginAssembly in PlatformRegistry.PluginAssemblies)
        {
            if (!string.IsNullOrEmpty(pluginAssembly.Location))
            {
                references.Add(MetadataReference.CreateFromFile(pluginAssembly.Location));
            }
        }

        return references;
    }
    
    internal static string ComputeCacheKey(IEnumerable<string> files, string ruleRuntimeIdentity)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        var fileIdentity = string.Join(
            "|",
            files.OrderBy(f => f).Select(f => $"{f}:{Convert.ToHexString(sha.ComputeHash(File.ReadAllBytes(f)))}"));
        var content = $"{CacheFormatVersion}|{ruleRuntimeIdentity}|{fileIdentity}";
        var hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(content));
        return Convert.ToHexString(hash)[..16];
    }

    private static string GetRuleRuntimeIdentity()
    {
        var coreAssembly = typeof(ModuleRules).Assembly;
        var plugins = string.Join(
            ",",
            PlatformRegistry.Plugins.Select(plugin => plugin.Identity).OrderBy(identity => identity, StringComparer.Ordinal));
        return $"{coreAssembly.FullName}|{coreAssembly.ManifestModule.ModuleVersionId:D}|plugins:{plugins}";
    }
    
    private bool IsCacheValid(string cachedPath, List<string> sourceFiles)
    {
        var cacheTime = File.GetLastWriteTimeUtc(cachedPath);
        return sourceFiles.All(f => File.GetLastWriteTimeUtc(f) < cacheTime);
    }
}

/// <summary>
/// Represents compiled rule files.
/// </summary>
public sealed class CompiledRules
{
    private readonly Assembly _assembly;
    private readonly IReadOnlyDictionary<string, string> _ruleFileByTypeName;
    private IReadOnlyList<Type>? _extensionTypes;
    private readonly ConditionalWeakTable<BuildContext, IReadOnlyList<ModuleRules>> _moduleRulesByContext = new();
    
    public IReadOnlyList<string> ModuleFiles { get; }
    public IReadOnlyList<string> TargetFiles { get; }
    public IReadOnlyList<string> WorkspaceFiles { get; }
    public IReadOnlyList<string> HelperFiles { get; }
    
    internal CompiledRules(
        Assembly assembly,
        IReadOnlyList<string> moduleFiles,
        IReadOnlyList<string> targetFiles,
        IReadOnlyList<string> workspaceFiles,
        IReadOnlyList<string> helperFiles,
        IReadOnlyDictionary<string, string> ruleFileByTypeName)
    {
        _assembly = assembly;
        ModuleFiles = moduleFiles;
        TargetFiles = targetFiles;
        WorkspaceFiles = workspaceFiles;
        HelperFiles = helperFiles;
        _ruleFileByTypeName = ruleFileByTypeName;
    }
    
    /// <summary>
    /// Creates instances of all ModuleRules in the compiled assembly. Module rules are created once per build
    /// context: later calls with the same context return the same instances, so rule constructors run once.
    /// </summary>
    public IReadOnlyList<ModuleRules> CreateModuleRules(BuildContext context)
    {
        lock (_moduleRulesByContext)
        {
            if (!_moduleRulesByContext.TryGetValue(context, out var modules))
            {
                modules = InstantiateModuleRules(context);
                _moduleRulesByContext.Add(context, modules);
            }

            return modules;
        }
    }

    private IReadOnlyList<ModuleRules> InstantiateModuleRules(BuildContext context)
    {
        var moduleType = typeof(ModuleRules);
        var rules = new List<ModuleRules>();
        
        foreach (var type in _assembly.GetTypes())
        {
            if (type.IsAbstract || !moduleType.IsAssignableFrom(type))
                continue;
            
            var constructor = type.GetConstructor([typeof(BuildContext)]);
            if (constructor == null)
            {
                throw new InvalidOperationException(
                    $"Module rule type '{type.Name}' must have a constructor that takes BuildContext.");
            }
            
            var instance = InvokeRuleConstructor<ModuleRules>(type, constructor, context, "module");
            if (TryGetRuleFilePath(type, out var ruleFilePath))
            {
                instance.RuleFilePath = ruleFilePath;
            }
            ApplyExtensions(instance, context, "module");
            rules.Add(instance);
        }
        
        return rules;
    }
    
    /// <summary>
    /// Creates instances of all TargetRules in the compiled assembly.
    /// </summary>
    public IReadOnlyList<TargetRules> CreateTargetRules(BuildContext context)
    {
        var targetType = typeof(TargetRules);
        var rules = new List<TargetRules>();
        
        foreach (var type in _assembly.GetTypes())
        {
            if (type.IsAbstract || !targetType.IsAssignableFrom(type))
                continue;
            
            var constructor = type.GetConstructor([typeof(BuildContext)]);
            if (constructor == null)
            {
                throw new InvalidOperationException(
                    $"Target rule type '{type.Name}' must have a constructor that takes BuildContext.");
            }
            
            var instance = InvokeRuleConstructor<TargetRules>(type, constructor, context, "target");
            if (TryGetRuleFilePath(type, out var ruleFilePath))
            {
                instance.RuleFilePath = ruleFilePath;
            }
            ApplyPlatformDefaults(instance, context);
            ApplyExtensions(instance, context, "target");
            rules.Add(instance);
        }
        
        ApplyInferredTargetDependencies(rules, context);
        return rules;
    }

    /// <summary>
    /// Creates instances of all WorkspaceRules in the compiled assembly.
    /// </summary>
    public IReadOnlyList<WorkspaceRules> CreateWorkspaceRules(BuildContext context)
    {
        var workspaceType = typeof(WorkspaceRules);
        var rules = new List<WorkspaceRules>();

        foreach (var type in _assembly.GetTypes())
        {
            if (type.IsAbstract || !workspaceType.IsAssignableFrom(type))
                continue;

            var constructor = type.GetConstructor([typeof(BuildContext)]);
            if (constructor == null)
            {
                throw new InvalidOperationException(
                    $"Workspace rule type '{type.Name}' must have a constructor that takes BuildContext.");
            }

            var instance = InvokeRuleConstructor<WorkspaceRules>(type, constructor, context, "workspace");
            if (TryGetRuleFilePath(type, out var ruleFilePath))
            {
                instance.RuleFilePath = ruleFilePath;
            }
            rules.Add(instance);
        }

        return rules;
    }

    /// <summary>
    /// Adds target dependencies that follow from module dependencies (see <see cref="TargetDependencyInference"/>).
    /// When the module rules cannot be created, the targets are returned as written: whatever needs the modules
    /// reports that failure itself.
    /// </summary>
    private void ApplyInferredTargetDependencies(IReadOnlyList<TargetRules> targets, BuildContext context)
    {
        if (!targets.Any(target => target.InferTargetDependencies))
        {
            return;
        }

        IReadOnlyList<ModuleRules> modules;
        try
        {
            modules = CreateModuleRules(context);
        }
        catch (RuleInstantiationException)
        {
            return;
        }

        TargetDependencyInference.Apply(targets, modules);
    }

    /// <summary>
    /// Applies <see cref="IPlatformTargetDefaults"/> from the plugin that provides the context's platform.
    /// </summary>
    private static void ApplyPlatformDefaults(TargetRules target, BuildContext context)
    {
        if (!target.UsePlatformDefaults || PlatformRegistry.GetPlugin(context.Platform) is not { } plugin)
        {
            return;
        }

        foreach (var defaults in plugin.Instances.OfType<IPlatformTargetDefaults>())
        {
            defaults.ConfigureTarget(target, context);
        }
    }

    private IReadOnlyList<Type> GetExtensionTypes()
    {
        return _extensionTypes ??= _assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IRuleExtension).IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Applies <see cref="ModuleExtension{TModule}"/> and <see cref="TargetExtension{TTarget}"/> types
    /// that target the rule and the context's platform.
    /// </summary>
    private void ApplyExtensions(object rule, BuildContext context, string ruleKind)
    {
        foreach (var extensionType in GetExtensionTypes())
        {
            if (!RuleExtensionApplicator.AppliesTo(extensionType, context))
            {
                continue;
            }

            var extension = InvokeExtension(extensionType, ruleKind, () =>
            {
                var constructor = extensionType.GetConstructor(Type.EmptyTypes) ?? throw new InvalidOperationException(
                    "Rule extensions must have a public parameterless constructor.");
                return (IRuleExtension)constructor.Invoke(null);
            });

            if (extension.RuleType.IsInstanceOfType(rule))
            {
                InvokeExtension(extensionType, ruleKind, () =>
                {
                    extension.Apply(rule, context);
                    return extension;
                });
            }
        }
    }

    private IRuleExtension InvokeExtension(Type extensionType, string ruleKind, Func<IRuleExtension> action)
    {
        try
        {
            return action();
        }
        catch (Exception exception)
        {
            var cause = UnwrapInvocationException(exception);
            TryGetRuleFilePath(extensionType, out var ruleFilePath);
            throw new RuleInstantiationException(
                $"{ruleKind} extension",
                extensionType.FullName ?? extensionType.Name,
                ruleFilePath,
                cause);
        }
    }

    private T InvokeRuleConstructor<T>(
        Type type,
        ConstructorInfo constructor,
        BuildContext context,
        string ruleKind)
    {
        try
        {
            return (T)constructor.Invoke([context]);
        }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            var cause = UnwrapInvocationException(exception.InnerException);
            TryGetRuleFilePath(type, out var ruleFilePath);
            throw new RuleInstantiationException(ruleKind, type.FullName ?? type.Name, ruleFilePath, cause);
        }
        catch (Exception exception)
        {
            TryGetRuleFilePath(type, out var ruleFilePath);
            throw new RuleInstantiationException(ruleKind, type.FullName ?? type.Name, ruleFilePath, exception);
        }
    }

    private bool TryGetRuleFilePath(Type type, out string? ruleFilePath)
    {
        if (_ruleFileByTypeName.TryGetValue(type.FullName ?? type.Name, out var path) ||
            _ruleFileByTypeName.TryGetValue(type.Name, out path))
        {
            ruleFilePath = path;
            return true;
        }

        ruleFilePath = null;
        return false;
    }

    private static Exception UnwrapInvocationException(Exception exception)
    {
        while (exception is TargetInvocationException { InnerException: not null } invocationException)
        {
            exception = invocationException.InnerException!;
        }

        return exception;
    }
    
    /// <summary>
    /// Gets a specific target by name.
    /// </summary>
    public TargetRules? GetTarget(string name, BuildContext context)
    {
        return CreateTargetRules(context).FirstOrDefault(t => 
            t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }
    
    /// <summary>
    /// Gets a specific module by name.
    /// </summary>
    public ModuleRules? GetModule(string name, BuildContext context)
    {
        return CreateModuleRules(context).FirstOrDefault(m => 
            m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Exception thrown when rule compilation fails.
/// </summary>
public sealed class RuleCompilationException : Exception
{
    public IReadOnlyList<Diagnostic> Diagnostics { get; }
    
    public RuleCompilationException(string message, IEnumerable<Diagnostic> diagnostics) 
        : base(message)
    {
        Diagnostics = diagnostics.ToList();
    }
}

/// <summary>
/// Exception thrown when a compiled rule constructor fails at runtime.
/// </summary>
public sealed class RuleInstantiationException : Exception
{
    public string RuleKind { get; }
    public string RuleTypeName { get; }
    public string? RuleFilePath { get; }

    public RuleInstantiationException(
        string ruleKind,
        string ruleTypeName,
        string? ruleFilePath,
        Exception cause)
        : base(CreateMessage(ruleKind, ruleTypeName, ruleFilePath, cause), cause)
    {
        RuleKind = ruleKind;
        RuleTypeName = ruleTypeName;
        RuleFilePath = ruleFilePath;
    }

    private static string CreateMessage(
        string ruleKind,
        string ruleTypeName,
        string? ruleFilePath,
        Exception cause)
    {
        var location = string.IsNullOrWhiteSpace(ruleFilePath)
            ? string.Empty
            : $" from '{ruleFilePath}'";
        return $"Failed to create {ruleKind} rule '{ruleTypeName}'{location}: {cause.Message}";
    }
}
