using System;
using System.Collections.Generic;
using System.Linq;
using AutoMapSharp.Tests.DocSnippets;
using Xunit;
using Xunit.Abstractions;

namespace AutoMapSharp.Tests;

public class DocumentationSnippetTests
{
    private readonly ITestOutputHelper _output;

    public DocumentationSnippetTests(ITestOutputHelper output)
    {
        _output = output;
    }

    public static IEnumerable<object[]> FeatureSnippets()
    {
        foreach (DocSnippet snippet in MarkdownSnippetExtractor.ExtractFeatureSnippets())
        {
            yield return [snippet];
        }
    }

    [Fact]
    public void FeatureDocs_ContainExpectedSnippets()
    {
        IReadOnlyList<DocSnippet> snippets = MarkdownSnippetExtractor.ExtractFeatureSnippets();
        Assert.Equal(119, snippets.Count);
        Assert.All(snippets, s => Assert.Null(s.IgnoreReason));
    }

    [Theory]
    [MemberData(nameof(FeatureSnippets))]
    public void FeatureSnippet_CompilesWithoutErrors(DocSnippet snippet)
    {
        if (!string.IsNullOrWhiteSpace(snippet.IgnoreReason))
        {
            _output.WriteLine($"Ignored {snippet}: {snippet.IgnoreReason}");
            return;
        }

        AssertCompiles(snippet);
    }

    [Fact]
    public void CompleteTypeDeclaration_ValidAndInvalid_AreDetected()
    {
        var valid = new DocSnippet(
            "synthetic.md",
            "synthetic.md",
            1,
            """
            public class ValidModule : MappingModule
            {
                public ValidModule()
                {
                    DefineMap<Order, OrderDto>();
                }
            }
            """);

        var invalid = new DocSnippet(
            "synthetic.md",
            "synthetic.md",
            1,
            """
            public class InvalidModule : MappingModule
            {
                public InvalidModule()
                {
                    DefineMap<Order, OrderDto>().NoSuchMethod();
                }
            }
            """);

        AssertCompiles(valid);
        AssertFailsToCompile(invalid);
    }

    [Fact]
    public void ModuleBodyStatements_ValidAndInvalid_AreDetected()
    {
        var valid = new DocSnippet(
            "synthetic.md",
            "synthetic.md",
            1,
            """
            DefineMap<Order, OrderDto>()
                .ForProperty(d => d.InternalNotes, o => o.Skip());
            """);

        var invalid = new DocSnippet(
            "synthetic.md",
            "synthetic.md",
            1,
            """
            DefineMap<Order, OrderDto>()
                .ForProperty(d => d.InternalNotes, o => o.DoesNotExist());
            """);

        AssertCompiles(valid);
        AssertFailsToCompile(invalid);
    }

    [Fact]
    public void TopLevelStatements_ValidAndInvalid_AreDetected()
    {
        var valid = new DocSnippet(
            "synthetic.md",
            "synthetic.md",
            1,
            """
            var dto = engine.Map<Order, OrderDto>(order);
            """);

        var invalid = new DocSnippet(
            "synthetic.md",
            "synthetic.md",
            1,
            """
            var dto = engine.NonExistentMap<Order, OrderDto>(order);
            """);

        AssertCompiles(valid);
        AssertFailsToCompile(invalid);
    }

    [Fact]
    public void MixedDeclarationsAndStatements_ValidAndInvalid_AreDetected()
    {
        var valid = new DocSnippet(
            "synthetic.md",
            "synthetic.md",
            1,
            """
            public record LocalOrderSummary(int Id);

            DefineMap<Order, LocalOrderSummary>();
            var mapped = engine.Map<Order, LocalOrderSummary>(order);
            """);

        var invalid = new DocSnippet(
            "synthetic.md",
            "synthetic.md",
            1,
            """
            public record LocalOrderSummary(int Id);

            var mapped = engine.ProjectOnto<LocalOrderSummary>(order);
            """);

        AssertCompiles(valid);
        AssertFailsToCompile(invalid);
    }

    [Fact]
    public void FileScopedNamespace_ValidAndInvalid_AreDetected()
    {
        var valid = new DocSnippet(
            "synthetic.md",
            "synthetic.md",
            1,
            """
            namespace Sample.Docs;

            public class ScopedModule : MappingModule
            {
                public ScopedModule()
                {
                    DefineMap<Order, OrderDto>();
                }
            }
            """);

        var invalid = new DocSnippet(
            "synthetic.md",
            "synthetic.md",
            1,
            """
            namespace Sample.Docs;

            public class ScopedModule : MappingModule
            {
                public ScopedModule()
                {
                    DefineMap<Order, MissingTypeDto>();
                }
            }
            """);

        AssertCompiles(valid);
        AssertFailsToCompile(invalid);
    }

    [Fact]
    public void ChainDirective_ValidAndInvalid_AreDetected()
    {
        const string markdown = """
            <!-- snippet:chain DefineMap<User, UserDto>() -->
            ```csharp
            .ForProperty(d => d.TenantId, opt => opt.UseValue("CORP"))
            ```
            """;

        IReadOnlyList<DocSnippet> snippets = MarkdownSnippetExtractor.ExtractFromMarkdown(markdown, "chain.md");
        DocSnippet valid = Assert.Single(snippets);
        Assert.Equal("DefineMap<User, UserDto>()", valid.ChainReceiver);
        AssertCompiles(valid);

        var withoutDirective = new DocSnippet(
            "chain.md",
            "chain.md",
            1,
            ".ForProperty(d => d.TenantId, opt => opt.UseValue(\"CORP\"))");
        AssertFailsToCompile(withoutDirective);

        var invalidChainCall = valid with
        {
            Code = ".ForProperty(d => d.NonExistentProp, opt => opt.UseValue(\"CORP\"))",
        };
        AssertFailsToCompile(invalidChainCall);
    }

    [Fact]
    public void BareLambdaExpression_ValidAndInvalid_AreDetected()
    {
        var valid = new DocSnippet(
            "lambda.md",
            "lambda.md",
            1,
            """
            src => new OrderSummaryDto
            {
                Id = src.Id,
                CustomerName = src.Customer!.Name
            }
            """);

        var invalid = new DocSnippet(
            "lambda.md",
            "lambda.md",
            1,
            """
            src => new OrderSummaryDto
            {
                Id = src.DoesNotExist
            }
            """);

        AssertCompiles(valid);
        AssertFailsToCompile(invalid);
    }

    [Fact]
    public void Extractor_SupportsVariableLengthFences()
    {
        const string markdown = """
            ````csharp
            var x = engine.Map<Order, OrderDto>(order);
            ````

            ~~~cs
            DefineMap<Order, OrderDto>();
            ~~~
            """;

        IReadOnlyList<DocSnippet> snippets = MarkdownSnippetExtractor.ExtractFromMarkdown(markdown, "fences.md");
        Assert.Equal(2, snippets.Count);
        Assert.All(snippets, AssertCompiles);
    }

    [Fact]
    public void Extractor_ThrowsOnUnclosedFence()
    {
        const string markdown = """
            ```csharp
            DefineMap<Order, OrderDto>();
            """;

        Assert.Throws<InvalidOperationException>(() =>
            MarkdownSnippetExtractor.ExtractFromMarkdown(markdown, "unclosed.md"));
    }

    [Fact]
    public void Extractor_ThrowsOnUnrecognizedDirective()
    {
        const string markdown = """
            <!-- snippet:unknown-directive -->
            ```csharp
            DefineMap<Order, OrderDto>();
            ```
            """;

        Assert.Throws<InvalidOperationException>(() =>
            MarkdownSnippetExtractor.ExtractFromMarkdown(markdown, "directive.md"));
    }

    private static void AssertCompiles(DocSnippet snippet)
    {
        DocSnippetCompilationResult result = DocSnippetCompiler.Compile(snippet);
        if (result.Errors.IsEmpty)
        {
            return;
        }

        string formattedDiagnostics = string.Join(
            Environment.NewLine,
            result.Errors.Select(d => $"  {d.Id}: {d.GetMessage()} ({d.Location.GetLineSpan()})"));

        Assert.Fail(
            $"Documentation snippet at {snippet} failed to compile:{Environment.NewLine}" +
            $"{formattedDiagnostics}{Environment.NewLine}" +
            $"--- Wrapped Source ---{Environment.NewLine}" +
            $"{result.WrappedSource}");
    }

    private static void AssertFailsToCompile(DocSnippet snippet)
    {
        DocSnippetCompilationResult result = DocSnippetCompiler.Compile(snippet);
        Assert.False(
            result.Errors.IsEmpty,
            $"Expected snippet at {snippet} to fail compilation, but it compiled with zero errors.");
    }
}
