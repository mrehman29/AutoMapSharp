using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AutoMapSharp;
using AutoMapSharp.Collections;
using AutoMapSharp.Extensions.DependencyInjection;
using AutoMapSharp.Generated;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AutoMapSharp.NetFx.Tests;

public class NetFxConsumerTests
{
    public enum CustomerTier
    {
        Standard = 0,
        Gold = 1,
        Platinum = 2
    }

    public class AddressInfo
    {
        public string Street { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
    }

    public class Customer
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public AddressInfo? Address { get; set; }
        public CustomerTier Tier { get; set; }
        public Guid CustomerGuid { get; set; }
    }

    public class CustomerDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? AddressCity { get; set; }
        public string? Tier { get; set; }
        public string? CustomerGuid { get; set; }
    }

    public class OrderItem
    {
        public int Id { get; set; }
        public string Sku { get; set; } = string.Empty;
        public decimal UnitPrice { get; set; }
    }

    public class OrderItemDto
    {
        public int Id { get; set; }
        public string Sku { get; set; } = string.Empty;
        public decimal UnitPrice { get; set; }
    }

    public class Order
    {
        public int OrderId { get; set; }
        public List<OrderItem> Items { get; set; } = new List<OrderItem>();
    }

    public class OrderDto
    {
        public int OrderId { get; set; }
        public List<OrderItemDto> Items { get; set; } = new List<OrderItemDto>();
    }

    public class InvoiceSource
    {
        public int Number { get; set; }
        public decimal Subtotal { get; set; }
    }

    public class InvoiceDto
    {
        public int Number { get; set; }
        public Guid ScopeToken { get; set; }
        public decimal TotalWithTax { get; set; }
    }

    public interface IScopedTaxContext
    {
        Guid ScopeId { get; }
        decimal TaxRate { get; }
    }

    public sealed class ScopedTaxContext : IScopedTaxContext
    {
        public Guid ScopeId { get; } = Guid.NewGuid();
        public decimal TaxRate => 0.15m;
    }

    public sealed class ScopedScopeIdResolver : IPropertyResolver<InvoiceSource, InvoiceDto, Guid>
    {
        private readonly IScopedTaxContext _taxContext;

        public ScopedScopeIdResolver(IScopedTaxContext taxContext)
        {
            _taxContext = taxContext;
        }

        public Guid Resolve(InvoiceSource source, InvoiceDto destination, ResolutionContext context)
            => _taxContext.ScopeId;
    }

    public sealed class ScopedTotalResolver : IPropertyResolver<InvoiceSource, InvoiceDto, decimal>
    {
        private readonly IScopedTaxContext _taxContext;

        public ScopedTotalResolver(IScopedTaxContext taxContext)
        {
            _taxContext = taxContext;
        }

        public decimal Resolve(InvoiceSource source, InvoiceDto destination, ResolutionContext context)
            => source.Subtotal * (1m + _taxContext.TaxRate);
    }

    public class NetFxMappingModule : MappingModule
    {
        public NetFxMappingModule()
        {
            DefineMap<Customer, CustomerDto>().ReverseMap();
            DefineMap<OrderItem, OrderItemDto>();
            DefineMap<OrderItemDto, OrderItem>().EqualityComparison((dto, item) => dto.Id == item.Id);
            DefineMap<OrderDto, Order>();
            DefineMap<InvoiceSource, InvoiceDto>()
                .ForProperty(d => d.ScopeToken, o => o.MapWith<ScopedScopeIdResolver>())
                .ForProperty(d => d.TotalWithTax, o => o.MapWith<ScopedTotalResolver>());
        }
    }

    [Fact]
    public void NetFx_CoreMapping_WorksInGeneratedAndCompiledModes()
    {
        var isGeneratedDisabled = string.Equals(
            Environment.GetEnvironmentVariable("AUTOMAPSHARP_DISABLE_GENERATED"),
            "1",
            StringComparison.Ordinal);

        var engine = new MapEngine(new NetFxMappingModule());
        var plan = engine.GetPlanInfo(typeof(Customer), typeof(CustomerDto));

        if (isGeneratedDisabled)
        {
            Assert.Equal(MapPlanKind.Compiled, plan.Kind);
        }
        else
        {
            Assert.Equal(MapPlanKind.Generated, plan.Kind);
        }

        var customerId = Guid.NewGuid();
        var customer = new Customer
        {
            Id = 42,
            Name = "Ada Lovelace",
            Address = new AddressInfo { Street = "101 Analytical Way", City = "London" },
            Tier = CustomerTier.Platinum,
            CustomerGuid = customerId
        };

        var dto = engine.Map<Customer, CustomerDto>(customer);
        Assert.NotNull(dto);
        Assert.Equal(42, dto.Id);
        Assert.Equal("Ada Lovelace", dto.Name);
        Assert.Equal("London", dto.AddressCity);
        Assert.Equal("Platinum", dto.Tier);
        Assert.Equal(customerId.ToString(), dto.CustomerGuid);

        var roundTripped = engine.Map<CustomerDto, Customer>(dto);
        Assert.NotNull(roundTripped);
        Assert.Equal(42, roundTripped.Id);
        Assert.Equal("Ada Lovelace", roundTripped.Name);
        Assert.Equal(CustomerTier.Platinum, roundTripped.Tier);
        Assert.Equal(customerId, roundTripped.CustomerGuid);
    }

    [Fact]
    public void NetFx_Collections_EqualityComparison_MergesInPlace()
    {
        var engine = new MapEngine(new NetFxMappingModule());

        var keptItem = new OrderItem { Id = 10, Sku = "KEPT-OLD", UnitPrice = 5.0m };
        var removedItem = new OrderItem { Id = 20, Sku = "REMOVED", UnitPrice = 10.0m };
        var existingOrder = new Order
        {
            OrderId = 1,
            Items = new List<OrderItem> { keptItem, removedItem }
        };

        var incomingOrderDto = new OrderDto
        {
            OrderId = 1,
            Items = new List<OrderItemDto>
            {
                new OrderItemDto { Id = 10, Sku = "KEPT-UPDATED", UnitPrice = 7.5m },
                new OrderItemDto { Id = 30, Sku = "ADDED-NEW", UnitPrice = 15.0m }
            }
        };

        engine.Map(incomingOrderDto, existingOrder);

        Assert.Equal(2, existingOrder.Items.Count);
        Assert.Same(keptItem, existingOrder.Items[0]);
        Assert.Equal("KEPT-UPDATED", keptItem.Sku);
        Assert.Equal(7.5m, keptItem.UnitPrice);

        Assert.Equal(new[] { 10, 30 }, existingOrder.Items.Select(i => i.Id).ToArray());
        Assert.Equal("ADDED-NEW", existingOrder.Items[1].Sku);
    }

    [Fact]
    public void NetFx_DependencyInjection_ResolvesAndMapsWithScopedResolver()
    {
        var services = new ServiceCollection();
        services.AddScoped<IScopedTaxContext, ScopedTaxContext>();
        services.AddAutoMapSharp(typeof(NetFxMappingModule));

        using var provider = services.BuildServiceProvider(validateScopes: true);

        Guid firstScopeToken;
        using (var scope1 = provider.CreateScope())
        {
            var expectedContext = scope1.ServiceProvider.GetRequiredService<IScopedTaxContext>();
            var engine = scope1.ServiceProvider.GetRequiredService<IMapEngine>();
            var dto = engine.Map<InvoiceSource, InvoiceDto>(new InvoiceSource { Number = 1001, Subtotal = 200m });

            Assert.Equal(1001, dto.Number);
            Assert.Equal(230m, dto.TotalWithTax);
            Assert.Equal(expectedContext.ScopeId, dto.ScopeToken);
            firstScopeToken = dto.ScopeToken;
        }

        using (var scope2 = provider.CreateScope())
        {
            var engine = scope2.ServiceProvider.GetRequiredService<IMapEngine>();
            var dto = engine.Map<InvoiceSource, InvoiceDto>(new InvoiceSource { Number = 1002, Subtotal = 100m });

            Assert.Equal(1002, dto.Number);
            Assert.Equal(115m, dto.TotalWithTax);
            Assert.NotEqual(firstScopeToken, dto.ScopeToken);
        }
    }

    [Fact]
    public void NetFx_RuntimeEnvironment_IsNetFramework48OrLater()
    {
        Assert.StartsWith(".NET Framework 4.8", RuntimeInformation.FrameworkDescription, StringComparison.Ordinal);
    }

    [Fact]
    public void NetFx_LoadedAssemblies_AreNetStandard20Compatible()
    {
        var assemblies = new[]
        {
            typeof(MapEngine).Assembly,
            typeof(CollectionMappingExtensions).Assembly,
            typeof(AutoMapSharpServiceCollectionExtensions).Assembly
        };

        foreach (var assembly in assemblies)
        {
            var targetFramework = assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName;
            Assert.Equal(".NETStandard,Version=v2.0", targetFramework);
        }
    }
}
