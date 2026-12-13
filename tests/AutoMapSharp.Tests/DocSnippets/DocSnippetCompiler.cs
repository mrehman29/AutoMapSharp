using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using AutoMapSharp.Collections;
using AutoMapSharp.Extensions.DependencyInjection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AutoMapSharp.Tests.DocSnippets;

public sealed record DocSnippetCompilationResult(
    string WrappedSource,
    ImmutableArray<Diagnostic> Errors);

public static class DocSnippetCompiler
{
    private static readonly CSharpParseOptions ParseOptions =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest);

    private static readonly CSharpCompilationOptions CompilationOptions =
        new(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable);

    private static readonly HashSet<string> ModuleConfigurationMethods = new(StringComparer.Ordinal)
    {
        "DefineMap",
        "IncludeSourceExtensionMethods",
        "ForAllMaps",
        "ForAllPropertyMaps",
        "RecognizePrefixes",
        "RecognizeSuffixes",
        "ClearPrefixes",
        "RecognizeDestinationPrefixes",
        "RecognizeDestinationSuffixes",
        "ReplaceMemberName",
    };

    private static readonly Lazy<IReadOnlyList<MetadataReference>> CachedReferences = new(BuildMetadataReferences);

    public static DocSnippetCompilationResult Compile(DocSnippet snippet)
    {
        ArgumentNullException.ThrowIfNull(snippet);

        string wrappedSource = WrapSnippet(snippet);
        SyntaxTree snippetTree = CSharpSyntaxTree.ParseText(
            wrappedSource,
            ParseOptions,
            path: $"{snippet.FileName}#{snippet.LineNumber}.cs");

        var compilation = CSharpCompilation.Create(
            assemblyName: $"DocSnippet_{Guid.NewGuid():N}",
            syntaxTrees: [DocSnippetPreamble.SyntaxTree, snippetTree],
            references: CachedReferences.Value,
            options: CompilationOptions);

        ImmutableArray<Diagnostic> errors = compilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();

        return new DocSnippetCompilationResult(wrappedSource, errors);
    }

    public static string WrapSnippet(DocSnippet snippet)
    {
        ArgumentNullException.ThrowIfNull(snippet);

        string trimmed = snippet.Code.Trim();

        if (!string.IsNullOrWhiteSpace(snippet.ChainReceiver))
        {
            string receiver = snippet.ChainReceiver.Trim();
            string statement = $"{receiver}\n{trimmed}";
            if (!statement.EndsWith(';'))
            {
                statement += ";";
            }

            return $$"""
                public sealed class SnippetModule : MappingModule
                {
                    public SnippetModule()
                    {
                {{Indent(statement, 8)}}
                    }
                }
                """;
        }

        ExpressionSyntax parsedExpression = SyntaxFactory.ParseExpression(trimmed);
        if (parsedExpression is LambdaExpressionSyntax
            && !parsedExpression.ContainsDiagnostics
            && parsedExpression.GetDiagnostics().All(d => d.Severity != DiagnosticSeverity.Error))
        {
            return $$"""
                internal sealed class SnippetRunner : SnippetContext
                {
                    public void Run()
                    {
                        Expression<Func<Order, OrderSummaryDto>> _ = {{trimmed}};
                    }
                }
                """;
        }

        SyntaxTree tree = CSharpSyntaxTree.ParseText(trimmed, ParseOptions);
        CompilationUnitSyntax root = tree.GetCompilationUnitRoot();

        var usings = new List<UsingDirectiveSyntax>(root.Usings);
        var members = new List<MemberDeclarationSyntax>();
        var moduleStatements = new List<GlobalStatementSyntax>();
        var executableStatements = new List<GlobalStatementSyntax>();

        FileScopedNamespaceDeclarationSyntax? fileScopedNs =
            root.Members.OfType<FileScopedNamespaceDeclarationSyntax>().FirstOrDefault();

        if (fileScopedNs is not null)
        {
            usings.AddRange(fileScopedNs.Usings);
            PartitionMembers(fileScopedNs.Members, members, moduleStatements, executableStatements);
            string body = EmitBody(members, moduleStatements, executableStatements);

            var sb = new StringBuilder();
            AppendUsings(sb, usings);
            sb.Append("namespace ").Append(fileScopedNs.Name.ToFullString().Trim()).AppendLine();
            sb.AppendLine("{");
            sb.AppendLine(Indent(body, 4));
            sb.AppendLine("}");
            return sb.ToString();
        }

        PartitionMembers(root.Members, members, moduleStatements, executableStatements);

        var result = new StringBuilder();
        AppendUsings(result, usings);
        result.Append(EmitBody(members, moduleStatements, executableStatements));
        return result.ToString();
    }

    private static void PartitionMembers(
        SyntaxList<MemberDeclarationSyntax> sourceMembers,
        List<MemberDeclarationSyntax> typeMembers,
        List<GlobalStatementSyntax> moduleStatements,
        List<GlobalStatementSyntax> executableStatements)
    {
        foreach (MemberDeclarationSyntax member in sourceMembers)
        {
            if (member is GlobalStatementSyntax globalStatement)
            {
                if (IsModuleConfigurationStatement(globalStatement))
                {
                    moduleStatements.Add(globalStatement);
                }
                else
                {
                    executableStatements.Add(globalStatement);
                }
            }
            else
            {
                typeMembers.Add(member);
            }
        }
    }

    private static bool IsModuleConfigurationStatement(GlobalStatementSyntax statement)
    {
        if (statement.Statement is not ExpressionStatementSyntax exprStmt)
        {
            return false;
        }

        ExpressionSyntax current = exprStmt.Expression;
        while (current is InvocationExpressionSyntax invocation)
        {
            if (invocation.Expression is IdentifierNameSyntax id
                && ModuleConfigurationMethods.Contains(id.Identifier.ValueText))
            {
                return true;
            }

            if (invocation.Expression is GenericNameSyntax generic
                && ModuleConfigurationMethods.Contains(generic.Identifier.ValueText))
            {
                return true;
            }

            if (invocation.Expression is MemberAccessExpressionSyntax memberAccess)
            {
                current = memberAccess.Expression;
                continue;
            }

            break;
        }

        return false;
    }

    private static void AppendUsings(StringBuilder sb, IReadOnlyList<UsingDirectiveSyntax> usings)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (UsingDirectiveSyntax u in usings)
        {
            string line = u.ToString().Trim();
            if (seen.Add(line))
            {
                sb.AppendLine(line);
            }
        }

        if (seen.Count > 0)
        {
            sb.AppendLine();
        }
    }

    private static string EmitBody(
        IReadOnlyList<MemberDeclarationSyntax> members,
        IReadOnlyList<GlobalStatementSyntax> moduleStatements,
        IReadOnlyList<GlobalStatementSyntax> executableStatements)
    {
        var sb = new StringBuilder();

        foreach (MemberDeclarationSyntax member in members)
        {
            sb.AppendLine(member.ToFullString().Trim());
            sb.AppendLine();
        }

        if (moduleStatements.Count > 0)
        {
            string ctorBody = string.Join(
                "\n",
                moduleStatements.Select(s => s.Statement.ToFullString().Trim()));

            sb.AppendLine("public sealed class SnippetModule : MappingModule");
            sb.AppendLine("{");
            sb.AppendLine("    public SnippetModule()");
            sb.AppendLine("    {");
            sb.AppendLine(Indent(ctorBody, 8));
            sb.AppendLine("    }");
            sb.AppendLine("}");
            sb.AppendLine();
        }

        if (executableStatements.Count > 0)
        {
            string methodBody = string.Join(
                "\n",
                executableStatements.Select(s => s.Statement.ToFullString().Trim()));

            bool hasAwait = executableStatements.Any(s =>
                s.DescendantNodes().OfType<AwaitExpressionSyntax>().Any()
                || s.DescendantNodes().OfType<CommonForEachStatementSyntax>().Any(f => f.AwaitKeyword != default));

            sb.AppendLine("internal sealed class SnippetRunner : SnippetContext");
            sb.AppendLine("{");
            sb.AppendLine(hasAwait ? "    public async Task RunAsync()" : "    public void Run()");
            sb.AppendLine("    {");
            sb.AppendLine(Indent(methodBody, 8));
            sb.AppendLine("    }");
            sb.AppendLine("}");
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static string Indent(string text, int spaces)
    {
        string prefix = new(' ', spaces);
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        return string.Join("\n", lines.Select(l => string.IsNullOrWhiteSpace(l) ? string.Empty : prefix + l));
    }

    private static IReadOnlyList<MetadataReference> BuildMetadataReferences()
    {
        var references = new Dictionary<string, MetadataReference>(StringComparer.OrdinalIgnoreCase);

        static void AddFile(Dictionary<string, MetadataReference> map, string? path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return;
            }

            string fileName = Path.GetFileName(path);
            if (!map.ContainsKey(fileName))
            {
                map[fileName] = MetadataReference.CreateFromFile(path);
            }
        }

        string? tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
        if (!string.IsNullOrEmpty(tpa))
        {
            foreach (string path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                AddFile(references, path);
            }
        }

        AddFile(references, typeof(IMapEngine).Assembly.Location);
        AddFile(references, typeof(CollectionMappingExtensions).Assembly.Location);
        AddFile(references, typeof(AutoMapSharpServiceCollectionExtensions).Assembly.Location);
        AddFile(references, typeof(ServiceCollection).Assembly.Location);
        AddFile(references, typeof(IServiceCollection).Assembly.Location);
        AddFile(references, typeof(Assert).Assembly.Location);
        AddFile(references, typeof(FactAttribute).Assembly.Location);

        return references.Values.ToArray();
    }
}
