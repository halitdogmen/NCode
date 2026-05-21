# Clean Architecture Reference Guide

## Overview

Clean Architecture separates software into layers with strict dependency rules. Inner layers know nothing about outer layers.

```
     UI Layer
        ↓
   Application Layer
        ↓
    Domain Layer
        ↑
   Infrastructure Layer
```

## Layer Responsibilities

### Domain Layer (Center)
- Contains enterprise business rules
- Has zero dependencies on external frameworks
- Entities, Value Objects, Enums, Domain Events
- Should not reference Infrastructure

### Application Layer
- Contains application business rules
- Depends only on Domain
- Use Cases, DTOs, Interfaces (for infrastructure)
- Orchestrates domain objects

### Infrastructure Layer
- Implements interfaces defined in Application
- External concerns: DB, File System, Email, APIs
- Depends on Application (implements its interfaces)

### Presentation Layer
- API Controllers, UI Components
- Depends on Application
- HTTP handling, serialization

## Project Structure Examples

### Traditional Layered
```
src/
├── MyApp.Domain/
│   ├── Entities/
│   ├── ValueObjects/
│   ├── Enums/
│   └── Interfaces/
├── MyApp.Application/
│   ├── UseCases/
│   ├── DTOs/
│   ├── Interfaces/
│   └── Services/
├── MyApp.Infrastructure/
│   ├── Persistence/
│   ├── Services/
│   └── Repositories/
└── MyApp.Api/
    ├── Controllers/
    ├── Filters/
    └── Middleware/
```

### Feature-Based (Vertical Slices)
```
src/
└── Features/
    └── Orders/
        ├── OrdersController.cs
        ├── CreateOrder/
        │   ├── CreateOrderCommand.cs
        │   ├── CreateOrderHandler.cs
        │   └── CreateOrderValidator.cs
        ├── UpdateOrder/
        ├── CancelOrder/
        └── GetOrders/
```

## Key Principles

### Dependency Rule
- Dependencies only point inward
- Inner layers never reference outer layers
- Use interfaces in Application to define contracts

### Entity Design
```csharp
public class Order : Entity
{
    public Guid Id { get; private set; }
    public CustomerId CustomerId { get; private set; }
    public OrderStatus Status { get; private set; }
    public Money TotalAmount { get; private set; }
    private readonly List<OrderItem> _items = new();
    public IReadOnlyCollection<OrderItem> Items => _items.AsReadOnly();

    // Factory method for creation
    public static Order Create(CustomerId customerId, List<OrderItemData> items)
    {
        // Domain logic
    }

    // State mutations through methods
    public void AddItem(Product product, int quantity) { }
    public void ApplyDiscount(Discount discount) { }
    public void Confirm() { }
}
```

### Value Objects
```csharp
public record Money
{
    public decimal Amount { get; }
    public Currency Currency { get; }

    public static Money Create(decimal amount, Currency currency)
    {
        if (amount < 0) throw new ArgumentException("Amount cannot be negative");
        return new Money(amount, currency);
    }

    public Money Add(Money other)
    {
        if (other.Currency != Currency) throw new InvalidOperationException();
        return new Money(Amount + other.Amount, Currency);
    }
}
```

### Aggregates
```csharp
// Aggregate root controls access to all objects within aggregate
public class Order : AggregateRoot
{
    private readonly List<OrderItem> _items = new();

    // All access goes through the aggregate
    public IReadOnlyCollection<OrderItem> Items => _items.AsReadOnly();

    // Encapsulated mutation
    public void AddItem(Product product, int quantity)
    {
        // Validation and business rules
        if (Status != OrderStatus.Draft)
            throw new InvalidOperationException("Cannot add items to confirmed order");

        var item = OrderItem.Create(this, product, quantity);
        _items.Add(item);
        TotalAmount = TotalAmount.Add(item.Subtotal);

        // Domain events
        AddDomainEvent(new OrderItemAddedEvent(this, item));
    }
}
```

## Dependency Injection Setup

```csharp
public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IEmailService, EmailService>();

        // MediatR
        services.AddMediatR(cfg =>
            cfg.RegisterServicesFromAssemblyContaining<CreateOrderHandler>());

        // FluentValidation
        services.AddValidatorsFromAssemblyContaining<CreateOrderValidator>();

        return services;
    }
}
```

## Repository Pattern

```csharp
// In Application layer
public interface IOrderRepository
{
    Task<Order?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<List<Order>> GetByCustomerIdAsync(Guid customerId, CancellationToken ct = default);
    Task AddAsync(Order order, CancellationToken ct = default);
    void Update(Order order);
    void Delete(Order order);
}

// In Infrastructure layer
public class OrderRepository : IOrderRepository
{
    private readonly ApplicationDbContext _context;

    public async Task<Order?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        return await _context.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id, ct);
    }
}
```

## Unit of Work

```csharp
public interface IUnitOfWork
{
    IOrderRepository Orders { get; }
    ICustomerRepository Customers { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
    Task<IRollback> BeginTransactionAsync(CancellationToken ct = default);
}

public class UnitOfWork : IUnitOfWork
{
    private readonly ApplicationDbContext _context;

    public async Task<IRollback> BeginTransactionAsync(CancellationToken ct = default)
    {
        var transaction = await _context.Database.BeginTransactionAsync(ct);
        return new RollbackWrapper(transaction);
    }
}
```

## CQRS in Clean Architecture

```csharp
// Separate read and write
public record CreateOrderCommand(Guid CustomerId, List<OrderItemData> Items)
    : IRequest<Result<Guid>>;

public record GetOrdersQuery(Guid? CustomerId, int Page, int PageSize)
    : IRequest<List<OrderSummaryDto>>;

// Handlers in Application layer
public class CreateOrderHandler : IRequestHandler<CreateOrderCommand, Result<Guid>>
{
    private readonly IOrderRepository _repository;
    private readonly IUnitOfWork _unitOfWork;

    public async Task<Result<Guid>> Handle(CreateOrderCommand cmd, CancellationToken ct)
    {
        var order = Order.Create(cmd.CustomerId, cmd.Items);
        await _repository.AddAsync(order, ct);
        await _unitOfWork.SaveChangesAsync(ct);
        return order.Id;
    }
}
```

## Domain Events

```csharp
public abstract class Entity
{
    private readonly List<IDomainEvent> _domainEvents = new();
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    protected void AddDomainEvent(IDomainEvent eventItem) =>
        _domainEvents.Add(eventItem);

    public void ClearDomainEvents() => _domainEvents.Clear();
}

public class Order : Entity
{
    public void Confirm()
    {
        Status = OrderStatus.Confirmed;
        AddDomainEvent(new OrderConfirmedEvent(this));
    }
}

// Event dispatcher in Infrastructure
public class DomainEventDispatcher : IDomainEventDispatcher
{
    public async Task DispatchAsync(IDomainEvent @event, CancellationToken ct)
    {
        var handlerType = typeof(IDomainEventHandler<>)
            .MakeGenericType(@event.GetType());
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        await ((IHandler)handler).HandleAsync(@event, ct);
    }
}
```

## Best Practices

1. **Keep Domain pure** - No dependencies on frameworks
2. **Use Value Objects** - For concepts like Money, Address, Email
3. **Aggregates control access** - Never expose internal collections
4. **Domain Events** - For cross-aggregate communication
5. **Factories vs Constructors** - Use factory methods for complex creation
6. **Repositories as contracts** - Defined in Application, implemented in Infrastructure
7. **Unit of Work** - Coordinates multiple repositories