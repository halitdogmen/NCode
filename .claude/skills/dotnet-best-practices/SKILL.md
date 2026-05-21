---
name: dotnet-best-practices
description: .NET C# best practices skill covering clean architecture, SOLID principles, dependency injection, performance optimization, testing strategies, and enterprise-grade patterns. Use when building robust, maintainable .NET applications, reviewing code, or designing systems.
---

# .NET C# Best Practices

Enterprise-grade .NET/C# development skill for building maintainable, scalable, and high-performance applications.

## Quick Start

### Main Capabilities

```bash
# Analyze code quality
dotnet tool install --global dotnet-outdated
dotnet-outdated upgrade --dry-run

# Run tests
dotnet test --collect:"XPlat Code Coverage"

# Check code style
dotnet format --verify-no-changes
```

## Core Expertise

This skill covers world-class capabilities in:

- Clean Architecture & Domain-Driven Design
- SOLID Principles & Design Patterns
- Dependency Injection & IoC
- Async/Await & Performance Optimization
- Testing Strategies (Unit, Integration, E2E)
- Entity Framework Core & Data Access
- ASP.NET Core Web API Development
- Background Processing & Messaging
- Security Best Practices
- Observability & Logging

## Tech Stack

**Runtime:** .NET 8, .NET 7, .NET 6
**Language:** C# 12, C# 11, C# 10
**Web:** ASP.NET Core, Minimal APIs, Blazor
**ORM:** Entity Framework Core, Dapper
**DI:** Microsoft.Extensions.DependencyInjection
**Testing:** xUnit, NUnit, Moq, FluentAssertions
**Logging:** Serilog, Microsoft.Extensions.Logging
**Serialization:** System.Text.Json, Newtonsoft.Json

## Architecture Patterns

### 1. Clean Architecture

Layered architecture with clear separation:

```
├── src/
│   ├── Domain/           # Entities, Value Objects, Enums
│   │   └── Entities/
│   │   └── ValueObjects/
│   │   └── Interfaces/
│   ├── Application/       # Use Cases, DTOs, Interfaces
│   │   └── UseCases/
│   │   └── DTOs/
│   │   └── Interfaces/
│   ├── Infrastructure/    # External concerns
│   │   └── Persistence/
│   │   └── Services/
│   └── Presentation/      # API, Web UI
│       └── Controllers/
│       └── Filters/
```

### 2. Vertical Slices Architecture

Feature-based organization:

```
src/
└── Features/
    └── Orders/
        ├── OrdersController.cs
        ├── CreateOrder/
        │   ├── CreateOrderCommand.cs
        │   ├── CreateOrderHandler.cs
        │   └── CreateOrderValidator.cs
        └── GetOrders/
            ├── GetOrdersQuery.cs
            └── GetOrdersHandler.cs
```

### 3. CQRS Pattern

Separation of read and write operations:

```csharp
// Write side
public record CreateOrderCommand(int CustomerId, List<OrderItemDto> Items) : IRequest<Result<Guid>>;

public class CreateOrderHandler : IRequestHandler<CreateOrderCommand, Result<Guid>>
{
    public async Task<Result<Guid>> Handle(CreateOrderCommand request, CancellationToken ct)
    {
        // Business logic
    }
}

// Read side
public record GetOrdersQuery(int? CustomerId) : IRequest<List<OrderDto>>;

public class GetOrdersHandler : IRequestHandler<GetOrdersQuery, List<OrderDto>>
{
    public async Task<List<OrderDto>> Handle(GetOrdersQuery request, CancellationToken ct)
    {
        // Query logic
    }
}
```

## SOLID Principles Implementation

### Single Responsibility Principle

```csharp
// Bad
public class OrderService
{
    public void CreateOrder(Order order) { /* create */ }
    public void SendEmail(Order order) { /* send */ }
    public void LogOrder(Order order) { /* log */ }
    public void NotifyInventory(Order order) { /* notify */ }
}

// Good
public class OrderService
{
    private readonly IOrderRepository _repository;
    private readonly IEnumerable<IOrderHandler> _handlers;

    public async Task<Result<Guid>> CreateOrderAsync(Order order)
    {
        var id = await _repository.CreateAsync(order);
        foreach (var handler in _handlers)
            await handler.HandleAsync(order);
        return id;
    }
}
```

### Dependency Inversion Principle

```csharp
// Bad - depends on concrete implementation
public class OrderService
{
    private readonly SqlOrderRepository _repository; // ❌

    public async Task<Order> GetOrderAsync(int id)
    {
        return await _repository.GetByIdAsync(id);
    }
}

// Good - depends on abstraction
public interface IOrderRepository
{
    Task<Order?> GetByIdAsync(int id, CancellationToken ct = default);
    Task<Guid> CreateAsync(Order order, CancellationToken ct = default);
}

public class OrderService
{
    private readonly IOrderRepository _repository; // ✅

    public async Task<Order?> GetOrderAsync(int id)
    {
        return await _repository.GetByIdAsync(id);
    }
}
```

## Dependency Injection Best Practices

### Register Services Correctly

```csharp
// Extension method for clean registration
public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<IOrderService, OrderService>();

        // Register handlers
        services.AddScoped(typeof(IRequestHandler<,>), typeof(HandlerWrapper<,>));

        // MediatR
        services.AddMediatR(cfg =>
            cfg.RegisterServicesFromAssemblyContaining<CreateOrderCommand>());

        return services;
    }
}
```

### Avoid Captive Dependencies

```csharp
// Bad - DbContext is scoped, ILogger is singleton (captive)
public class SingletonService
{
    private readonly ILogger _logger; // Captive!

    public SingletonService(ILogger<SingletonService> logger)
    {
        _logger = logger;
    }
}

// Good
public class ScopedService
{
    private readonly ILogger<ScopedService> _logger; // ✅

    public ScopedService(ILogger<ScopedService> logger)
    {
        _logger = logger;
    }
}
```

## Async/Await Patterns

### Always Use Async Over Sync

```csharp
// Bad
public List<Order> GetOrders(int customerId)
{
    return _context.Orders.Where(o => o.CustomerId == customerId).ToList();
}

// Good
public async Task<List<Order>> GetOrdersAsync(int customerId, CancellationToken ct = default)
{
    return await _context.Orders
        .Where(o => o.CustomerId == customerId)
        .ToListAsync(ct);
}
```

### Avoid Async Void

```csharp
// Bad
public async void ProcessOrder(Order order)
{
    await _orderService.CreateAsync(order); // Fire and forget
}

// Good
public async Task ProcessOrderAsync(Order order)
{
    await _orderService.CreateAsync(order);
}

// Exception: event handlers only
public async void OnOrderCreated(object sender, OrderCreatedEventArgs e)
{
    await _notificationService.NotifyAsync(e.Order);
}
```

### ConfigureAwait

```csharp
// In library code - always use ConfigureAwait(false)
public async Task<Order> GetOrderAsync(int id, CancellationToken ct = default)
{
    // Using ConfigureAwait(false) avoids capturing SynchronizationContext
    // which can cause deadlocks in ASP.NET Classic and improves performance
    var order = await _context.Orders
        .FirstOrDefaultAsync(o => o.Id == id, ct)
        .ConfigureAwait(false);

    return order;
}

// In ASP.NET Core - ConfigureAwait is generally not needed
// because there is no SynchronizationContext
```

## Entity Framework Core Patterns

### Use AsNoTracking for Read-Only Queries

```csharp
// Bad - tracking overhead for read-only query
public async Task<List<Order>> GetOrdersAsync(int customerId)
{
    return await _context.Orders
        .Where(o => o.CustomerId == customerId)
        .ToListAsync(); // Tracks all entities
}

// Good
public async Task<List<Order>> GetOrdersAsync(int customerId)
{
    return await _context.Orders
        .AsNoTracking()
        .Where(o => o.CustomerId == customerId)
        .ToListAsync(); // No tracking overhead
}
```

### Use Split Queries for Multiple Collections

```csharp
// Bad - N+1 problem
var orders = await _context.Orders
    .Include(o => o.Items)
    .Include(o => o.Customer)
    .ToListAsync();

// Good - Single query with joins
var orders = await _context.Orders
    .AsSplitQuery()
    .Include(o => o.Items)
    .Include(o => o.Customer)
    .ToListAsync();
```

### Use Projections for DTOs

```csharp
// Good - Select only needed columns
public async Task<List<OrderDto>> GetOrderSummariesAsync(int customerId)
{
    return await _context.Orders
        .AsNoTracking()
        .Where(o => o.CustomerId == customerId)
        .Select(o => new OrderDto
        {
            Id = o.Id,
            OrderDate = o.OrderDate,
            Total = o.Total,
            ItemCount = o.Items.Count
        })
        .ToListAsync(ct);
}
```

## Error Handling Patterns

### Use Result Pattern

```csharp
public class Result
{
    public bool IsSuccess { get; }
    public Error? Error { get; }
    public bool IsFailure => !IsSuccess;

    private Result(bool isSuccess, Error? error)
    {
        IsSuccess = isSuccess;
        Error = error;
    }

    public static Result Success() => new(true, null);
    public static Result Failure(Error error) => new(false, error);
    public static Result<T> Success<T>(T value) => new(value, true, null);
    public static Result<T> Failure<T>(Error error) => new(default!, false, error);
}

public class Result<T>
{
    public T Value { get; }
    public bool IsSuccess { get; }
    public Error? Error { get; }
    public bool IsFailure => !IsSuccess;

    private Result(T value, bool isSuccess, Error? error)
    {
        Value = value;
        IsSuccess = isSuccess;
        Error = error;
    }
}
```

### Handle Exceptions with Middleware

```csharp
public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            await HandleExceptionAsync(context, ex);
        }
    }

    private async Task HandleExceptionAsync(HttpContext context, Exception exception)
    {
        var (statusCode, message) = exception switch
        {
            ValidationException => (400, exception.Message),
            NotFoundException => (404, exception.Message),
            UnauthorizedException => (401, exception.Message),
            _ => (500, "An error occurred processing your request.")
        };

        _logger.LogError(exception, "Error processing request");

        context.Response.StatusCode = statusCode;
        await context.Response.WriteAsJsonAsync(new { error = message });
    }
}
```

## Testing Best Practices

### Write Tests First (TDD)

```csharp
[Fact]
public async Task CreateOrder_WithValidData_ReturnsOrderId()
{
    // Arrange
    var command = new CreateOrderCommand(CustomerId: 1, Items: new List<OrderItemDto>
    {
        new(OrderItemDto { ProductId = 10, Quantity = 2 })
    });

    // Act
    var result = await _handler.Handle(command, CancellationToken.None);

    // Assert
    result.IsSuccess.Should().BeTrue();
    result.Value.Should().NotBeEmpty();
}
```

### Use Test Doubles Appropriately

```csharp
// Use mocks for external dependencies
public class OrderServiceTests
{
    private readonly Mock<IOrderRepository> _repositoryMock;
    private readonly Mock<IEmailService> _emailServiceMock;
    private readonly OrderService _service;

    public OrderServiceTests()
    {
        _repositoryMock = new Mock<IOrderRepository>();
        _emailServiceMock = new Mock<IEmailService>();
        _service = new OrderService(_repositoryMock.Object, _emailServiceMock.Object);
    }

    [Fact]
    public async Task CreateOrder_SendsConfirmationEmail()
    {
        // Arrange
        var order = CreateTestOrder();

        // Act
        await _service.CreateOrderAsync(order);

        // Assert
        _emailServiceMock.Verify(
            x => x.SendOrderConfirmationAsync(It.IsAny<Order>()),
            Times.Once);
    }
}
```

### Test Behavior, Not Implementation

```csharp
// Bad - tests implementation details
[Fact]
public void OrderService_InternalState_CalculatesTotalCorrectly()
{
    var service = new OrderService();
    var order = new Order();
    // Reflect into private fields to verify state - ❌
}

// Good - tests observable behavior
[Fact]
public async Task CreateOrder_WithDiscount_AppliesCorrectTotal()
{
    // Arrange
    var command = new CreateOrderCommand(
        CustomerId: 1,
        Items: new[] { new OrderItemDto(ProductId: 1, Quantity: 2, UnitPrice: 100) },
        DiscountCode: "SAVE10"
    );

    // Act
    var result = await _handler.Handle(command, CancellationToken.None);

    // Assert
    result.Value.Total.Should().Be(180); // 200 - 10% = 180
}
```

## Performance Optimization

### Use Object Pooling

```csharp
// StringBuilder pooling for string manipulation
var builder = ArrayPool<StringBuilder>.Shared.Rent();
try
{
    builder.Clear();
    foreach (var item in items)
        builder.Append(item.Name).Append(',');
    var result = builder.ToString();
}
finally
{
    ArrayPool<StringBuilder>.Shared.Return(builder);
}
```

### Batch Operations

```csharp
// Bad - individual inserts
foreach (var item in items)
{
    await _context.OrderItems.AddAsync(item);
}
await _context.SaveChangesAsync();

// Good - batch insert
await _context.OrderItems.AddRangeAsync(items);
await _context.SaveChangesAsync();
```

### Use Cancellation Tokens

```csharp
// Always accept CancellationToken
public async Task<Order?> GetOrderAsync(int id, CancellationToken ct = default)
{
    return await _context.Orders
        .AsNoTracking()
        .FirstOrDefaultAsync(o => o.Id == id, ct);
}

// Use throw if cancellation requested
public async Task ProcessOrderAsync(int orderId, CancellationToken ct = default)
{
    ct.ThrowIfCancellationRequested();

    var order = await GetOrderAsync(orderId, ct);
    // Processing...
}
```

## Logging Best Practices

### Use Structured Logging

```csharp
// Bad
_logger.LogWarning("Order {OrderId} for customer {CustomerId} was cancelled",
    orderId, customerId);

// Good - structured logging
_logger.LogWarning("Order {OrderId} for customer {CustomerId} was cancelled",
    orderId, customerId);
// This creates key-value pairs for easier querying in APM tools
```

### Log at Appropriate Levels

```csharp
// Critical - Application cannot continue
_logger.LogCritical("Database connection lost, unable to process orders");

// Error - Operation failed but application can continue
_logger.LogError("Failed to send email notification for order {OrderId}", orderId);

// Warning - Unexpected situation but handled
_logger.LogWarning("Rate limit exceeded for customer {CustomerId}", customerId);

// Information - Normal operations
_logger.LogInformation("Order {OrderId} created successfully", orderId);

// Debug - Detailed troubleshooting information
_logger.LogDebug("Processing payment for order {OrderId}, amount: {Amount}", orderId, amount);
```

## Security Best Practices

### Validate Input

```csharp
public async Task<Result<Order>> CreateOrderAsync(CreateOrderRequest request)
{
    // Validate using FluentValidation or similar
    var validationResult = await _validator.ValidateAsync(request);
    if (!validationResult.IsValid)
        return Result.Failure<Order>(new ValidationError(validationResult.Errors));

    // Ensure authorization
    if (!request.CustomerId.IsAuthorizedFor(_currentUser))
        return Result.Failure<Order>(new ForbiddenError());

    // Business logic...
}
```

### Use Parameterized Queries

```csharp
// Bad - SQL injection vulnerability
var sql = $"SELECT * FROM Orders WHERE CustomerId = {customerId}";
await connection.QueryAsync(sql);

// Good - parameterized
var sql = "SELECT * FROM Orders WHERE CustomerId = @CustomerId";
await connection.QueryAsync(sql, new { CustomerId = customerId });
```

## Common Commands

```bash
# Project creation
dotnet new webapi -n MyProject
dotnet new classlib -n MyProject.Domain

# Build & test
dotnet build --configuration Release
dotnet test --configuration Release --collect:"XPlat Code Coverage"

# Code analysis
dotnet format --verify-no-changes
dotnet损  scan

# EF Core migrations
dotnet ef migrations add InitialCreate
dotnet ef database update

# Clean & restore
dotnet clean
dotnet restore
```

## Resources

- Clean Architecture: `references/clean_architecture.md`
- Design Patterns: `references/design_patterns.md`
- Performance: `references/performance.md`
- Testing Guide: `references/testing.md`