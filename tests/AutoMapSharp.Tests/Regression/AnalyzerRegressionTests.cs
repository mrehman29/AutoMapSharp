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

    // Issue #72 CodeRabbit follow-ups: IncludeBase replacement order, method eligibility, option-chain scoping,
    // block-local initializers, and unresolved resolver classification.

    public class P41A { public int Id { get; set; } }
    public class P41B { public string Other { get; set; } = ""; }
    public class P41BD { public string FullName { get; set; } = ""; }
    public class P41DS { public string Other { get; set; } = ""; public int Extra { get; set; } }
    public class P41DD { public string FullName { get; set; } = ""; public P41DD(string fullName) { FullName = fullName; } }
    public class P41M : MappingModule
    {
        public P41M()
        {
            DefineMap<P41A, P41BD>().ValidateMembers(AutoMapSharp.Configuration.MemberList.None)
                .ForProperty(d => d.FullName, o => o.UseValue("fixed"));
            DefineMap<P41B, P41BD>().ValidateMembers(AutoMapSharp.Configuration.MemberList.None)
                .ForProperty(d => d.FullName, o => o.MapSource(s => s.Other));
            DefineMap<P41DS, P41DD>().IncludeBase<P41A, P41BD>().IncludeBase<P41B, P41BD>()
                .ValidateMembers(AutoMapSharp.Configuration.MemberList.Source);
        }
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_MultipleIncludeBaseLaterBaseRuleReplacesEarlier()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P41A { public int Id {get;set;} }
public class P41B { public string Other {get;set;} = """"; }
public class P41BD { public string FullName {get;set;} = """"; }
public class P41DS { public string Other {get;set;} = """"; public int Extra {get;set;} }
public class P41DD { public string FullName {get;set;} = """"; public P41DD(string fullName) { FullName = fullName; } }
public class P41M : MappingModule { public P41M(){
  DefineMap<P41A,P41BD>().ValidateMembers(MemberList.None).ForProperty(d=>d.FullName, o=>o.UseValue(""fixed""));
  DefineMap<P41B,P41BD>().ValidateMembers(MemberList.None).ForProperty(d=>d.FullName, o=>o.MapSource(s=>s.Other));
  DefineMap<P41DS,P41DD>().IncludeBase<P41A,P41BD>().IncludeBase<P41B,P41BD>().ValidateMembers(MemberList.Source);
} }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P41M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Extra" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P42A { public string A { get; set; } = ""; }
    public class P42B { public string Other { get; set; } = ""; }
    public class P42BD { public string FullName { get; set; } = ""; }
    public class P42DS { public string A { get; set; } = ""; public string Other { get; set; } = ""; public int Extra { get; set; } }
    public class P42DD { public string FullName { get; set; } = ""; public P42DD(string fullName) { FullName = fullName; } }
    public class P42M : MappingModule
    {
        public P42M()
        {
            DefineMap<P42A, P42BD>().ValidateMembers(AutoMapSharp.Configuration.MemberList.None)
                .ForProperty(d => d.FullName, o => o.MapSource(s => s.A));
            DefineMap<P42B, P42BD>().ValidateMembers(AutoMapSharp.Configuration.MemberList.None)
                .ForProperty(d => d.FullName, o => o.If((s, d) => true));
            DefineMap<P42DS, P42DD>().IncludeBase<P42A, P42BD>().IncludeBase<P42B, P42BD>()
                .ValidateMembers(AutoMapSharp.Configuration.MemberList.Source);
        }
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_MultipleIncludeBaseLaterPlainRuleReplacesSourceRule()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P42A { public string A {get;set;} = """"; }
public class P42B { public string Other {get;set;} = """"; }
public class P42BD { public string FullName {get;set;} = """"; }
public class P42DS { public string A {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class P42DD { public string FullName {get;set;} = """"; public P42DD(string fullName) { FullName = fullName; } }
public class P42M : MappingModule { public P42M(){
  DefineMap<P42A,P42BD>().ValidateMembers(MemberList.None).ForProperty(d=>d.FullName, o=>o.MapSource(s=>s.A));
  DefineMap<P42B,P42BD>().ValidateMembers(MemberList.None).ForProperty(d=>d.FullName, o=>o.If((s,d)=>true));
  DefineMap<P42DS,P42DD>().IncludeBase<P42A,P42BD>().IncludeBase<P42B,P42BD>().ValidateMembers(MemberList.Source);
} }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P42M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "A", "Extra", "Other" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P21S
    {
        public int A { get; set; }
        public int Z { get; set; }
        private int GetMissing() => 1;
        public override string ToString() => "";
    }
    public class P21D { public P21D(int a, int missing, string toString) { } public P21D(int z) { } }
    public class P21M : MappingModule
    {
        public P21M() => DefineMap<P21S, P21D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source);
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_PrivateAndObjectOverrideMethodsExcludedFromCtorGate()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P21S {
  public int A {get;set;}
  public int Z {get;set;}
  private int GetMissing() => 1;
  public override string ToString() => """";
}
public class P21D { public P21D(int a, int missing, string toString) { } public P21D(int z) { } }
public class P21M : MappingModule { public P21M(){ DefineMap<P21S,P21D>().ValidateMembers(MemberList.Source); } }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P21M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "A" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P22S { public int A { get; set; } public int Z { get; set; } public int GetMissing() => 1; }
    public class P22D { public P22D(int a, int missing) { } public P22D(int z) { } }
    public class P22M : MappingModule
    {
        public P22M() => DefineMap<P22S, P22D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source);
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_PublicSourceMethodSatisfiesCtorGate()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P22S { public int A {get;set;} public int Z {get;set;} public int GetMissing() => 1; }
public class P22D { public P22D(int a, int missing) { } public P22D(int z) { } }
public class P22M : MappingModule { public P22M(){ DefineMap<P22S,P22D>().ValidateMembers(MemberList.Source); } }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P22M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Z" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P23S { public int A { get; set; } public int Z { get; set; } }
    public class P23D { public P23D(int a, int missing) { } public P23D(int z) { } }
    public class P23M : MappingModule
    {
        public P23M()
        {
            IncludeSourceExtensionMethods(typeof(P23Extensions));
            DefineMap<P23S, P23D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source);
        }
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_PrivateExtensionMethodExcludedFromCtorGate()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P23S { public int A {get;set;} public int Z {get;set;} }
public static class P23Extensions { private static int GetMissing(this P23S s) => 1; }
public class P23D { public P23D(int a, int missing) { } public P23D(int z) { } }
public class P23M : MappingModule { public P23M(){
  IncludeSourceExtensionMethods(typeof(P23Extensions));
  DefineMap<P23S,P23D>().ValidateMembers(MemberList.Source);
} }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P23M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "A" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P24S { public int A { get; set; } public int Z { get; set; } }
    public class P24D { public P24D(int a, int missing) { } public P24D(int z) { } }
    public class P24M : MappingModule
    {
        public P24M()
        {
            IncludeSourceExtensionMethods(typeof(P24Extensions));
            DefineMap<P24S, P24D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source);
        }
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_PublicExtensionMethodSatisfiesCtorGate()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P24S { public int A {get;set;} public int Z {get;set;} }
public static class P24Extensions { public static int GetMissing(this P24S s) => 1; }
public class P24D { public P24D(int a, int missing) { } public P24D(int z) { } }
public class P24M : MappingModule { public P24M(){
  IncludeSourceExtensionMethods(typeof(P24Extensions));
  DefineMap<P24S,P24D>().ValidateMembers(MemberList.Source);
} }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P24M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Z" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P31S { public List<int> Items { get; set; } = new(); public string Other { get; set; } = ""; public int Extra { get; set; } }
    public class P31D { public int Total { get; set; } public P31D(int total) { Total = total; } }
    public class P31M : MappingModule
    {
        public P31M() => DefineMap<P31S, P31D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source)
            .ForProperty(d => d.Total, o => o.MapSource(s => s.Items.Skip(1).Count()));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_NestedLambdaOptionNamesIgnored()
    {
        const string code = @"using System.Collections.Generic; using System.Linq;
using AutoMapSharp; using AutoMapSharp.Configuration;
public class P31S { public List<int> Items {get;set;} = new(); public string Other {get;set;} = """"; public int Extra {get;set;} }
public class P31D { public int Total {get;set;} public P31D(int total) { Total = total; } }
public class P31M : MappingModule { public P31M(){ DefineMap<P31S,P31D>().ValidateMembers(MemberList.Source)
  .ForProperty(d=>d.Total, o=>o.MapSource(s=>s.Items.Skip(1).Count())); } }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P31M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Extra", "Other" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P32S { public string Text { get; set; } = ""; public string Other { get; set; } = ""; public int Extra { get; set; } }
    public class P32D { public string Text { get; set; } = ""; public P32D(string text) { Text = text; } }
    public class P32M : MappingModule
    {
        public P32M() => DefineMap<P32S, P32D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source)
            .ForProperty(d => d.Text, o =>
            {
                var configured = o.MapSource(s => s.Other);
                _ = configured;
            });
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_BlockLambdaLocalInitializerExtractsSource()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P32S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class P32D { public string Text {get;set;} = """"; public P32D(string text) { Text = text; } }
public class P32M : MappingModule { public P32M(){ DefineMap<P32S,P32D>().ValidateMembers(MemberList.Source)
  .ForProperty(d=>d.Text, o => { var configured = o.MapSource(s=>s.Other); _ = configured; }); } }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P32M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Extra", "Text" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P33S { public string Text { get; set; } = ""; public string A { get; set; } = ""; public string Other { get; set; } = ""; public int Extra { get; set; } }
    public class P33D { public string Text { get; set; } = ""; public P33D(string text) { Text = text; } }
    public class P33M : MappingModule
    {
        public P33M() => DefineMap<P33S, P33D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source)
            .ForProperty(d => d.Text, o =>
            {
                o.MapSource(s => s.A);
                var configured = o.MapSource(s => s.Other);
                _ = configured;
            });
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_BlockLambdaLocalInitializerLastWriterWins()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P33S { public string Text {get;set;} = """"; public string A {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class P33D { public string Text {get;set;} = """"; public P33D(string text) { Text = text; } }
public class P33M : MappingModule { public P33M(){ DefineMap<P33S,P33D>().ValidateMembers(MemberList.Source)
  .ForProperty(d=>d.Text, o => { o.MapSource(s=>s.A); var configured = o.MapSource(s=>s.Other); _ = configured; }); } }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P33M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "A", "Extra", "Text" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P51S { public string Text { get; set; } = ""; public string Other { get; set; } = ""; public int Extra { get; set; } }
    public class P51D { public string Text { get; set; } = ""; public P51D(string text) { Text = text; } }
    public sealed class P51MemberResolver : IMemberValueResolver<P51S, P51D, string, string>
    {
        public string Resolve(P51S s, P51D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember;
    }
    public class P51M : MappingModule
    {
        public P51M()
        {
            var resolverType = typeof(P51MemberResolver);
            DefineMap<P51S, P51D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source)
                .ForProperty(d => d.Text, o => o.MapSource(s => s.Other).MapWith(resolverType));
        }
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_UnresolvedResolverAliasConsumesSource()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P51S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class P51D { public string Text {get;set;} = """"; public P51D(string text) { Text = text; } }
public sealed class P51MemberResolver : IMemberValueResolver<P51S, P51D, string, string> {
    public string Resolve(P51S s, P51D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember; }
public class P51M : MappingModule { public P51M(){
  var resolverType = typeof(P51MemberResolver);
  DefineMap<P51S,P51D>().ValidateMembers(MemberList.Source)
    .ForProperty(d=>d.Text, o=>o.MapSource(s=>s.Other).MapWith(resolverType));
} }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P51M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Extra", "Text" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P52S { public string Text { get; set; } = ""; public string Other { get; set; } = ""; public int Extra { get; set; } }
    public class P52D { public string Text { get; set; } = ""; public P52D(string text) { Text = text; } }
    public sealed class P52MemberResolver : IMemberValueResolver<P52S, P52D, string, string>
    {
        public string Resolve(P52S s, P52D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember;
    }
    public class P52M : MappingModule
    {
        public P52M() => DefineMap<P52S, P52D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source)
            .ForProperty(d => d.Text, o => o.MapSource(s => s.Other).MapWith((typeof(P52MemberResolver))));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_ParenthesizedTypeOfResolverConsumesSource()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P52S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class P52D { public string Text {get;set;} = """"; public P52D(string text) { Text = text; } }
public sealed class P52MemberResolver : IMemberValueResolver<P52S, P52D, string, string> {
    public string Resolve(P52S s, P52D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember; }
public class P52M : MappingModule { public P52M(){ DefineMap<P52S,P52D>().ValidateMembers(MemberList.Source)
  .ForProperty(d=>d.Text, o=>o.MapSource(s=>s.Other).MapWith((typeof(P52MemberResolver)))); } }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P52M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Extra", "Text" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P53S { public string Text { get; set; } = ""; public string Other { get; set; } = ""; public int Extra { get; set; } }
    public class P53D { public string Text { get; set; } = ""; public P53D(string text) { Text = text; } }
    public sealed class P53MemberResolver : IMemberValueResolver<P53S, P53D, string, string>
    {
        public string Resolve(P53S s, P53D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember;
    }
    public static class P53Types { public static Type Get() => typeof(P53MemberResolver); }
    public class P53M : MappingModule
    {
        public P53M() => DefineMap<P53S, P53D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source)
            .ForProperty(d => d.Text, o => o.MapSource(s => s.Other).MapWith(P53Types.Get()));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_UnresolvedResolverExpressionConsumesSource()
    {
        const string code = @"using System; using AutoMapSharp; using AutoMapSharp.Configuration;
public class P53S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class P53D { public string Text {get;set;} = """"; public P53D(string text) { Text = text; } }
public sealed class P53MemberResolver : IMemberValueResolver<P53S, P53D, string, string> {
    public string Resolve(P53S s, P53D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember; }
public static class P53Types { public static Type Get() => typeof(P53MemberResolver); }
public class P53M : MappingModule { public P53M(){ DefineMap<P53S,P53D>().ValidateMembers(MemberList.Source)
  .ForProperty(d=>d.Text, o=>o.MapSource(s=>s.Other).MapWith(P53Types.Get())); } }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P53M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Extra", "Text" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P54S { public string Text { get; set; } = ""; public string Other { get; set; } = ""; public int Extra { get; set; } }
    public class P54D { public string Text { get; set; } = ""; public P54D(string text) { Text = text; } }
    public sealed class P54SourceOnlyResolver : IPropertyResolver<P54S, P54D, string>
    {
        public string Resolve(P54S s, P54D d, ResolutionContext c) => s.Text;
    }
    public class P54M : MappingModule
    {
        public P54M() => DefineMap<P54S, P54D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source)
            .ForProperty(d => d.Text, o => o.MapSource(s => s.Other).MapWith(typeof(P54SourceOnlyResolver)));
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_KnownPropertyOnlyResolverWithMapSourceCreditsNothing()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P54S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class P54D { public string Text {get;set;} = """"; public P54D(string text) { Text = text; } }
public sealed class P54SourceOnlyResolver : IPropertyResolver<P54S, P54D, string> {
    public string Resolve(P54S s, P54D d, ResolutionContext c) => s.Text; }
public class P54M : MappingModule { public P54M(){ DefineMap<P54S,P54D>().ValidateMembers(MemberList.Source)
  .ForProperty(d=>d.Text, o=>o.MapSource(s=>s.Other).MapWith(typeof(P54SourceOnlyResolver))); } }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P54M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Extra", "Other", "Text" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P61S { public string Text { get; set; } = ""; public string Other { get; set; } = ""; public int Extra { get; set; } }
    public class P61D { public string Text { get; set; } = ""; public P61D(string text) { Text = text; } }
    public class P61M : MappingModule
    {
        public P61M() => DefineMap<P61S, P61D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source)
            .ForProperty(d => d.Text, o => { _ = o.MapSource(s => s.Other); });
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_BlockLambdaDiscardAssignmentExtractsSource()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P61S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class P61D { public string Text {get;set;} = """"; public P61D(string text) { Text = text; } }
public class P61M : MappingModule { public P61M(){ DefineMap<P61S,P61D>().ValidateMembers(MemberList.Source)
  .ForProperty(d=>d.Text, o => { _ = o.MapSource(s=>s.Other); }); } }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P61M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Extra", "Text" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P62S { public string Text { get; set; } = ""; public string Other { get; set; } = ""; public int Extra { get; set; } }
    public class P62D { public string Text { get; set; } = ""; public P62D(string text) { Text = text; } }
    public class P62M : MappingModule
    {
        public P62M() => DefineMap<P62S, P62D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source)
            .ForProperty(d => d.Text, o =>
            {
                object? holder = null;
                holder = o.MapSource(s => s.Other);
                _ = holder;
            });
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_BlockLambdaPlainAssignmentExtractsSource()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P62S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class P62D { public string Text {get;set;} = """"; public P62D(string text) { Text = text; } }
public class P62M : MappingModule { public P62M(){ DefineMap<P62S,P62D>().ValidateMembers(MemberList.Source)
  .ForProperty(d=>d.Text, o => { object? holder = null; holder = o.MapSource(s=>s.Other); _ = holder; }); } }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P62M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Extra", "Text" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P63S { public string Text { get; set; } = ""; public string Other { get; set; } = ""; public int Extra { get; set; } }
    public class P63D { public string Text { get; set; } = ""; public P63D(string text) { Text = text; } }
    public class P63M : MappingModule
    {
        public P63M() => DefineMap<P63S, P63D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source)
            .ForProperty(d => d.Text, o =>
            {
                var configured = true ? o.MapSource(s => s.Other) : o;
                _ = configured;
            });
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_BlockLambdaConditionalLocalInitializerExtractsSource()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P63S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class P63D { public string Text {get;set;} = """"; public P63D(string text) { Text = text; } }
public class P63M : MappingModule { public P63M(){ DefineMap<P63S,P63D>().ValidateMembers(MemberList.Source)
  .ForProperty(d=>d.Text, o => { var configured = true ? o.MapSource(s=>s.Other) : o; _ = configured; }); } }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P63M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Extra", "Text" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P66S { public string Text { get; set; } = ""; public string Other { get; set; } = ""; public string A { get; set; } = ""; public int Extra { get; set; } }
    public class P66D { public string Text { get; set; } = ""; public P66D(string text) { Text = text; } }
    public class P66M : MappingModule
    {
        public P66M() => DefineMap<P66S, P66D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source)
            .ForProperty(d => d.Text, o =>
            {
                var configured = false ? o.MapSource(s => s.Other) : o.MapSource(s => s.A);
                _ = configured;
            });
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_BlockLambdaConditionalLocalInitializerSelectsBranch()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P66S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public string A {get;set;} = """"; public int Extra {get;set;} }
public class P66D { public string Text {get;set;} = """"; public P66D(string text) { Text = text; } }
public class P66M : MappingModule { public P66M(){ DefineMap<P66S,P66D>().ValidateMembers(MemberList.Source)
  .ForProperty(d=>d.Text, o => { var configured = false ? o.MapSource(s=>s.Other) : o.MapSource(s=>s.A); _ = configured; }); } }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P66M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Extra", "Other", "Text" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P64A { public string A { get; set; } = ""; }
    public class P64B { public string B { get; set; } = ""; }
    public class P64BD { public string FullName { get; set; } = ""; }
    public class P64DS { public string A { get; set; } = ""; public string B { get; set; } = ""; public string C { get; set; } = ""; public int Extra { get; set; } }
    public class P64DD { public string FullName { get; set; } = ""; public P64DD(string fullName) { FullName = fullName; } }
    public class P64M : MappingModule
    {
        public P64M()
        {
            DefineMap<P64A, P64BD>().ValidateMembers(AutoMapSharp.Configuration.MemberList.None)
                .ForProperty(d => d.FullName, o => o.MapSource(s => s.A));
            DefineMap<P64B, P64BD>().ValidateMembers(AutoMapSharp.Configuration.MemberList.None)
                .ForProperty(d => d.FullName, o => o.MapSource(s => s.B));
            DefineMap<P64DS, P64DD>().IncludeBase<P64A, P64BD>().IncludeBase<P64B, P64BD>().IncludeBase<P64A, P64BD>()
                .ValidateMembers(AutoMapSharp.Configuration.MemberList.Source);
        }
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_DuplicateIncludeBaseKeepsFirstOccurrenceOrder()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P64A { public string A {get;set;} = """"; }
public class P64B { public string B {get;set;} = """"; }
public class P64BD { public string FullName {get;set;} = """"; }
public class P64DS { public string A {get;set;} = """"; public string B {get;set;} = """"; public string C {get;set;} = """"; public int Extra {get;set;} }
public class P64DD { public string FullName {get;set;} = """"; public P64DD(string fullName) { FullName = fullName; } }
public class P64M : MappingModule { public P64M(){
  DefineMap<P64A,P64BD>().ValidateMembers(MemberList.None).ForProperty(d=>d.FullName, o=>o.MapSource(s=>s.A));
  DefineMap<P64B,P64BD>().ValidateMembers(MemberList.None).ForProperty(d=>d.FullName, o=>o.MapSource(s=>s.B));
  DefineMap<P64DS,P64DD>().IncludeBase<P64A,P64BD>().IncludeBase<P64B,P64BD>().IncludeBase<P64A,P64BD>().ValidateMembers(MemberList.Source);
} }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P64M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "A", "C", "Extra" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }

    public class P65S { public string Text { get; set; } = ""; public string Other { get; set; } = ""; public int Extra { get; set; } }
    public class P65D { public string Text { get; set; } = ""; public P65D(string text) { Text = text; } }
    public sealed class P65MemberResolver : IMemberValueResolver<P65S, P65D, string, string>
    {
        public string Resolve(P65S s, P65D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember;
    }
    public sealed class P65SourceOnlyResolver : IPropertyResolver<P65S, P65D, string>
    {
        public string Resolve(P65S s, P65D d, ResolutionContext c) => s.Text;
    }
    public class P65M : MappingModule
    {
        public P65M()
        {
            var resolverType = typeof(P65SourceOnlyResolver);
            resolverType = typeof(P65MemberResolver);
            DefineMap<P65S, P65D>().ValidateMembers(AutoMapSharp.Configuration.MemberList.Source)
                .ForProperty(d => d.Text, o => o.MapSource(s => s.Other).MapWith(resolverType));
        }
    }

    [Fact]
    [Trait("Issue", "72")]
    public async Task AMS004_ReassignedResolverAliasFallsBackToConservativeHandling()
    {
        const string code = @"using AutoMapSharp; using AutoMapSharp.Configuration;
public class P65S { public string Text {get;set;} = """"; public string Other {get;set;} = """"; public int Extra {get;set;} }
public class P65D { public string Text {get;set;} = """"; public P65D(string text) { Text = text; } }
public sealed class P65MemberResolver : IMemberValueResolver<P65S, P65D, string, string> {
    public string Resolve(P65S s, P65D d, string sourceMember, string destMember, ResolutionContext c) => sourceMember; }
public sealed class P65SourceOnlyResolver : IPropertyResolver<P65S, P65D, string> {
    public string Resolve(P65S s, P65D d, ResolutionContext c) => s.Text; }
public class P65M : MappingModule { public P65M(){
  var resolverType = typeof(P65SourceOnlyResolver);
  resolverType = typeof(P65MemberResolver);
  DefineMap<P65S,P65D>().ValidateMembers(MemberList.Source)
    .ForProperty(d=>d.Text, o=>o.MapSource(s=>s.Other).MapWith(resolverType));
} }";

        var analyzer = Ams004Members(await AnalyzeCompilingAsync(code));
        var runtime = new MapEngine(new P65M()).ValidateConfiguration().Errors.Single()
            .UnmappedSourceMembers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "Extra", "Text" }, analyzer);
        Assert.Equal(analyzer, runtime);
    }
}

public static class P23Extensions
{
    private static int GetMissing(this AnalyzerRegressionTests.P23S s) => 1;
}

public static class P24Extensions
{
    public static int GetMissing(this AnalyzerRegressionTests.P24S s) => 1;
}
