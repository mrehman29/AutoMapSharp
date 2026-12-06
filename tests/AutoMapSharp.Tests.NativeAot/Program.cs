using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AutoMapSharp;
using AutoMapSharp.Generated;

namespace AutoMapSharp.Tests.NativeAot;

public enum SourceTier { Gold, Silver }
public enum TargetTier { Silver, Gold }

public class NativeAddress { public string City { get; set; } = ""; }
public class NativeLine { public string Sku { get; set; } = ""; public int Quantity { get; set; } }
public abstract class NativeAnimal { public string Name { get; set; } = ""; public string InternalCode { get; set; } = ""; }
public class NativeDog : NativeAnimal { public int Bark { get; set; } }
public class NativePuppy : NativeDog { public int Age { get; set; } }
public abstract class NativeAnimalDto { public string Name { get; set; } = ""; public string Tag { get; set; } = ""; public string InternalCode { get; set; } = ""; }
public class NativeDogDto : NativeAnimalDto { public int Bark { get; set; } }
public class NativePuppyDto : NativeDogDto { public int Age { get; set; } }
public class NativeZoo { public List<NativeAnimal> Animals { get; set; } = new(); public Dictionary<string, NativeAnimal> Residents { get; set; } = new(); }
public class NativeZooDto { public List<NativeAnimalDto> Animals { get; set; } = new(); public IReadOnlyDictionary<string, NativeAnimalDto> Residents { get; set; } = new Dictionary<string, NativeAnimalDto>(); }

public class NativeUser
{
    public int Id { get; set; } = 42;
    public string Name { get; set; } = "Grace Hopper";
    public string Secret { get; set; } = "SuperSecret";
    public int? Rating { get; set; }
    public SourceTier Tier { get; set; }
    public NativeAddress? Address { get; set; }
    public List<NativeLine> Lines { get; set; } = new();
    public Dictionary<string, int> Counts { get; set; } = new();
    public Dictionary<string, int>? NullCounts { get; set; }
    public Dictionary<string, int> SharedCounts { get; set; } = new();
    public Dictionary<SourceTier, NativeLine> TierLines { get; set; } = new();
}

public class NativeAddressDto { public string City { get; set; } = ""; }
public class NativeLineDto { public string Sku { get; set; } = ""; public int Quantity { get; set; } }

public class NativeUserDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Secret { get; set; } = "";
    public int? Rating { get; set; }
    public TargetTier Tier { get; set; }
    public string? AddressCity { get; set; }
    public NativeAddressDto? Address { get; set; }
    public List<NativeLineDto> Lines { get; set; } = new();
    public Dictionary<int, string> Counts { get; set; } = new();
    public Dictionary<int, string> NullCounts { get; set; } = new();
    public IDictionary<string, int> SharedCounts { get; set; } = new Dictionary<string, int>();
    public IDictionary<string, NativeLineDto> TierLines { get; set; } = new Dictionary<string, NativeLineDto>();
}

public class NativeModule : MappingModule
{
    public NativeModule()
    {
        DefineMap<NativeAddress, NativeAddressDto>();
        DefineMap<NativeLine, NativeLineDto>();
        DefineMap<NativeAnimal, NativeAnimalDto>().Include<NativeDog, NativeDogDto>().Include<NativePuppy, NativePuppyDto>().IncludeAllDerived()
            .ForProperty(d => d.Tag, o => o.UseValue("animal"))
            .ForProperty(d => d.InternalCode, o => o.Skip());
        DefineMap<NativeDog, NativeDogDto>().Include<NativePuppy, NativePuppyDto>().IncludeBase<NativeAnimal, NativeAnimalDto>();
        DefineMap<NativePuppy, NativePuppyDto>().IncludeBase<NativeDog, NativeDogDto>();
        DefineMap<NativeZoo, NativeZooDto>();
        DefineMap<NativeUser, NativeUserDto>()
            .ForProperty(d => d.Secret, opt => opt.Skip());
    }
}

/// <summary>
/// Runs as a Native AOT binary in CI. Every map here is emitted by the source generator, and the test fails if any
/// of them falls back to the engine's expression trees, which Native AOT cannot compile.
/// </summary>
public static class Program
{
    public static int Main()
    {
        Console.WriteLine($"[Native AOT Test] Dynamic code supported: {RuntimeFeature.IsDynamicCodeSupported}");
        var engine = new MapEngine(new NativeModule());

        foreach (var (source, destination) in new[]
                 {
                     (typeof(NativeUser), typeof(NativeUserDto)),
                     (typeof(NativeAddress), typeof(NativeAddressDto)),
                     (typeof(NativeLine), typeof(NativeLineDto))
                     ,(typeof(NativeAnimal), typeof(NativeAnimalDto))
                     ,(typeof(NativeDog), typeof(NativeDogDto))
                     ,(typeof(NativePuppy), typeof(NativePuppyDto))
                     ,(typeof(NativeZoo), typeof(NativeZooDto))
                 })
        {
            var info = engine.GetPlanInfo(source, destination);
            Console.WriteLine($"[Native AOT Test] {source.Name} -> {destination.Name}: {info}");
            if (info.Kind != MapPlanKind.Generated)
            {
                Console.Error.WriteLine($"[FAIL] {source.Name} -> {destination.Name} is not generated: {info.Reason}");
                return 1;
            }
        }

        var user = new NativeUser
        {
            Id = 101,
            Name = "Margaret Hamilton",
            Secret = "TopSecret",
            Rating = 5,
            Tier = SourceTier.Gold,
            Address = new NativeAddress { City = "Cambridge" },
            Lines = { new NativeLine { Sku = "APOLLO-11", Quantity = 1 }, new NativeLine { Sku = "LM-5", Quantity = 2 } },
            Counts = { ["1"] = 9 }
            ,SharedCounts = { ["same"] = 12 }
            ,TierLines = { [SourceTier.Silver] = new NativeLine { Sku = "nested-dict", Quantity = 3 } }
        };

        var dto = engine.Map<NativeUser, NativeUserDto>(user);

        var failures = new List<string>();
        if (dto.Id != 101 || dto.Name != "Margaret Hamilton") failures.Add($"members: Id={dto.Id}, Name={dto.Name}");
        if (dto.Secret != "") failures.Add($"Skip: Secret={dto.Secret}");
        if (dto.Rating != 5) failures.Add($"nullable: Rating={dto.Rating}");
        if (dto.Tier != TargetTier.Gold) failures.Add($"enum by name: Tier={dto.Tier}");
        if (dto.AddressCity != "Cambridge") failures.Add($"flattening: AddressCity={dto.AddressCity}");
        if (dto.Address?.City != "Cambridge") failures.Add($"nested object: Address.City={dto.Address?.City}");
        if (dto.Lines.Count != 2 || dto.Lines[1].Sku != "LM-5" || dto.Lines[1].Quantity != 2) failures.Add($"nested list: Count={dto.Lines.Count}");
        if (dto.Counts.Count != 1 || dto.Counts[1] != "9") failures.Add("typed dictionary key/value conversions");
        if (dto.TierLines.Count != 1 || dto.TierLines["Silver"].Sku != "nested-dict") failures.Add("enum dictionary key and nested value conversions");
        if (dto.NullCounts.Count != 0) failures.Add("null dictionary defaults to empty");

        var sharedExisting = new NativeUserDto { SharedCounts = user.SharedCounts };
        engine.Map<NativeUser, NativeUserDto>(user, sharedExisting);
        if (!ReferenceEquals(sharedExisting.SharedCounts, user.SharedCounts) || sharedExisting.SharedCounts.Count != 1 || sharedExisting.SharedCounts["same"] != 12)
            failures.Add("in-place dictionary refill with aliased source and destination");

        var zoo = engine.Map<NativeZoo, NativeZooDto>(new NativeZoo
        {
            Animals = { new NativePuppy { Name = "Milo", InternalCode = "hidden", Bark = 2, Age = 1 } },
            Residents = { ["Milo"] = new NativePuppy { Name = "Milo", Bark = 2, Age = 1 } }
        });
        if (zoo.Animals.Count != 1 || zoo.Animals[0] is not NativePuppyDto puppy || puppy.Tag != "animal" || puppy.InternalCode != "" || puppy.Age != 1)
            failures.Add("polymorphic list dispatch and inherited rules");
        if (zoo.Residents["Milo"] is not NativePuppyDto resident || resident.Age != 1)
            failures.Add("polymorphic dictionary value dispatch");

        var nullUser = engine.Map<NativeUser, NativeUserDto>(new NativeUser { Address = null, Rating = null });
        if (nullUser.AddressCity != null || nullUser.Address != null || nullUser.Rating != null) failures.Add("null handling");

        foreach (var failure in failures)
        {
            Console.Error.WriteLine("[FAIL] " + failure);
        }

        if (failures.Count > 0)
        {
            return 2;
        }

        Console.WriteLine("[Native AOT Test] All generated maps ran correctly.");
        return 0;
    }
}
