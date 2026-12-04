using System;
using AutoMapSharp;
using Xunit;

namespace AutoMapSharp.IntegrationTests.NugetConsumer;

public class ShippingDetails
{
    public string Carrier { get; set; } = string.Empty;
    public AddressInfo? Address { get; set; }
}

public class Shipment
{
    public int Id { get; set; }
    public ShippingDetails? Details { get; set; }
}

public class ShipmentDto
{
    public int Id { get; set; }
    public string? Carrier { get; set; }
    public string? AddressCity { get; set; }
}

public class ShipmentMappingModule : MappingModule
{
    public ShipmentMappingModule()
    {
        // The packed analyzer must not report Carrier or AddressCity as unmapped (AMS001).
        DefineMap<Shipment, ShipmentDto>().IncludeMembers(s => s.Details);
    }
}

public class IncludeMembersConsumerTests
{
    private static bool GeneratedEnabled =>
        !string.Equals(Environment.GetEnvironmentVariable("AUTOMAPSHARP_DISABLE_GENERATED"), "1", StringComparison.Ordinal);

    [Fact]
    public void NugetPackage_IncludeMembers_InlinesChildMembers()
    {
        var engine = new MapEngine(new ShipmentMappingModule());
        engine.AssertConfigurationIsValid();

        var dto = engine.Map<Shipment, ShipmentDto>(new Shipment
        {
            Id = 5,
            Details = new ShippingDetails { Carrier = "Posten", Address = new AddressInfo { City = "Bergen" } }
        });
        var empty = engine.Map<Shipment, ShipmentDto>(new Shipment { Id = 6 });

        Assert.Equal(GeneratedEnabled, engine.GetPlanInfo(typeof(Shipment), typeof(ShipmentDto)).Kind == AutoMapSharp.Generated.MapPlanKind.Generated);
        Assert.Equal(5, dto.Id);
        Assert.Equal("Posten", dto.Carrier);
        Assert.Equal("Bergen", dto.AddressCity);
        Assert.Equal(6, empty.Id);
        Assert.Null(empty.Carrier);
        Assert.Null(empty.AddressCity);
    }
}
