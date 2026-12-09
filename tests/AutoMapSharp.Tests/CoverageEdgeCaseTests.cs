using System;
using System.Collections.Generic;
using System.Reflection;
using System.ComponentModel;
using AutoMapSharp.Conventions;
using AutoMapSharp.Conversions;
using AutoMapSharp.Configuration;
using Xunit;

namespace AutoMapSharp.Tests;

public sealed class CoverageEdgeCaseTests
{
    private enum Tier { Basic = 1, Gold = 2 }

    [Fact]
    public void TypeConversionEngine_CoversNullEnumsDatesAndFailures()
    {
        Assert.True(TypeConversionEngine.TryConvert(null, typeof(int?), out var nullable));
        Assert.Null(nullable);
        Assert.True(TypeConversionEngine.TryConvert(null, typeof(int), out var value));
        Assert.Equal(0, value);
        Assert.True(TypeConversionEngine.TryConvert("gold", typeof(Tier), out var parsed));
        Assert.Equal(Tier.Gold, parsed);
        Assert.False(TypeConversionEngine.TryConvert("unknown", typeof(Tier), out _));
        Assert.True(TypeConversionEngine.TryConvert(2, typeof(Tier), out var numericEnum));
        Assert.Equal(Tier.Gold, numericEnum);
        Assert.True(TypeConversionEngine.TryConvert(Tier.Basic, typeof(int), out var numeric));
        Assert.Equal(1, numeric);
        Assert.True(TypeConversionEngine.TryConvert(Tier.Gold, typeof(string), out var enumText));
        Assert.Equal("Gold", enumText);

        var id = Guid.NewGuid();
        Assert.True(TypeConversionEngine.TryConvert(id.ToString(), typeof(Guid), out var convertedId));
        Assert.Equal(id, convertedId);
        Assert.False(TypeConversionEngine.TryConvert("invalid", typeof(Guid), out _));
        var instant = new DateTime(2024, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        Assert.True(TypeConversionEngine.TryConvert(instant, typeof(DateTimeOffset), out var offset));
        Assert.True(TypeConversionEngine.TryConvert((DateTimeOffset)offset!, typeof(DateTime), out var dateTime));
        Assert.Equal(instant, dateTime);
        Assert.True(TypeConversionEngine.TryConvert(instant, typeof(DateOnly), out var dateOnly));
        Assert.Equal(new DateOnly(2024, 2, 3), dateOnly);
        Assert.True(TypeConversionEngine.TryConvert(instant, typeof(TimeOnly), out var timeOnly));
        Assert.Equal(new TimeOnly(4, 5, 6), timeOnly);
        Assert.True(TypeConversionEngine.TryConvert((DateOnly)dateOnly!, typeof(DateTime), out _));
        Assert.True(TypeConversionEngine.TryConvert((DateOnly)dateOnly!, typeof(string), out _));
        Assert.True(TypeConversionEngine.TryConvert((TimeOnly)timeOnly!, typeof(string), out _));
        Assert.True(TypeConversionEngine.TryConvert("12:13:14", typeof(TimeOnly), out _));
        Assert.True(TypeConversionEngine.TryConvert("2024-02-03", typeof(DateOnly), out _));
        Assert.False(TypeConversionEngine.TryConvert("not a time", typeof(TimeOnly), out _));
        Assert.False(TypeConversionEngine.TryConvert(new object(), typeof(Guid), out _));
        Assert.Throws<ArgumentNullException>(() => TypeConversionEngine.TryConvert("value", null!, out _));
        Assert.True(TypeConversionEngine.TryConvert(id, typeof(string), out var idText));
        Assert.Equal(id.ToString(), idText);
        Assert.True(TypeConversionEngine.TryConvert((DateTimeOffset)offset!, typeof(DateOnly), out _));
        Assert.True(TypeConversionEngine.TryConvert((DateTimeOffset)offset!, typeof(TimeOnly), out _));
        Assert.False(TypeConversionEngine.TryConvert(true, typeof(Tier), out _));
        Assert.True(TypeConversionEngine.TryConvert("converted", typeof(ConvertedValue), out var custom));
        Assert.Equal("converted", ((ConvertedValue)custom!).Value);
    }

    [Fact]
    public void NamingConventions_HandleEmptyAndMixedWordInputs()
    {
        var pascal = PascalCaseNamingConvention.Instance;
        var camel = CamelCaseNamingConvention.Instance;
        var snake = SnakeCaseNamingConvention.Instance;

        Assert.Empty(pascal.SplitWords(string.Empty));
        Assert.Equal("CustomerAddressCity", pascal.Format(new[] { "customer", "ADDRESS", "", "city" }));
        Assert.Equal("customer", camel.Format(new[] { "CUSTOMER" }));
        Assert.Equal(string.Empty, camel.Format(new[] { "", null! }));
        Assert.Equal(new[] { "Customer", "Address", "City" }, camel.SplitWords("CustomerAddressCity"));
        Assert.Equal(new[] { "customer", "address", "city" }, snake.SplitWords("customer_address_city"));
        Assert.Equal("customer_address_city", snake.Format(new[] { "Customer", "ADDRESS", "", "City" }));
        Assert.Empty(snake.SplitWords(string.Empty));
    }

    [Fact]
    public void ValueTransformers_ApplyInRegistrationOrderAndHandleMissingTypes()
    {
        var transformers = new ValueTransformerCollection();
        Assert.Empty(transformers.GetTransformers(typeof(string)));
        Assert.Empty(transformers.GetTransformers(null!));
        Assert.Null(transformers.Apply(null!, null));
        Assert.Equal("unchanged", transformers.Apply(typeof(string), "unchanged"));
        transformers.Add<string>(value => value.Trim());
        transformers.Add<string>(value => value.ToUpperInvariant());
        Assert.Equal("VALUE", transformers.Apply(typeof(string), " value "));
        Assert.Equal(2, transformers.GetTransformers(typeof(string)).Count);
        Assert.Throws<ArgumentNullException>(() => transformers.Add<string>(null!));
    }

    [Fact]
    public void InlineConfiguration_ValidatesAndBuildsPlans()
    {
        Assert.Throws<ArgumentNullException>(() => new MappingConfiguration(null!));
        var configuration = new MappingConfiguration(builder =>
        {
            builder.SourceNamingConvention = SnakeCaseNamingConvention.Instance;
            builder.DestinationNamingConvention = PascalCaseNamingConvention.Instance;
            builder.DefineMap<SnakeSource, PascalDestination>();
            builder.ForAllMaps((_, _) => { });
            builder.ForAllPropertyMaps(_ => false, (_, _) => { });
        });

        Assert.Single(configuration.Modules);
        configuration.CompileMappings();
        Assert.NotNull(configuration.BuildExecutionPlan(typeof(SnakeSource), typeof(PascalDestination)));
        Assert.True(configuration.ValidateConfiguration().IsValid);
        configuration.AssertConfigurationIsValid();
        var result = configuration.CreateEngine().Map<SnakeSource, PascalDestination>(new SnakeSource { customer_name = "Ada" });
        Assert.Equal("Ada", result.CustomerName);
    }

    [Fact]
    public void InlineConfiguration_AddsModulesAndRejectsNullOptions()
    {
        Assert.Throws<ArgumentNullException>(() => new MappingConfiguration(builder => builder.AddModule((MappingModule)null!)));
        Assert.Throws<ArgumentNullException>(() => new MappingConfiguration(builder => builder.AddModules(null!)));
        Assert.Throws<ArgumentNullException>(() => new MappingConfiguration(builder => builder.AddAttributeMaps(null!)));
        Assert.Throws<ArgumentNullException>(() => new MappingConfiguration(builder => builder.ForAllMaps(null!)));
        Assert.Throws<ArgumentNullException>(() => new MappingConfiguration(builder => builder.ForAllPropertyMaps(null!, (_, _) => { })));
        Assert.Throws<ArgumentNullException>(() => new MappingConfiguration(builder => builder.ForAllPropertyMaps(_ => true, null!)));
        Assert.Throws<ArgumentNullException>(() => new MappingConfiguration(builder => builder.SourceNamingConvention = null!));
        Assert.Throws<ArgumentNullException>(() => new MappingConfiguration(builder => builder.DestinationNamingConvention = null!));

        var configuration = new MappingConfiguration(builder =>
        {
            builder.AddModule<TestModule>();
            builder.AddModule(new TestModule());
            builder.AddModules(typeof(MappingConfiguration).Assembly);
            builder.AddAttributeMaps(Assembly.GetExecutingAssembly());
            builder.AllowNullCollections = true;
            builder.RecognizePrefixes("src").RecognizeSuffixes("Value");
            _ = builder.SourceNamingConvention;
            _ = builder.DestinationNamingConvention;
            _ = builder.AllowNullCollections;
        });
        Assert.True(configuration.Modules.Count >= 3);

        var module = new TestModule();
        module.Define(typeof(SnakeSource), typeof(PascalDestination));
        Assert.Throws<AutoMapSharp.Exceptions.AutoMapSharpConfigurationException>(() => module.Define(typeof(SnakeSource), typeof(PascalDestination)));
        Assert.Throws<AutoMapSharp.Exceptions.AutoMapSharpConfigurationException>(() => module.Define(typeof(List<>), typeof(PascalDestination)));
        Assert.Throws<ArgumentNullException>(() => module.Define(null!, typeof(PascalDestination)));
        Assert.Throws<ArgumentNullException>(() => module.Define(typeof(SnakeSource), null!));
    }

    public sealed class TestModule : MappingModule
    {
        public IMappingDefinition Define(Type source, Type destination) => DefineMap(source, destination);
    }

    [TypeConverter(typeof(ConvertedValueConverter))]
    public sealed class ConvertedValue
    {
        public ConvertedValue(string value) => Value = value;
        public string Value { get; }
    }

    public sealed class ConvertedValueConverter : TypeConverter
    {
        public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) => sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);
        public override object? ConvertFrom(ITypeDescriptorContext? context, System.Globalization.CultureInfo? culture, object value) => value is string text ? new ConvertedValue(text) : base.ConvertFrom(context, culture, value);
    }

    public sealed class SnakeSource { public string customer_name { get; set; } = string.Empty; }
    public sealed class PascalDestination { public string CustomerName { get; set; } = string.Empty; }

    [Fact]
    public void NamingConventions_HandleAcronymsAndSeparators()
    {
        Assert.Equal(new[] { "URL", "Value" }, PascalCaseNamingConvention.Instance.SplitWords("URLValue"));
        Assert.Equal(new[] { "my", "value" }, SnakeCaseNamingConvention.Instance.SplitWords("my__value_"));
        Assert.Equal("x", CamelCaseNamingConvention.Instance.Format(new[] { "X" }));
        Assert.Equal("urlvalue", CamelCaseNamingConvention.Instance.Format(new[] { "URLValue" }));
    }
}
