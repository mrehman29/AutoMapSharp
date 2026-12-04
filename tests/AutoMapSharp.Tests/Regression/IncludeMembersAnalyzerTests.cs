using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using AutoMapSharp.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace AutoMapSharp.Tests.Regression;

/// <summary>
/// AMS001 and AMS002 resolve destination members through IncludeMembers the same way the runtime does.
/// </summary>
public class IncludeMembersAnalyzerTests
{
    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string code)
    {
        var references = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(MappingModule).Assembly.Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.Runtime").Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.Linq.Expressions").Location)
        };

        var compilation = CSharpCompilation.Create("IncludeMembers", new[] { CSharpSyntaxTree.ParseText(code) }, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        return await compilation
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new MappingConfigurationAnalyzer()))
            .GetAnalyzerDiagnosticsAsync(CancellationToken.None);
    }

    private const string Types = @"
using AutoMapSharp;
public class Address { public string City { get; set; } = """"; }
public class Profile { public string Email { get; set; } = """"; public string Age { get; set; } = """"; public Address Address { get; set; } = new(); public System.DateTime Joined { get; set; } }
public class Account { public int Id { get; set; } public Profile Profile { get; set; } = new(); }
";

    [Fact]
    public async Task MembersSuppliedByIncludedChild_AreNotReported()
    {
        var code = Types + @"
public class AccountDto { public int Id { get; set; } public string Email { get; set; } = """"; public string AddressCity { get; set; } = """"; }
public class M : MappingModule { public M() { DefineMap<Account, AccountDto>().IncludeMembers(s => s.Profile); } }";

        var diagnostics = await AnalyzeAsync(code);

        Assert.DoesNotContain(diagnostics, d => d.Id == "AMS001");
    }

    [Fact]
    public async Task WithoutIncludeMembers_TheSameMembersAreReported()
    {
        var code = Types + @"
public class AccountDto { public int Id { get; set; } public string Email { get; set; } = """"; }
public class M : MappingModule { public M() { DefineMap<Account, AccountDto>(); } }";

        var diagnostics = await AnalyzeAsync(code);

        Assert.Contains(diagnostics, d => d.Id == "AMS001" && d.GetMessage().Contains("Email"));
    }

    [Fact]
    public async Task MembersNoIncludedChildSupplies_AreStillReported()
    {
        var code = Types + @"
public class AccountDto { public string Email { get; set; } = """"; public string Missing { get; set; } = """"; }
public class M : MappingModule { public M() { DefineMap<Account, AccountDto>().IncludeMembers(s => s.Profile); } }";

        var diagnostics = await AnalyzeAsync(code);

        Assert.Contains(diagnostics, d => d.Id == "AMS001" && d.GetMessage().Contains("Missing"));
        Assert.DoesNotContain(diagnostics, d => d.Id == "AMS001" && d.GetMessage().Contains("Email"));
    }

    private const string OrderTypes = @"
using AutoMapSharp;
public class First { public int Code { get; set; } }
public class Second { public System.DateTime Code { get; set; } }
public class Holder { public First First { get; set; } = new(); public Second Second { get; set; } = new(); }
public class HolderDto { public int Code { get; set; } }
";

    [Fact]
    public async Task ParenthesizedLambda_IsRead_AndKeepsItsPosition()
    {
        // First.Code (int) matches first at run time, so Second.Code (DateTime) must not be type-checked.
        var code = OrderTypes + @"
public class M : MappingModule { public M() { DefineMap<Holder, HolderDto>().IncludeMembers((s => s.First), s => s.Second); } }";

        var diagnostics = await AnalyzeAsync(code);

        Assert.DoesNotContain(diagnostics, d => d.Id is "AMS001" or "AMS002");
    }

    [Fact]
    public async Task UnreadableArgument_BeforeTheMatch_SuppressesTypeCheck()
    {
        var code = OrderTypes + @"
public class M : MappingModule
{
    public M()
    {
        System.Linq.Expressions.Expression<System.Func<Holder, object?>> first = s => s.First;
        DefineMap<Holder, HolderDto>().IncludeMembers(first, s => s.Second);
    }
}";

        var diagnostics = await AnalyzeAsync(code);

        Assert.DoesNotContain(diagnostics, d => d.Id is "AMS001" or "AMS002");
    }

    [Fact]
    public async Task KnownFirstMatch_IsStillTypeChecked()
    {
        var code = OrderTypes + @"
public class M : MappingModule { public M() { DefineMap<Holder, HolderDto>().IncludeMembers(s => s.Second, (s => s.First)); } }";

        var diagnostics = await AnalyzeAsync(code);

        Assert.Contains(diagnostics, d => d.Id == "AMS002" && d.GetMessage().Contains("Code"));
    }

    [Fact]
    public async Task IncompatibleIncludedMemberTypes_AreReported()
    {
        var code = Types + @"
public class AccountDto { public int Joined { get; set; } }
public class M : MappingModule { public M() { DefineMap<Account, AccountDto>().IncludeMembers(s => s.Profile); } }";

        var diagnostics = await AnalyzeAsync(code);

        Assert.Contains(diagnostics, d => d.Id == "AMS002" && d.GetMessage().Contains("Joined"));
    }
}
