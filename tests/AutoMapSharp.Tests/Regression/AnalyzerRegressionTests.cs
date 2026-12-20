using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System;
using AutoMapSharp.Analyzers;
using AutoMapSharp.MigrationAnalyzer;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace AutoMapSharp.Tests.Regression;

/// <summary>
/// F27: the AMS001 analyzer used its own name normalization, stripping endings like Dto and Entity, so it disagreed
/// with the runtime. It now uses the runtime's matching rules and reads the module's naming settings.
/// </summary>
public class AnalyzerRegressionTests
{
    private static CSharpCompilation CreateCompilation(string code)
    {
        var references = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(MappingModule).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Linq.Expressions.Expression).Assembly.Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.Runtime").Location)
        };

        return CSharpCompilation.Create("F27", new[] { CSharpSyntaxTree.ParseText(code) }, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string code)
    {
        return await CreateCompilation(code)
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new MappingConfigurationAnalyzer()))
            .GetAnalyzerDiagnosticsAsync(CancellationToken.None);
    }

    [Fact]
    public async Task AMS004_CodeFixAddsForSourceMemberExclusion()
    {
        const string code = "using AutoMapSharp; using AutoMapSharp.Configuration; public class S { public int @event {get;set;} } public class D { } public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source); } }";
        using var workspace = new Microsoft.CodeAnalysis.AdhocWorkspace();
        var project = workspace.CurrentSolution.AddProject("Fix", "Fix", LanguageNames.CSharp)
            .WithParseOptions(new CSharpParseOptions(LanguageVersion.Latest))
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .AddMetadataReference(MetadataReference.CreateFromFile(typeof(object).Assembly.Location))
            .AddMetadataReference(MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location))
            .AddMetadataReference(MetadataReference.CreateFromFile(typeof(MappingModule).Assembly.Location))
            .AddMetadataReference(MetadataReference.CreateFromFile(Assembly.Load("System.Runtime").Location));
        var document = project.AddDocument("Test.cs", code);
        var diagnostics = await AnalyzeAsync(code);
        var diagnostic = Assert.Single(diagnostics.Where(d => d.Id == "AMS004"));
        CodeAction? action = null;
        var provider = new UnmappedPropertyCodeFixProvider();
        await provider.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (a, _) => action = a, CancellationToken.None));
        Assert.NotNull(action);
        var operations = await action!.GetOperationsAsync(CancellationToken.None);
        var changed = Assert.IsType<ApplyChangesOperation>(Assert.Single(operations));
        var fixedText = (await changed.ChangedSolution.GetDocument(document.Id)!.GetTextAsync()).ToString();
        Assert.Contains(".ForSourceMember(src => src.@event, opt => opt.DoNotValidate())", fixedText);
        Assert.DoesNotContain(await AnalyzeAsync(fixedText), d => d.Id == "AMS004");
    }

    [Fact]
    public async Task AMS004_UsesStaticMemberListSourceConstant()
    {
        const string code = "using AutoMapSharp; using static AutoMapSharp.Configuration.MemberList; public class S { public int Extra {get;set;} } public class D { } public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(Source); } }";
        Assert.Contains(await AnalyzeAsync(code), d => d.Id == "AMS004" && d.GetMessage().Contains("Extra"));
    }

    [Fact]
    public async Task AMS004_IncludeBaseInheritsRulesButNotMemberList()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class BS { public int Name {get;set;} public int FromAttribute {get;set;} }
public class BD { public int Name {get;set;} }
public class DS : BS { public int Extra {get;set;} }
public class DD : BD { }
public class M : MappingModule { public M(){
 DefineMap<BS,BD>().ValidateMembers(MemberList.None).ForProperty(d=>d.Name,o=>o.MapSource(s=>s.Name));
 DefineMap<DS,DD>().IncludeBase<BS,BD>().ValidateMembers(MemberList.Source);
} }";
        var diagnostics = await AnalyzeAsync(code);
        Assert.Contains(diagnostics, d => d.Id == "AMS004" && d.GetMessage().Contains("Extra"));
        Assert.Contains(diagnostics, d => d.Id == "AMS004" && d.GetMessage().Contains("FromAttribute"));
        Assert.DoesNotContain(diagnostics, d => d.Id == "AMS004" && d.GetMessage().Contains("Name"));
    }

    [Fact]
    public async Task AMS004_FlatteningConsumesExactRootDespitePrefixCollision()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class Details { public string Name {get;set;} = """"; }
public class S { public int Order {get;set;} public Details OrderDetails {get;set;} = new(); }
public class D { public string OrderDetailsName {get;set;} = """"; }
 public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source); } }";
        var compilationErrors = CreateCompilation(code).GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error);
        Assert.Empty(compilationErrors);
        var diagnostics = await AnalyzeAsync(code);
        Assert.DoesNotContain(diagnostics, d => d.Id == "AMS004" && d.GetMessage().Contains("OrderDetails"));
        Assert.Contains(diagnostics, d => d.Id == "AMS004" && d.GetMessage().Contains("Order'"));
    }

    [Fact]
    public async Task AMS004_ForCtorParamUseValueDoesNotConsumeSameNamedSourceMember()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} public int Extra {get;set;} }
public class D { public D(string text) { } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source).ForCtorParam(""text"", o=>o.UseValue(""fixed"")); } }";
        Assert.Empty(CreateCompilation(code).GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var diagnostics = await AnalyzeAsync(code);
        Assert.Contains(diagnostics, d => d.Id == "AMS004" && d.GetMessage().Contains("Text"));
    }

    [Fact]
    public async Task AMS004_ForCtorParamMapSourceDoesNotConsumeSameNamedSourceMember()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} public string Other {get;set;} }
public class D { public D(string text) { } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source).ForCtorParam(""text"", o=>o.MapSource(s=>s.Other)); } }";
        Assert.Empty(CreateCompilation(code).GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var diagnostics = await AnalyzeAsync(code);
        Assert.Contains(diagnostics, d => d.Id == "AMS004" && d.GetMessage().Contains("Text"));
        Assert.DoesNotContain(diagnostics, d => d.Id == "AMS004" && d.GetMessage().Contains("Other"));
    }

    [Fact]
    public async Task AMS001AndAMS004_DestinationFieldCanFlattenSourceProperty()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class Customer { public string Name {get;set;} = """"; }
public class S { public Customer Customer {get;set;} = new(); }
public class D { public string CustomerName; }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source); } }";
        Assert.Empty(CreateCompilation(code).GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var diagnostics = await AnalyzeAsync(code);
        Assert.DoesNotContain(diagnostics, d => d.Id == "AMS001");
        Assert.DoesNotContain(diagnostics, d => d.Id == "AMS004" && d.GetMessage().Contains("Customer"));
    }

    [Fact]
    public async Task AMS004_TracksFieldsReplacementMapSourceAndSourceMemberAttributes()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public int LegacyCode {get;set;} public int Raw; public int ByAttribute {get;set;} public int MappedValue {get;set;} public int FieldSource {get;set;} public int Extra {get;set;} }
public class BD { [SourceMember(""ByAttribute"")] public int Alias {get;set;} [SourceMember(""FieldSource"")] public int FieldAlias; public int Raw; public int Mapped {get;set;} }
public class D : BD { public int CurrentCode {get;set;} }
public class M : MappingModule { public M(){ ReplaceMemberName(""Legacy"", ""Current""); DefineMap<S,D>().ValidateMembers(MemberList.Source).ForProperty(d=>d.Alias,o=>o.MapSource(s=>s.ByAttribute)).ForProperty(d=>d.Mapped,o=>o.MapSource(s=>s.MappedValue)); } }";
        var diagnostics = await AnalyzeAsync(code);
        Assert.Contains(diagnostics, d => d.Id == "AMS004" && d.GetMessage().Contains("Extra"));
        Assert.DoesNotContain(diagnostics, d => d.Id == "AMS004" && (d.GetMessage().Contains("LegacyCode") || d.GetMessage().Contains("ByAttribute") || d.GetMessage().Contains("Raw") || d.GetMessage().Contains("MappedValue") || d.GetMessage().Contains("FieldSource")));
    }

    [Fact]
    public async Task AMS004_ConstructorParameterConsumesSourceMember()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} public int Extra {get;set;} }
public class D { public int Label {get;set;} public D(string text) { } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source); } }";
        var compilationDiagnostics = CSharpCompilation.Create("Ctor", new[] { CSharpSyntaxTree.ParseText(code) }, new[]
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(MappingModule).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Linq.Expressions.Expression).Assembly.Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.Runtime").Location)
        }, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).GetDiagnostics();
        Assert.DoesNotContain(compilationDiagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var diagnostics = await AnalyzeAsync(code);
        Assert.DoesNotContain(diagnostics, d => d.Id == "AMS004" && d.GetMessage().Contains("Text"));
        Assert.Contains(diagnostics, d => d.Id == "AMS004" && d.GetMessage().Contains("Extra"));
    }

    [Fact]
    [Trait("Finding", "F27")]
    public async Task F27_NameThatOnlyDiffersByDtoSuffix_IsReported_LikeTheRuntime()
    {
        const string code = @"
using AutoMapSharp;
public class Source { public string Customer { get; set; } = """"; }
public class Target { public string CustomerDto { get; set; } = """"; }
public class M : MappingModule { public M() { DefineMap<Source, Target>(); } }";

        var diagnostics = await AnalyzeAsync(code);

        Assert.Contains(diagnostics, d => d.Id == "AMS001" && d.GetMessage().Contains("CustomerDto"));
    }

    public class Source { public string Customer { get; set; } = ""; }
    public class Target { public string CustomerDto { get; set; } = ""; }
    public class RuntimeModule : MappingModule { public RuntimeModule() { DefineMap<Source, Target>(); } }

    [Fact]
    [Trait("Finding", "F27")]
    public void F27_RuntimeValidation_AgreesWithAnalyzer()
    {
        var error = Assert.Single(new MapEngine(new RuntimeModule()).ValidateConfiguration().Errors);
        Assert.Contains("CustomerDto", error.UnmappedProperties);
    }

    [Fact]
    [Trait("Finding", "F27")]
    public async Task F27_ModuleNamingSettings_AreRespected()
    {
        const string code = @"
using AutoMapSharp;
using AutoMapSharp.Conventions;
public class Legacy { public string m_Title { get; set; } = """"; public string CategoryModel { get; set; } = """"; public string first_name { get; set; } = """"; public string Code = """"; }
public class Clean { public string Title { get; set; } = """"; public string Category { get; set; } = """"; public string FirstName { get; set; } = """"; public string Code { get; set; } = """"; }
public class M : MappingModule
{
    public M()
    {
        RecognizePrefixes(""m_"");
        RecognizeSuffixes(""Model"");
        SourceNamingConvention = SnakeCaseNamingConvention.Instance;
        DefineMap<Legacy, Clean>();
    }
}";

        var diagnostics = await AnalyzeAsync(code);

        Assert.DoesNotContain(diagnostics, d => d.Id == "AMS001");
    }

    [Fact]
    [Trait("Finding", "F27")]
    public async Task F27_DestinationPrefixesAndReplacements_AreRespected()
    {
        const string code = @"
using AutoMapSharp;
public class Row { public string Name { get; set; } = """"; public string Straße { get; set; } = """"; }
public class View { public string DtoName { get; set; } = """"; public string Strasse { get; set; } = """"; }
public class M : MappingModule
{
    public M()
    {
        RecognizeDestinationPrefixes(""Dto"");
        ReplaceMemberName(""ß"", ""ss"");
        DefineMap<Row, View>();
    }
}";

        var diagnostics = await AnalyzeAsync(code);

        Assert.DoesNotContain(diagnostics, d => d.Id == "AMS001");
    }

    [Fact]
    [Trait("Finding", "F27")]
    public async Task F27_ForCtorParamAndForPath_CountAsMapped_LikeTheRuntime()
    {
        const string code = @"
using AutoMapSharp;
public class Item { public string Code { get; set; } = """"; public string City { get; set; } = """"; }
public record Label(string Text, int Copies);
public class Address { public string Town { get; set; } = """"; }
public class Shipment { public Address? Destination { get; set; } }
public class M : MappingModule
{
    public M()
    {
        DefineMap<Item, Label>()
            .ForCtorParam(""text"", o => o.MapSource(s => s.Code))
            .ForCtorParam(""copies"", o => o.UseValue(1));
        DefineMap<Item, Shipment>()
            .ForPath(d => d.Destination!.Town, o => o.MapSource(s => s.City));
    }
}";

        var diagnostics = await AnalyzeAsync(code);

        Assert.DoesNotContain(diagnostics, d => d.Id == "AMS001");
    }

    [Fact]
    [Trait("Finding", "F27")]
    public async Task F27_ExtensionMethodsAttributesAndDictionaries_AgreeWithRuntime()
    {
        const string code = @"
using System.Collections.Generic;
using AutoMapSharp;
public class Customer { public List<int> Orders { get; set; } = new(); }
public static class CustomerExtensions { public static int OrderCount(this Customer c) => c.Orders.Count; }
public class Summary
{
    public int OrderCount { get; set; }
    [SkipMap] public string Internal { get; set; } = """";
    [SourceMember(""Orders"")] public List<int> Ids { get; set; } = new();
}
public class Person { public string Name { get; set; } = """"; }
public class M : MappingModule
{
    public M()
    {
        IncludeSourceExtensionMethods(typeof(CustomerExtensions));
        DefineMap<Customer, Summary>();
        DefineMap<Dictionary<string, object>, Person>();
    }
}";

        var diagnostics = await AnalyzeAsync(code);

        Assert.DoesNotContain(diagnostics, d => d.Id == "AMS001");
    }
    [Fact]
    [Trait("Issue", "6")]
    public void Descriptors_HaveValidIdsCategoriesSeveritiesAndHelpLinks()
    {
        const string analyzerDocs = "https://github.com/mrehman29/AutoMapSharp/blob/main/docs/features/roslyn-analyzers-and-diagnostics.md";
        const string migrationDocs = "https://github.com/mrehman29/AutoMapSharp/blob/main/docs/migration/analyzer-setup.md#migration-diagnostic-rules-amsmig";

        // The frozen 1.0.0 contract. Changing a category or severity here must go through AnalyzerReleases.Unshipped.md.
        var expected = new (DiagnosticDescriptor Descriptor, string Id, string Category, DiagnosticSeverity Severity, string HelpLink)[]
        {
            (DiagnosticDescriptors.UnmappedDestinationProperty, "AMS001", "Usage", DiagnosticSeverity.Warning, analyzerDocs + "#ams001-unmapped-destination-property"),
            (DiagnosticDescriptors.IncompatiblePropertyTypes, "AMS002", "Usage", DiagnosticSeverity.Error, analyzerDocs + "#ams002-incompatible-property-types"),
            (DiagnosticDescriptors.PotentialCircularReference, "AMS003", "Design", DiagnosticSeverity.Warning, analyzerDocs + "#ams003-potential-circular-reference"),
            (DiagnosticDescriptors.UnmappedSourceMember, "AMS004", "Usage", DiagnosticSeverity.Warning, analyzerDocs + "#ams004-unmapped-source-member"),
            (MigrationDiagnosticDescriptors.UsingAutoMapper, "AMSMIG001", "Migration", DiagnosticSeverity.Warning, migrationDocs),
            (MigrationDiagnosticDescriptors.InheritsProfile, "AMSMIG002", "Migration", DiagnosticSeverity.Warning, migrationDocs),
            (MigrationDiagnosticDescriptors.CreateMapUsage, "AMSMIG003", "Migration", DiagnosticSeverity.Warning, migrationDocs),
            (MigrationDiagnosticDescriptors.ForMemberUsage, "AMSMIG004", "Migration", DiagnosticSeverity.Warning, migrationDocs),
            (MigrationDiagnosticDescriptors.MapFromUsage, "AMSMIG005", "Migration", DiagnosticSeverity.Warning, migrationDocs),
            (MigrationDiagnosticDescriptors.IgnoreUsage, "AMSMIG006", "Migration", DiagnosticSeverity.Warning, migrationDocs),
            (MigrationDiagnosticDescriptors.ProjectToUsage, "AMSMIG007", "Migration", DiagnosticSeverity.Warning, migrationDocs),
            (MigrationDiagnosticDescriptors.IMapperUsage, "AMSMIG008", "Migration", DiagnosticSeverity.Warning, migrationDocs),
        };

        Assert.Equal(expected.Length, expected.Select(e => e.Descriptor.Id).Distinct().Count());

        foreach (var (descriptor, id, category, severity, helpLink) in expected)
        {
            Assert.Equal(id, descriptor.Id);
            Assert.Matches(@"^AMS(MIG)?\d{3}$", descriptor.Id);
            Assert.Equal(category, descriptor.Category);
            Assert.Equal(severity, descriptor.DefaultSeverity);
            Assert.True(descriptor.IsEnabledByDefault, id);
            Assert.False(string.IsNullOrWhiteSpace(descriptor.Title.ToString()), id);
            Assert.False(string.IsNullOrWhiteSpace(descriptor.MessageFormat.ToString()), id);
            Assert.Equal(helpLink, descriptor.HelpLinkUri);
            Assert.True(Uri.TryCreate(descriptor.HelpLinkUri, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps, id);
        }

        // Every descriptor is reported by its analyzer, and the analyzers report nothing outside this list.
        var supported = new MappingConfigurationAnalyzer().SupportedDiagnostics
            .Concat(new AutoMapperMigrationAnalyzer().SupportedDiagnostics)
            .Select(d => d.Id)
            .OrderBy(x => x, StringComparer.Ordinal);
        Assert.Equal(expected.Select(e => e.Id).OrderBy(x => x, StringComparer.Ordinal), supported);
    }

    // Issue #45: ForCtorParam rules count in the AMS004 constructor gate, and their names may be nameof/constant expressions.

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeCompilingAsync(string code)
    {
        Assert.Empty(CreateCompilation(code).GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var diagnostics = await AnalyzeAsync(code);
        Assert.DoesNotContain(diagnostics, d => d.Id == "AD0001");
        return diagnostics;
    }

    private static bool IsAms004For(Diagnostic d, string member) =>
        d.Id == "AMS004" && d.Properties.TryGetValue("PropertyName", out var name) && name == member;

    private static string[] Ams004Members(ImmutableArray<Diagnostic> diagnostics) =>
        diagnostics.Where(d => d.Id == "AMS004")
            .Select(d => d.Properties.TryGetValue("PropertyName", out var name) ? name ?? string.Empty : string.Empty)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    [Fact]
    [Trait("Issue", "45")]
    public async Task AMS004_ForCtorParamRuleSatisfiesConstructorGate()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public int Id {get;set;} public string First {get;set;} = """"; public string Last {get;set;} = """"; public int Extra {get;set;} }
public class D { public D(int id, string fullName) { } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source).ForCtorParam(""fullName"", o => o.MapSource(s => s.First + "" "" + s.Last)); } }";
        var diagnostics = await AnalyzeCompilingAsync(code);
        Assert.DoesNotContain(diagnostics, d => IsAms004For(d, "Id"));
        Assert.DoesNotContain(diagnostics, d => IsAms004For(d, "First"));
        Assert.DoesNotContain(diagnostics, d => IsAms004For(d, "Last"));
        Assert.Contains(diagnostics, d => IsAms004For(d, "Extra"));
    }

    [Fact]
    [Trait("Issue", "45")]
    public async Task AMS004_ForCtorParamUseValueSatisfiesConstructorGate()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public int Id {get;set;} public int Extra {get;set;} }
public class D { public D(int id, int copies) { } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source).ForCtorParam(""copies"", o => o.UseValue(1)); } }";
        var diagnostics = await AnalyzeCompilingAsync(code);
        Assert.DoesNotContain(diagnostics, d => IsAms004For(d, "Id"));
        Assert.Contains(diagnostics, d => IsAms004For(d, "Extra"));
    }

    [Fact]
    [Trait("Issue", "45")]
    public async Task AMS004_ForCtorParamNameofResolvesParameterName()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public record Label(string Text, int Copies);
public class S { public string Code {get;set;} = """"; public int Extra {get;set;} }
public class M : MappingModule { public M(){ DefineMap<S,Label>().ValidateMembers(MemberList.Source)
    .ForCtorParam(nameof(Label.Text), o => o.MapSource(s => s.Code))
    .ForCtorParam(nameof(Label.Copies), o => o.UseValue(1)); } }";
        var diagnostics = await AnalyzeCompilingAsync(code);
        Assert.DoesNotContain(diagnostics, d => IsAms004For(d, "Code"));
        Assert.Contains(diagnostics, d => IsAms004For(d, "Extra"));

        // MemberList.Source turns AMS001 off, so check the destination side with the default member list.
        var destinationDiagnostics = await AnalyzeCompilingAsync(code.Replace(".ValidateMembers(MemberList.Source)", ""));
        Assert.DoesNotContain(destinationDiagnostics, d => d.Id == "AMS001");
    }

    [Fact]
    [Trait("Issue", "45")]
    public async Task AMS004_ForCtorParamConstantNameResolves()
    {
        const string types = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public static class P { public const string Full = ""full"" + ""Name""; }
public class S { public int Id {get;set;} public int Extra {get;set;} }
public class D { public D(int id, string fullName) { } }
";
        foreach (var body in new[]
                 {
                     @"DefineMap<S,D>().ValidateMembers(MemberList.Source).ForCtorParam(P.Full, o => o.UseValue(""""));",
                     @"const string n = ""fullName""; DefineMap<S,D>().ValidateMembers(MemberList.Source).ForCtorParam(n, o => o.UseValue(""""));",
                 })
        {
            var diagnostics = await AnalyzeCompilingAsync(types + "public class M : MappingModule { public M(){ " + body + " } }");
            Assert.DoesNotContain(diagnostics, d => IsAms004For(d, "Id"));
            Assert.Contains(diagnostics, d => IsAms004For(d, "Extra"));
        }
    }

    [Fact]
    [Trait("Issue", "45")]
    public async Task AMS004_ForCtorParamNameofUseValueDoesNotConsumeSameNamedSourceMember()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public int Extra {get;set;} }
public record D(string Text);
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source).ForCtorParam(nameof(D.Text), o => o.UseValue(""fixed"")); } }";
        var diagnostics = await AnalyzeCompilingAsync(code);
        Assert.Contains(diagnostics, d => IsAms004For(d, "Text"));
        Assert.Contains(diagnostics, d => IsAms004For(d, "Extra"));
    }

    [Fact]
    [Trait("Issue", "45")]
    public async Task AMS004_ForCtorParamNonConstantName_IsIgnoredSafely()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public int Id {get;set;} public int Extra {get;set;} }
public class D { public D(int id, string fullName) { } }
public class M : MappingModule { public M(){ var name = ""fullName"";
    DefineMap<S,D>().ValidateMembers(MemberList.Source).ForCtorParam(name, o => o.UseValue("""")); } }";
        var diagnostics = await AnalyzeCompilingAsync(code);
        // The name is only known at run time, so the analyzer cannot count the rule and D fails the gate.
        Assert.Contains(diagnostics, d => IsAms004For(d, "Id"));
        Assert.Contains(diagnostics, d => IsAms004For(d, "Extra"));
    }

    public class CtorGateSource { public int Id { get; set; } public string First { get; set; } = ""; public string Last { get; set; } = ""; }
    public class CtorGateDestination { public CtorGateDestination(int id, string fullName) { } }
    public class CtorGateModule : MappingModule
    {
        public CtorGateModule()
        {
            DefineMap<CtorGateSource, CtorGateDestination>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source)
                .ForCtorParam("fullName", o => o.MapSource(s => s.First + " " + s.Last));
        }
    }

    [Fact]
    [Trait("Issue", "45")]
    public void AMS004_ForCtorParamRuleSatisfiesConstructorGate_RuntimeAgrees()
    {
        var errors = new MapEngine(new CtorGateModule()).ValidateConfiguration().Errors;
        Assert.DoesNotContain(errors, e => e.UnmappedSourceMembers.Contains("Id"));
    }

    [Fact]
    [Trait("Issue", "45")]
    public async Task AMS004_ForCtorParamRulesCanSelectLargerConstructor_LikeTheRuntime()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public int A {get;set;} public int Z {get;set;} }
public class D { public D(int a, int b, int c) { } public D(int a, int z) { } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source)
    .ForCtorParam(""b"", o => o.UseValue(0)).ForCtorParam(""c"", o => o.UseValue(0)); } }";
        var diagnostics = await AnalyzeCompilingAsync(code);
        Assert.DoesNotContain(diagnostics, d => IsAms004For(d, "A"));
        Assert.Contains(diagnostics, d => IsAms004For(d, "Z"));
    }

    [Fact]
    [Trait("Issue", "45")]
    public async Task AMS004_IncludeBaseInheritsForCtorParamForConstructorGate()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class BS { public int Id {get;set;} }
public class BD { public BD() { } }
public class DS : BS { public int Extra {get;set;} }
public class DD : BD { public DD(int id, string fullName) { } }
public class M : MappingModule { public M(){
 DefineMap<BS,BD>().ValidateMembers(MemberList.None).ForCtorParam(""fullName"", o => o.UseValue(""""));
 DefineMap<DS,DD>().IncludeBase<BS,BD>().ValidateMembers(MemberList.Source);
} }";
        var diagnostics = await AnalyzeCompilingAsync(code);
        Assert.DoesNotContain(diagnostics, d => IsAms004For(d, "Id"));
        Assert.Contains(diagnostics, d => IsAms004For(d, "Extra"));
    }

    // Issue #72: the AMS004 constructor gate counts non-ignored ForProperty rules and matches ctor parameters
    // with the runtime source-member matching (conventions + flattening), plus the PropertyRule field model.

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_ForPropertyUseValueOnCtorParam_ConsumesNothing()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source).ForProperty(d=>d.Text, o=>o.UseValue(""fixed"")); } }";
        Assert.Equal(new[] { "Extra", "Other", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_ForPropertyUseValue_CountsInGate_NoSameNamedSource()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public int Id {get;set;} public int Extra {get;set;} }
public class D { public string FullName {get;set;} = """"; public D(int id, string fullName) { } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source).ForProperty(d=>d.FullName, o=>o.UseValue("""")); } }";
        Assert.Equal(new[] { "Extra" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_ForPropertyMapSourceOnCtorParam_ConsumesLambdaSource()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source).ForProperty(d=>d.Text, o=>o.MapSource(s=>s.Other)); } }";
        Assert.Equal(new[] { "Extra", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_ForPropertySkipOnCtorParam_ConsumesNothing()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source).ForProperty(d=>d.Text, o=>o.Skip()); } }";
        Assert.Equal(new[] { "Extra", "Other", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_ForPropertyMemberResolverOnCtorParam_CreditsConventionMatch()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public sealed class MemberResolver : IMemberValueResolver<S, D, string, string> {
    public string Resolve(S s, D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember; }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source).ForProperty(d=>d.Text, o=>o.MapWith(typeof(MemberResolver))); } }";
        Assert.Equal(new[] { "Extra", "Other" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_ForPropertyPropertyResolverOnlyOnCtorParam_CreditsNothing()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public sealed class SourceOnlyResolver : IPropertyResolver<S, D, string> {
    public string Resolve(S s, D d, ResolutionContext c) => s.Text; }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source).ForProperty(d=>d.Text, o=>o.MapWith(typeof(SourceOnlyResolver))); } }";
        Assert.Equal(new[] { "Extra", "Other", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_ForPropertyMapWithLambdaOnCtorParam_ConsumesLambdaSource()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public sealed class R : IMemberValueResolver<S, D, string, string> {
    public string Resolve(S s, D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember; }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source).ForProperty(d=>d.Text, o=>o.MapWith<R,string>(s=>s.Other)); } }";
        Assert.Equal(new[] { "Extra", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_ForPropertyConvertUsingLambdaOnCtorParam_ConsumesLambdaSource()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public sealed class C : IValueConverter<string, string> {
    public string Convert(string sourceMember, ResolutionContext context) => sourceMember; }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source).ForProperty(d=>d.Text, o=>o.ConvertUsing<C,string>(s=>s.Other)); } }";
        Assert.Equal(new[] { "Extra", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_PlainForPropertyRule_FallsThroughToConvention()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source).ForProperty(d=>d.Text, o=>o.If((s,d)=>true)); } }";
        Assert.Equal(new[] { "Extra", "Other" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_PrefixConventionCtorParam()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string m_Title {get;set;} = """"; public int Extra {get;set;} }
public class D { public D(string title) { } }
public class M : MappingModule { public M(){ RecognizePrefixes(""m_""); DefineMap<S,D>().ValidateMembers(MemberList.Source); } }";
        Assert.Equal(new[] { "Extra" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_SuffixConventionCtorParam()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string TitleModel {get;set;} = """"; public int Extra {get;set;} }
public class D { public D(string title) { } }
public class M : MappingModule { public M(){ RecognizeSuffixes(""Model""); DefineMap<S,D>().ValidateMembers(MemberList.Source); } }";
        Assert.Equal(new[] { "Extra" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_FlattenedCtorParam_SelectsLargerCtor()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class Customer { public string Name {get;set;} = """"; }
public class S { public int A {get;set;} public Customer Customer {get;set;} = new(); public int Extra {get;set;} }
public class D { public D(int a) { } public D(int a, string customerName) { } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source); } }";
        Assert.Equal(new[] { "Extra" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_SkippedMapSourceRule_OrdinaryMember()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
using System;
public class ConvSource { public DateTime Value {get;set;} public string Extra {get;set;} = """"; }
public class ConvDest { public int Text {get;set;} public string Extra {get;set;} = """"; }
public class M : MappingModule { public M(){ DefineMap<ConvSource,ConvDest>().ValidateMembers(MemberList.Source)
    .ForProperty(d=>d.Text, o=>o.MapSource(s=>s.Value).Skip()); } }";
        Assert.Equal(new[] { "Value" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_LargerConstructorSwitch_DropsConsumedSource()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public int A {get;set;} public int B {get;set;} }
public class D { public string C {get;set;} = """"; public D(int a) { } public D(int b, string c) { } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source).ForProperty(d=>d.C, o=>o.UseValue("""")); } }";
        Assert.Equal(new[] { "A" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_IncludeBaseForPropertyForConstructorGate()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class BS { public int Id {get;set;} }
public class BD { public string FullName {get;set;} = """"; }
public class DS : BS { public int Extra {get;set;} }
public class DD : BD { public DD(int id, string fullName) { } }
public class M : MappingModule { public M(){
  DefineMap<BS,BD>().ValidateMembers(MemberList.None).ForProperty(d=>d.FullName, o=>o.UseValue(""""));
  DefineMap<DS,DD>().IncludeBase<BS,BD>().ValidateMembers(MemberList.Source);
} }";
        Assert.Equal(new[] { "Extra" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_MapWithMemberResolverThenMapSource_ConsumesLambda()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public sealed class MemberResolver : IMemberValueResolver<S, D, string, string> {
    public string Resolve(S s, D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember; }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source)
    .ForProperty(d=>d.Text, o=>o.MapWith(typeof(MemberResolver)).MapSource(s=>s.Other)); } }";
        Assert.Equal(new[] { "Extra", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_MapWithMemberResolverAndMapSource_TwoCalls_ConsumesLambda()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public sealed class MemberResolver : IMemberValueResolver<S, D, string, string> {
    public string Resolve(S s, D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember; }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source)
    .ForProperty(d=>d.Text, o=>o.MapWith(typeof(MemberResolver)))
    .ForProperty(d=>d.Text, o=>o.MapSource(s=>s.Other)); } }";
        Assert.Equal(new[] { "Extra", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_TwoMapSourceCalls_LastWins()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string A {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source)
    .ForProperty(d=>d.Text, o=>o.MapSource(s=>s.A))
    .ForProperty(d=>d.Text, o=>o.MapSource(s=>s.Other)); } }";
        Assert.Equal(new[] { "A", "Extra", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_IncludeBaseOwnForPropertyOverridesBaseRule()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class BS { public string FullName {get;set;} = """"; public int Extra {get;set;} }
public class BD { public string FullName {get;set;} = """"; }
public class DS : BS { }
public class DD : BD { public DD(string fullName) { } }
public class M : MappingModule { public M(){
  DefineMap<BS,BD>().ValidateMembers(MemberList.None).ForProperty(d=>d.FullName, o=>o.UseValue(""x""));
  DefineMap<DS,DD>().IncludeBase<BS,BD>().ValidateMembers(MemberList.Source).ForProperty(d=>d.FullName, o=>o.If((s,d)=>true));
} }";
        Assert.Equal(new[] { "Extra" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_TwoMapSourceOneLambda_LastWins()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public string A {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source)
    .ForProperty(d=>d.Text, o=>o.MapSource(s=>s.A).MapSource(s=>s.Other)); } }";
        Assert.Equal(new[] { "A", "Extra", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_OrderedMapWithOneLambda_LastMember()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public sealed class MemberResolver : IMemberValueResolver<S, D, string, string> {
    public string Resolve(S s, D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember; }
public sealed class SourceOnlyResolver : IPropertyResolver<S, D, string> {
    public string Resolve(S s, D d, ResolutionContext c) => s.Text; }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source)
    .ForProperty(d=>d.Text, o=>o.MapWith(typeof(SourceOnlyResolver)).MapWith(typeof(MemberResolver))); } }";
        Assert.Equal(new[] { "Extra", "Other" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_OrderedMapWithOneLambda_LastProperty()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public sealed class MemberResolver : IMemberValueResolver<S, D, string, string> {
    public string Resolve(S s, D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember; }
public sealed class SourceOnlyResolver : IPropertyResolver<S, D, string> {
    public string Resolve(S s, D d, ResolutionContext c) => s.Text; }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source)
    .ForProperty(d=>d.Text, o=>o.MapWith(typeof(MemberResolver)).MapWith(typeof(SourceOnlyResolver))); } }";
        Assert.Equal(new[] { "Extra", "Other", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_ForPathMapSource_ConsumesSourceMember()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class Item { public string City {get;set;} = """"; public int Extra {get;set;} }
public class Address { public string Town {get;set;} = """"; }
public class Shipment { public Address? Destination {get;set;} }
public class M : MappingModule { public M(){ DefineMap<Item, Shipment>().ValidateMembers(MemberList.Source)
    .ForPath(d=>d.Destination!.Town, o=>o.MapSource(s=>s.City)); } }";
        Assert.Equal(new[] { "Extra" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_BlockLambdaTwoMapSource_LastWins()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public string A {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source)
    .ForProperty(d=>d.Text, o => { o.MapSource(s=>s.A); o.MapSource(s=>s.Other); }); } }";
        Assert.Equal(new[] { "A", "Extra", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_BlockLambdaOrderedMapWith_LastMember()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public sealed class MemberResolver : IMemberValueResolver<S, D, string, string> {
    public string Resolve(S s, D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember; }
public sealed class SourceOnlyResolver : IPropertyResolver<S, D, string> {
    public string Resolve(S s, D d, ResolutionContext c) => s.Text; }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source)
    .ForProperty(d=>d.Text, o => { o.MapWith(typeof(SourceOnlyResolver)); o.MapWith(typeof(MemberResolver)); }); } }";
        Assert.Equal(new[] { "Extra", "Other" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_BlockLambdaOrderedMapWith_LastProperty()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public sealed class MemberResolver : IMemberValueResolver<S, D, string, string> {
    public string Resolve(S s, D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember; }
public sealed class SourceOnlyResolver : IPropertyResolver<S, D, string> {
    public string Resolve(S s, D d, ResolutionContext c) => s.Text; }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source)
    .ForProperty(d=>d.Text, o => { o.MapWith(typeof(MemberResolver)); o.MapWith(typeof(SourceOnlyResolver)); }); } }";
        Assert.Equal(new[] { "Extra", "Other", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_MapSourceThenIf_KeepsSourceExpression()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source)
    .ForProperty(d=>d.Text, o=>o.MapSource(s=>s.Other))
    .ForProperty(d=>d.Text, o=>o.If((s,d)=>true)); } }";
        Assert.Equal(new[] { "Extra", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_BlockLambdaMapSourceThenIf_ConsumesOther()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source)
    .ForProperty(d=>d.Text, o => { o.MapSource(s=>s.Other).If((s,d)=>true); }); } }";
        Assert.Equal(new[] { "Extra", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_BlockLambdaMapSourceThenMapWith_ConsumesOther()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class D { public string Text {get;set;} = """"; public D(string text) { Text = text; } }
public sealed class MemberResolver : IMemberValueResolver<S, D, string, string> {
    public string Resolve(S s, D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember; }
public class M : MappingModule { public M(){ DefineMap<S,D>().ValidateMembers(MemberList.Source)
    .ForProperty(d=>d.Text, o => { o.MapSource(s=>s.Other).MapWith(typeof(MemberResolver)); }); } }";
        Assert.Equal(new[] { "Extra", "Text" }, Ams004Members(await AnalyzeCompilingAsync(code)));
    }

    // Issue #72 runtime-parity probes: the analyzer's AMS004 set equals the runtime validator's UnmappedSourceMembers.

    public class P11S { public string Text { get; set; } = ""; public string Other { get; set; } = ""; public int Extra { get; set; } }
    public class P11D { public string Text { get; set; } = ""; public P11D(string text) { Text = text; } }
    public class P11M : MappingModule
    {
        public P11M() => DefineMap<P11S, P11D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source)
            .ForProperty(d => d.Text, o => o.UseValue("fixed"));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_ForPropertyUseValueOnCtorParam_RuntimeAgrees()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P11S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class P11D { public string Text {get;set;} = """"; public P11D(string text) { Text = text; } }
public class P11M : MappingModule { public P11M() => DefineMap<P11S,P11D>().ValidateMembers(MemberList.Source)
    .ForProperty(d => d.Text, o => o.UseValue(""fixed"")); }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P11M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Extra", "Other", "Text" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P12Customer { public string Name { get; set; } = ""; }
    public class P12S { public P12Customer Customer { get; set; } = new(); public string m_Title { get; set; } = ""; public int Extra { get; set; } }
    public class P12D { public P12D(string title, string customerName) { } }
    public class P12M : MappingModule
    {
        public P12M()
        {
            RecognizePrefixes("m_");
            DefineMap<P12S, P12D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source);
        }
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_ConventionFlattenedCtorParam_RuntimeAgrees()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P12Customer { public string Name {get;set;} = """"; }
public class P12S { public P12Customer Customer {get;set;} = new(); public string m_Title {get;set;} = """"; public int Extra {get;set;} }
public class P12D { public P12D(string title, string customerName) { } }
public class P12M : MappingModule { public P12M() { RecognizePrefixes(""m_""); DefineMap<P12S,P12D>().ValidateMembers(MemberList.Source); } }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P12M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Extra" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }
}
