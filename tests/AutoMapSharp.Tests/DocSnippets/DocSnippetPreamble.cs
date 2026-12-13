using System;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AutoMapSharp.Tests.DocSnippets;

public static class DocSnippetPreamble
{
    public const string Source = """
        global using System;
        global using System.Collections.Generic;
        global using System.Dynamic;
        global using System.Globalization;
        global using System.Linq;
        global using System.Linq.Expressions;
        global using System.Reflection;
        global using System.Text.Json;
        global using System.Threading;
        global using System.Threading.Tasks;
        global using AutoMapSharp;
        global using AutoMapSharp.Collections;
        global using AutoMapSharp.Configuration;
        global using AutoMapSharp.Conventions;
        global using AutoMapSharp.Extensions.DependencyInjection;
        global using AutoMapSharp.Generated;
        global using Microsoft.AspNetCore.Builder;
        global using Microsoft.EntityFrameworkCore;
        global using Microsoft.Extensions.DependencyInjection;
        global using Xunit;
        global using AutoMapSharp.DocSnippets.Stubs;
        global using static AutoMapSharp.DocSnippets.Stubs.SnippetHelpers;

        namespace Microsoft.EntityFrameworkCore
        {
            public interface IIncludableQueryable<out TEntity, out TProperty> : IQueryable<TEntity>
            {
            }

            public static class EntityFrameworkQueryableExtensions
            {
                public static Task<List<TSource>> ToListAsync<TSource>(
                    this IQueryable<TSource> source,
                    CancellationToken cancellationToken = default) =>
                    Task.FromResult(source.ToList());

                public static IIncludableQueryable<TEntity, TProperty> Include<TEntity, TProperty>(
                    this IQueryable<TEntity> source,
                    Expression<Func<TEntity, TProperty>> navigationPropertyPath) =>
                    new IncludableQueryable<TEntity, TProperty>(source);

                public static IIncludableQueryable<TEntity, TProperty> ThenInclude<TEntity, TPreviousProperty, TProperty>(
                    this IIncludableQueryable<TEntity, TPreviousProperty> source,
                    Expression<Func<TPreviousProperty, TProperty>> navigationPropertyPath) =>
                    new IncludableQueryable<TEntity, TProperty>(source);

                public static IIncludableQueryable<TEntity, TProperty> ThenInclude<TEntity, TPreviousProperty, TProperty>(
                    this IIncludableQueryable<TEntity, IEnumerable<TPreviousProperty>> source,
                    Expression<Func<TPreviousProperty, TProperty>> navigationPropertyPath) =>
                    new IncludableQueryable<TEntity, TProperty>(source);

                private sealed class IncludableQueryable<TEntity, TProperty> : IIncludableQueryable<TEntity, TProperty>
                {
                    private readonly IQueryable<TEntity> _inner;

                    public IncludableQueryable(IQueryable<TEntity> inner) => _inner = inner;

                    public Type ElementType => _inner.ElementType;
                    public Expression Expression => _inner.Expression;
                    public IQueryProvider Provider => _inner.Provider;
                    public IEnumerator<TEntity> GetEnumerator() => _inner.GetEnumerator();
                    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _inner.GetEnumerator();
                }
            }
        }

        namespace Microsoft.AspNetCore.Builder
        {
            public sealed class WebApplicationBuilder
            {
                public IServiceCollection Services { get; } = new ServiceCollection();
            }

            public static class WebApplication
            {
                public static WebApplicationBuilder CreateBuilder(string[] args) => new();
            }
        }

        namespace AutoMapSharp.DocSnippets.Stubs
        {
            public static class SnippetHelpers
            {
                public static string ComputeSecurityHash(object? value) => string.Empty;
                public static string GenerateToken(object? source) => string.Empty;
                public static object GetSource() => new Customer();
            }

            public class Order
            {
                public int Id { get; set; }
                public string OrderNumber { get; set; } = string.Empty;
                public decimal TotalAmount { get; set; }
                public Customer? Customer { get; set; }
                public List<OrderItem>? Items { get; set; } = new();
                public List<OrderItem> Lines { get; set; } = new();
                public List<OrderItem> LineItems { get; set; } = new();
                public string? InternalNotes { get; set; }
                public DateTime MappedAt { get; set; }
            }

            public class OrderEntity
            {
                public int Id { get; set; }
                public string CustomerName { get; set; } = string.Empty;
                public string? InternalAuditNotes { get; set; }
            }

            public class OrderSource
            {
                public string ShippingState { get; set; } = string.Empty;
                public decimal Subtotal { get; set; }
            }

            public class OrderForm
            {
                public string CustomerName { get; set; } = string.Empty;
                public string CustomerEmail { get; set; } = string.Empty;
                public bool HasAddress { get; set; }
                public string City { get; set; } = string.Empty;
            }

            public class OrderDto
            {
                public OrderDto() { }
                public OrderDto(string currency) { }

                public int Id { get; set; }
                public string OrderNumber { get; set; } = string.Empty;
                public string CustomerName { get; set; } = string.Empty;
                public string CustomerDisplayName { get; set; } = string.Empty;
                public string? InternalAuditNotes { get; set; }
                public string? InternalNotes { get; set; }
                public string? StatusBadge { get; set; }
                public decimal Discount { get; set; }
                public string? Description { get; set; }
                public decimal CalculatedTax { get; set; }
                public decimal Tax { get; set; }
                public decimal Total { get; set; }
                public string? AuditTrail { get; set; }
                public DateTime ProcessedAtUtc { get; set; }
                public string? Checksum { get; set; }
                public DateTime MappedAt { get; set; }
                public string? Audit { get; set; }
                public List<OrderItemDto> Items { get; set; } = new();
                public CustomerDto? Customer { get; set; }
            }

            public class OrderSummaryDto
            {
                public int Id { get; set; }
                public string? CustomerName { get; set; }
                public string? CustomerAddressCity { get; set; }
                public List<string>? AuditLogs { get; set; }
                public List<OrderItemDto>? OrderItems { get; set; }
                public List<OrderItemDto>? Items { get; set; }
            }

            public class OrderSummary
            {
                public int Id { get; set; }
            }

            public class OrderUpdateDto
            {
                public List<LineItemDto> LineItems { get; set; } = new();
            }

            public class BulkOrderSummaryDto
            {
                public int BulkLineCount { get; set; }
            }

            public class OrderProjectionDto
            {
                public int Id { get; set; }
            }

            public class OrderItem
            {
                public int Id { get; set; }
                public string ProductName { get; set; } = string.Empty;
                public decimal Price { get; set; }
                public int Qty { get; set; }
                public int Quantity { get; set; }
                public string Sku { get; set; } = string.Empty;
            }

            public class OrderItemDto
            {
                public int Id { get; set; }
                public string ProductName { get; set; } = string.Empty;
                public decimal LineTotal { get; set; }
                public decimal Price { get; set; }
                public int Qty { get; set; }
            }

            public class LineItemDto
            {
                public string Sku { get; set; } = string.Empty;
                public int Quantity { get; set; }
            }

            public class Customer
            {
                public string Name { get; set; } = string.Empty;
                public string FullName { get; set; } = string.Empty;
                public string FirstName { get; set; } = string.Empty;
                public string LastName { get; set; } = string.Empty;
                public string Email { get; set; } = string.Empty;
                public decimal TotalSpend { get; set; }
                public bool IsActive { get; set; }
                public Address? Address { get; set; }
                public string? InternalNotes { get; set; }
            }

            public class CustomerDto
            {
                public string FullName { get; set; } = string.Empty;
                public string? InternalNotes { get; set; }
                public AddressDto? Address { get; set; }
            }

            public class UpdateCustomerDto
            {
                public string Name { get; set; } = string.Empty;
            }

            public class CustomerViewModel
            {
                public string? DiscountTier { get; set; }
                public int LoyaltyPoints { get; set; }
                public bool CanEarnPoints { get; set; }
                public string? MiddleName { get; set; }
                public string? Bio { get; set; }
            }

            public class Address
            {
                public string City { get; set; } = string.Empty;
                public string Country { get; set; } = string.Empty;
            }

            public class AddressDto
            {
                public string City { get; set; } = string.Empty;
                public string Country { get; set; } = string.Empty;
            }

            public class AddressEntity
            {
                public string City { get; set; } = string.Empty;
                public string Country { get; set; } = string.Empty;
            }

            public record AddressRecord(string City, string Country);

            public class User
            {
                public int Id { get; set; }
                public string Name { get; set; } = string.Empty;
                public string FirstName { get; set; } = string.Empty;
                public string LastName { get; set; } = string.Empty;
                public string FullName { get; set; } = string.Empty;
                public string Email { get; set; } = string.Empty;
                public string? SecurityToken { get; set; }
                public string LegacyCode { get; set; } = string.Empty;
            }

            public class UserEntity
            {
                public int Id { get; set; }
                public string FullName { get; set; } = string.Empty;
                public string Tier { get; set; } = string.Empty;
                public string? PasswordHash { get; set; }
            }

            public class UserDto
            {
                public int Id { get; set; }
                public string Name { get; set; } = string.Empty;
                public string FullName { get; set; } = string.Empty;
                public string? PasswordHash { get; set; }
                public string? SecurityStamp { get; set; }
                public string? SecurityToken { get; set; }
                public string? InternalSecurityStamp { get; set; }
                public string? TenantId { get; set; }
                public bool IsActive { get; set; }
            }

            public class UserUpdateModel
            {
                public string FullName { get; set; } = string.Empty;
            }

            public class UserProfileInput
            {
                public string? Bio { get; set; }
                public string? Nickname { get; set; }
            }

            public class UserProfileDto
            {
                public string? Bio { get; set; }
                public string? Nickname { get; set; }
            }

            public record UserSummary(int Id, string FullName, string Tier);

            public class Person
            {
                public string Name { get; set; } = string.Empty;
                public int Age { get; set; }
            }

            public class PersonEntity
            {
                public string FirstName { get; set; } = string.Empty;
                public string LastName { get; set; } = string.Empty;
                public int Age { get; set; }
            }

            public class PersonDto
            {
                public string Name { get; set; } = string.Empty;
                public int Age { get; set; }
                public string FirstName { get; set; } = string.Empty;
                public string LastName { get; set; } = string.Empty;
            }

            public class Employee
            {
                public string Title { get; set; } = string.Empty;
                public string FirstName { get; set; } = string.Empty;
                public string LastName { get; set; } = string.Empty;
                public string OfficeCity { get; set; } = string.Empty;
                public string OfficeCountry { get; set; } = string.Empty;
                public string CorporateEmailAddress { get; set; } = string.Empty;
                public string Name { get; set; } = string.Empty;
                public Employee? Manager { get; set; }
                public List<Employee> DirectReports { get; set; } = new();
            }

            public class EmployeeDto
            {
                public string Name { get; set; } = string.Empty;
                public EmployeeDto? Manager { get; set; }
                public List<EmployeeDto> DirectReports { get; set; } = new();
            }

            public class EmployeeCardViewModel
            {
                public string DisplayName { get; set; } = string.Empty;
                public string FullLocation { get; set; } = string.Empty;
                public string Email { get; set; } = string.Empty;
                public string? SecurityToken { get; set; }
                public string LegacyCode { get; set; } = string.Empty;
            }

            public class SupportTicket
            {
                public int Number { get; set; }
                public string AssignedAgent { get; set; } = string.Empty;
            }

            public class Invoice
            {
                public decimal Amount { get; set; }
                public int Quantity { get; set; }
                public long Total { get; set; }
                public long TaxCents { get; set; }
                public string Note { get; set; } = string.Empty;
            }

            public class InvoiceDto
            {
                public decimal Total { get; set; }
                public string? Summary { get; set; }
                public decimal Discount { get; set; }
                public string? Tax { get; set; }
                public string? Note { get; set; }
            }

            public abstract class Payment
            {
                public decimal Amount { get; set; }
                public string Currency { get; set; } = "USD";
            }

            public class PaymentDto
            {
                public decimal Amount { get; set; }
                public string Currency { get; set; } = "USD";
            }

            public class CreditCardPayment : Payment
            {
                public string CardNumberMasked { get; set; } = string.Empty;
            }

            public class CreditCardPaymentDto : PaymentDto
            {
                public string CardNumberMasked { get; set; } = string.Empty;
            }

            public class CryptoPayment : Payment
            {
                public string WalletAddress { get; set; } = string.Empty;
            }

            public class CryptoPaymentDto : PaymentDto
            {
                public string WalletAddress { get; set; } = string.Empty;
            }

            public class Animal
            {
                public string Name { get; set; } = string.Empty;
            }

            public class AnimalDto
            {
                public string Sound { get; set; } = string.Empty;
            }

            public class Dog : Animal { }
            public class DogDto : AnimalDto { }
            public class Puppy : Dog { }
            public class PuppyDto : DogDto { }

            public class Vehicle
            {
                public string Name { get; set; } = string.Empty;
            }

            public class VehicleDto
            {
                public string Name { get; set; } = string.Empty;
            }

            public class CarDto : VehicleDto { }

            public class Account
            {
                public object? Settings { get; set; }
                public object? Snapshot { get; set; }
            }

            public class AccountDto
            {
                public object? Settings { get; set; }
                public object? Snapshot { get; set; }
            }

            public class AccountEntity
            {
                public string Prefix { get; set; } = string.Empty;
                public string Number { get; set; } = string.Empty;
                public decimal LedgerBalance { get; set; }
            }

            public class TicketSource
            {
                public string Reference { get; set; } = string.Empty;
            }

            public class Ticket
            {
                public Ticket(string code, int priority) { }
            }

            public class LineEntity
            {
                public string Sku { get; set; } = string.Empty;
            }

            public record LineRecord(string Sku);

            public class Cart
            {
                public List<CartLine> Lines { get; set; } = new();
            }

            public class CartDto
            {
                public List<CartLineDto> Lines { get; set; } = new();
            }

            public class CartLine
            {
                public string Sku { get; set; } = string.Empty;
            }

            public class CartLineDto
            {
                public string Sku { get; set; } = string.Empty;
            }

            public class Organization
            {
                public string OrgName { get; set; } = string.Empty;
                public Division? Division { get; set; }
            }

            public class OrganizationDto
            {
                public string OrgName { get; set; } = string.Empty;
                public DivisionDto? Division { get; set; }
            }

            public class Division
            {
                public string DivName { get; set; } = string.Empty;
                public Department? Department { get; set; }
            }

            public class DivisionDto
            {
                public string DivName { get; set; } = string.Empty;
                public DepartmentDto? Department { get; set; }
            }

            public class Department
            {
                public string DeptName { get; set; } = string.Empty;
                public Manager? Manager { get; set; }
            }

            public class DepartmentDto
            {
                public string DeptName { get; set; } = string.Empty;
                public ManagerDto? Manager { get; set; }
            }

            public class Manager
            {
                public string FullName { get; set; } = string.Empty;
            }

            public class ManagerDto
            {
                public string FullName { get; set; } = string.Empty;
            }

            public class Member
            {
                public string First { get; set; } = string.Empty;
                public string Last { get; set; } = string.Empty;
                public List<string> Visits { get; set; } = new();
            }

            public class MemberBadge
            {
                public string FullName { get; set; } = string.Empty;
                public int VisitCount { get; set; }
            }

            public class FormSubmission
            {
                public string Name { get; set; } = string.Empty;
                public int Age { get; set; }
            }

            public class Contact
            {
                public string Name { get; set; } = string.Empty;
            }

            public class AuditEntry
            {
                public int Id { get; set; }
            }

            public class AuditEntryView
            {
                public int Id { get; set; }
            }

            public class RequestTrace
            {
                public Guid RequestId { get; set; }
            }

            public class JsonMetadataPayload
            {
                public string Value { get; set; } = string.Empty;
            }

            public class JsonMetadataConverter : ITypeConverter<string, JsonMetadataPayload>
            {
                public JsonMetadataPayload Convert(string source, ResolutionContext context) => new();
            }

            public class AuditRecord
            {
                public DateTime CreatedAt { get; set; }
            }

            public class AuditRecordDto
            {
                public int CreatedAt { get; set; }
            }

            public class Product
            {
                public HashSet<string> Tags { get; set; } = new();
                public Dictionary<string, FeatureEntity> Features { get; set; } = new();
            }

            public class ProductDto
            {
                public HashSet<string> Tags { get; set; } = new();
                public Dictionary<string, FeatureDto> Features { get; set; } = new();
            }

            public class FeatureEntity
            {
                public string Name { get; set; } = string.Empty;
            }

            public class FeatureDto
            {
                public string Name { get; set; } = string.Empty;
            }

            public class LegacyTicket
            {
                public int Priority { get; set; }
            }

            public class TicketView
            {
                public int Priority { get; set; }
            }

            public class SnakeUser
            {
                public string first_name { get; set; } = string.Empty;
            }

            public class PascalUserDto
            {
                public string FirstName { get; set; } = string.Empty;
            }

            public class SourceEntity
            {
                public string Title { get; set; } = string.Empty;
            }

            public class CleanDto
            {
                public string Title { get; set; } = string.Empty;
            }

            public class LegacyRow
            {
                public string Name { get; set; } = string.Empty;
            }

            public class CleanRow
            {
                public string Name { get; set; } = string.Empty;
            }

            public class Page<T>
            {
                public int Total { get; set; }
                public List<T> Items { get; set; } = new();
            }

            public class PageDto<T>
            {
                public int Count { get; set; }
                public List<T> Items { get; set; } = new();
            }

            public class Wrapper<T>
            {
                public T? Value { get; set; }
            }

            public class Unwrapped<T>
            {
                public T? Value { get; set; }
            }

            public class UnwrapConverter<T> : ITypeConverter<Wrapper<T>, Unwrapped<T>>
            {
                public Unwrapped<T> Convert(Wrapper<T> source, ResolutionContext context) =>
                    new() { Value = source.Value };
            }

            public interface ITaxRateService
            {
                decimal GetStateTaxRate(string state);
            }

            public class TaxRateService : ITaxRateService
            {
                public decimal GetStateTaxRate(string state) => 0.08m;
            }

            public interface IClock
            {
                DateTime Now { get; }
            }

            public static class Audit
            {
                public static void Record(Type destinationType, object destination) { }
            }

            public class OrderModule : MappingModule { }
            public class OrderMappingModule : MappingModule { }
            public class UserMappingModule : MappingModule { }
            public class CustomerModule : MappingModule { }
            public class LegacyModule : MappingModule
            {
                public LegacyModule(string region = "us") { }
            }

            public class SharedContracts { }
            public class Program { }

            public class OrderTaxResolver :
                IPropertyResolver<OrderSource, OrderDto, decimal>,
                IPropertyResolver<Order, OrderDto, decimal>
            {
                public decimal Resolve(OrderSource source, OrderDto destination, ResolutionContext context) => 0m;
                public decimal Resolve(Order source, OrderDto destination, ResolutionContext context) => 0m;
            }

            public class SampleDbContext
            {
                public IQueryable<Order> Orders => Array.Empty<Order>().AsQueryable();
                public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
            }

            public abstract class SnippetContext
            {
                protected MapEngine engine => null!;
                protected MapEngine mapEngine => null!;
                protected MapEngine mapper => null!;
                protected IMappingConfigurationBuilder cfg => null!;
                protected SampleDbContext dbContext => null!;
                protected IServiceCollection services => null!;
                protected WebApplicationBuilder builder => null!;
                protected ServiceProvider rootProvider => null!;
                protected string[] args => Array.Empty<string>();
                protected Order order => new();
                protected Page<Order> orders => new();
                protected Customer customer => new();
                protected UpdateCustomerDto updateDto => new();
                protected Customer trackedEntity => new();
                protected OrderDto existingDto => new();
                protected CartDto cartDto => new();
                protected Cart trackedCart => new();
                protected OrderItem[] itemArray => Array.Empty<OrderItem>();
                protected MappingModule[] modules => Array.Empty<MappingModule>();
                protected object sourceObject => new Customer();
                protected decimal minTotal => 0m;
                protected PersonEntity entity => new();
                protected OrderDto dto => new();
            }
        }
        """;

    private static readonly Lazy<SyntaxTree> CachedSyntaxTree = new(() =>
        CSharpSyntaxTree.ParseText(
            Source,
            CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest),
            path: "DocSnippetPreamble.g.cs"));

    public static SyntaxTree SyntaxTree => CachedSyntaxTree.Value;
}
