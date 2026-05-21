# Design Patterns Reference Guide

## Creational Patterns

### Singleton
```csharp
public sealed class Singleton
{
    private static readonly Lazy<Singleton> _instance = new(
        () => new Singleton());

    public static Singleton Instance => _instance.Value;

    private Singleton() { }
}
```

### Factory Method
```csharp
public interface IOrderFactory
{
    Order CreateOrder(Guid customerId, List<OrderItemData> items);
}

public class OrderFactory : IOrderFactory
{
    public Order CreateOrder(Guid customerId, List<OrderItemData> items)
    {
        var order = new Order(customerId);
        foreach (var item in items)
            order.AddItem(item.Product, item.Quantity);
        return order;
    }
}
```

### Abstract Factory
```csharp
public interface IUIFactory
{
    IButton CreateButton();
    ICheckbox CreateCheckbox();
}

public class WindowsUIFactory : IUIFactory
{
    public IButton CreateButton() => new WindowsButton();
    public ICheckbox CreateCheckbox() => new WindowsCheckbox();
}
```

### Builder
```csharp
public class OrderBuilder
{
    private readonly Order _order = new();
    private readonly List<OrderItem> _items = new();

    public OrderBuilder WithCustomer(Guid customerId)
    {
        _order.SetCustomer(customerId);
        return this;
    }

    public OrderBuilder AddItem(Product product, int quantity)
    {
        _items.Add(OrderItem.Create(product, quantity));
        return this;
    }

    public OrderBuilder WithDiscount(Discount discount)
    {
        _order.ApplyDiscount(discount);
        return this;
    }

    public Order Build()
    {
        foreach (var item in _items)
            _order.AddItem(item);
        return _order;
    }
}

// Usage
var order = new OrderBuilder()
    .WithCustomer(customerId)
    .AddItem(product1, 2)
    .AddItem(product2, 1)
    .WithDiscount(seasonalDiscount)
    .Build();
```

## Structural Patterns

### Adapter
```csharp
public interface IPaymentGateway
{
    Task<PaymentResult> ProcessPaymentAsync(PaymentData data, CancellationToken ct);
}

public class StripeAdapter : IPaymentGateway
{
    private readonly StripeClient _stripeClient;

    public async Task<PaymentResult> ProcessPaymentAsync(PaymentData data, CancellationToken ct)
    {
        var charge = await _stripeClient.Charges.CreateAsync(new StripeChargeCreateOptions
        {
            Amount = data.Amount,
            Currency = data.Currency
        }, cancellationToken: ct);

        return new PaymentResult(
            Success: charge.Status == "succeeded",
            TransactionId: charge.Id,
            ErrorMessage: charge.FailureMessage);
    }
}
```

### Bridge
```csharp
// Abstraction
public abstract class OrderFormatter
{
    protected IFormatter _formatter;

    protected OrderFormatter(IFormatter formatter) => _formatter = formatter;

    public abstract string Format(Order order);
}

// Refined Abstraction
public class DetailedOrderFormatter : OrderFormatter
{
    public DetailedOrderFormatter(IFormatter formatter) : base(formatter) { }

    public override string Format(Order order)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Order: {order.Id}");
        sb.AppendLine($"Customer: {order.CustomerId}");
        sb.AppendLine("Items:");
        foreach (var item in order.Items)
            sb.AppendLine($"  - {item.Product.Name}: {item.Quantity}");
        return sb.ToString();
    }
}

// Implementor
public interface IFormatter
{
    string Format(string content);
}

// Concrete Implementor
public class JsonFormatter : IFormatter
{
    public string Format(string content) => JsonSerializer.Serialize(content);
}
```

### Composite
```csharp
public interface IOrderComponent
{
    decimal CalculateTotal();
    string Display(string indent = "");
}

public class OrderItem : IOrderComponent
{
    public Product Product { get; }
    public int Quantity { get; }

    public decimal CalculateTotal() => Product.Price * Quantity;
    public string Display(string indent) =>
        $"{indent}{Product.Name} x{Quantity} = {CalculateTotal()}";
}

public class OrderBundle : IOrderComponent
{
    private readonly List<IOrderComponent> _components = new();
    private readonly decimal _bundleDiscount;

    public void Add(IOrderComponent component) => _components.Add(component);

    public decimal CalculateTotal()
    {
        var subtotal = _components.Sum(c => c.CalculateTotal());
        return subtotal * (1 - _bundleDiscount);
    }

    public string Display(string indent)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{indent}Bundle ({(1-_bundleDiscount)*100}% off):");
        foreach (var c in _components)
            sb.Append(c.Display(indent + "  "));
        return sb.ToString();
    }
}
```

### Decorator
```csharp
public interface IOrderService
{
    Task<Order> GetOrderAsync(Guid id, CancellationToken ct);
}

public class OrderService : IOrderService
{
    public async Task<Order> GetOrderAsync(Guid id, CancellationToken ct)
    {
        return await _repository.GetByIdAsync(id, ct);
    }
}

public class CachingOrderService : IOrderService
{
    private readonly OrderService _inner;
    private readonly IMemoryCache _cache;

    public async Task<Order> GetOrderAsync(Guid id, CancellationToken ct)
    {
        var cacheKey = $"order_{id}";
        if (_cache.TryGetValue(cacheKey, out Order cached))
            return cached;

        var order = await _inner.GetOrderAsync(id, ct);
        _cache.Set(cacheKey, order, TimeSpan.FromMinutes(5));
        return order;
    }
}

public class LoggingOrderService : IOrderService
{
    private readonly IOrderService _inner;
    private readonly ILogger _logger;

    public async Task<Order> GetOrderAsync(Guid id, CancellationToken ct)
    {
        _logger.LogDebug("Fetching order {OrderId}", id);
        var result = await _inner.GetOrderAsync(id, ct);
        _logger.LogDebug("Fetched order {OrderId}", id);
        return result;
    }
}
```

### Facade
```csharp
public class OrderFacade
{
    private readonly IOrderRepository _orders;
    private readonly IPaymentService _payments;
    private readonly IInventoryService _inventory;
    private readonly IEmailService _email;
    private readonly IUnitOfWork _unitOfWork;

    public async Task<Result<OrderResult>> PlaceOrderAsync(
        PlaceOrderRequest request, CancellationToken ct)
    {
        // Simple facade over complex subsystem
        await _inventory.ReserveItemsAsync(request.Items, ct);
        var paymentResult = await _payments.ProcessAsync(request.Payment, ct);
        var order = await _orders.CreateAsync(request, ct);
        await _unitOfWork.SaveChangesAsync(ct);
        await _email.SendConfirmationAsync(order, ct);
        return new OrderResult(order.Id);
    }
}
```

## Behavioral Patterns

### Strategy
```csharp
public interface IPricingStrategy
{
    decimal CalculatePrice(Order order);
}

public class StandardPricingStrategy : IPricingStrategy
{
    public decimal CalculatePrice(Order order) =>
        order.Items.Sum(i => i.Subtotal);
}

public class VIPPricingStrategy : IPricingStrategy
{
    public decimal CalculatePrice(Order order)
    {
        var subtotal = order.Items.Sum(i => i.Subtotal);
        return subtotal * 0.9m; // 10% discount
    }
}

public class BulkPricingStrategy : IPricingStrategy
{
    public decimal CalculatePrice(Order order)
    {
        var subtotal = order.Items.Sum(i => i.Subtotal);
        var discount = order.ItemCount >= 10 ? 0.15m : 0m;
        return subtotal * (1 - discount);
    }
}

// Usage
public class OrderService
{
    private readonly IPricingStrategy _pricingStrategy;

    public OrderService(IPricingStrategy pricingStrategy) =>
        _pricingStrategy = pricingStrategy;

    public decimal CalculateOrderTotal(Order order) =>
        _pricingStrategy.CalculatePrice(order);
}
```

### Observer
```csharp
public interface IOrderObserver
{
    void OnOrderCreated(Order order);
    void OnOrderConfirmed(Order order);
    void OnOrderCancelled(Order order);
}

public class Order : IObservable<IOrderObserver>
{
    private readonly List<IOrderObserver> _observers = new();

    public void Attach(IOrderObserver observer) => _observers.Add(observer);
    public void Detach(IOrderObserver observer) => _observers.Remove(observer);

    private void Notify(OrderEvent evt)
    {
        foreach (var observer in _observers)
            evt.Notify(observer);
    }

    public void Confirm()
    {
        Status = OrderStatus.Confirmed;
        Notify(OrderEvent.Confirmed(this));
    }
}

// Observer implementations
public class InventoryObserver : IOrderObserver
{
    public void OnOrderCreated(Order order) { }
    public void OnOrderConfirmed(Order order) => _inventory.Reserve(order.Items);
    public void OnOrderCancelled(Order order) => _inventory.Release(order.Items);
}

public class EmailObserver : IOrderObserver
{
    public void OnOrderCreated(Order order) { }
    public void OnOrderConfirmed(Order order) => _email.SendConfirmation(order);
    public void OnOrderCancelled(Order order) => _email.SendCancellation(order);
}
```

### Command
```csharp
public interface ICommand<out TResult>
{
    TResult Execute();
}

public interface ICommandHandler<TCommand, TResult>
    where TCommand : ICommand<TResult>
{
    TResult Handle(TCommand command);
}

public class CreateOrderCommand : ICommand<Guid>
{
    public Guid CustomerId { get; }
    public List<OrderItemData> Items { get; }

    public Guid Execute() => _handler.Handle(this);
}

public class CreateOrderHandler : ICommandHandler<CreateOrderCommand, Guid>
{
    private readonly IOrderRepository _repository;

    public Guid Handle(CreateOrderCommand command)
    {
        var order = Order.Create(command.CustomerId, command.Items);
        _repository.Add(order);
        return order.Id;
    }
}

// With undo capability
public interface IUndoableCommand : ICommand
{
    void Undo();
}

public class AddItemCommand : IUndoableCommand
{
    private readonly Order _order;
    private readonly Product _product;
    private readonly int _quantity;

    public void Undo() => _order.RemoveItem(_product);
}
```

### Mediator
```csharp
public interface IMediator
{
    Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken ct);
    Task PublishAsync<TNotification>(TNotification notification, CancellationToken ct)
        where TNotification : INotification;
}

// In Application layer
public class CreateOrderCommand : IRequest<Result<Guid>>
{
    public Guid CustomerId { get; }
    public List<OrderItemData> Items { get; }
}

public class CreateOrderHandler : IRequestHandler<CreateOrderCommand, Result<Guid>>
{
    private readonly IOrderRepository _repository;

    public async Task<Result<Guid>> Handle(CreateOrderCommand cmd, CancellationToken ct)
    {
        var order = Order.Create(cmd.CustomerId, cmd.Items);
        await _repository.AddAsync(order, ct);
        return order.Id;
    }
}

// In Presentation layer (Controller)
[ApiController]
public class OrdersController : ControllerBase
{
    private readonly IMediator _mediator;

    [HttpPost]
    public async Task<Result<Guid>> Create(CreateOrderCommand cmd, CancellationToken ct)
        => await _mediator.SendAsync(cmd, ct);
}
```

### Chain of Responsibility
```csharp
public interface IOrderHandler
{
    Result<Order> Handle(Order order);
    IOrderHandler SetNext(IOrderHandler next);
}

public abstract class OrderHandlerBase : IOrderHandler
{
    private IOrderHandler? _next;

    public IOrderHandler SetNext(IOrderHandler next)
    {
        _next = next;
        return next;
    }

    public virtual Result<Order> Handle(Order order)
    {
        if (_next == null) return Result.Success(order);
        return _next.Handle(order);
    }
}

public class ValidationHandler : OrderHandlerBase
{
    public override Result<Order> Handle(Order order)
    {
        if (!order.IsValid)
            return Result.Failure<Order>(new ValidationError("Invalid order"));
        return base.Handle(order);
    }
}

public class PricingHandler : OrderHandlerBase
{
    public override Result<Order> Handle(Order order)
    {
        order.CalculateTotal();
        return base.Handle(order);
    }
}

public class InventoryHandler : OrderHandlerBase
{
    public override Result<Order> Handle(Order order)
    {
        if (!_inventory.CheckAvailability(order.Items))
            return Result.Failure<Order>(new InventoryError("Items unavailable"));
        return base.Handle(order);
    }
}

// Usage
var pipeline = new ValidationHandler();
pipeline.SetNext(new PricingHandler())
         .SetNext(new InventoryHandler())
         .SetNext(new PersistenceHandler());

var result = pipeline.Handle(order);
```

### State
```csharp
public interface IOrderState
{
    void Confirm(Order order);
    void Cancel(Order order);
    void Ship(Order order);
    void Deliver(Order order);
}

public class DraftState : IOrderState
{
    public void Confirm(Order order) => order.TransitionTo(new ConfirmedState());
    public void Cancel(Order order) => order.TransitionTo(new CancelledState());
    public void Ship(Order order) =>
        throw new InvalidOperationException("Cannot ship draft order");
    public void Deliver(Order order) =>
        throw new InvalidOperationException("Cannot deliver draft order");
}

public class Order
{
    private IOrderState _state = new DraftState();

    public void Confirm() => _state.Confirm(this);
    public void Cancel() => _state.Cancel(this);
    public void Ship() => _state.Ship(this);

    internal void TransitionTo(IOrderState state)
    {
        _state = state;
        AddDomainEvent(new OrderStateChangedEvent(state.GetType().Name));
    }
}
```

### Template Method
```csharp
public abstract class DataImporter
{
    // Template method
    public async Task ImportAsync(string filePath, CancellationToken ct)
    {
        var data = await ReadDataAsync(filePath, ct);
        var records = await ParseDataAsync(data, ct);
        await ValidateRecordsAsync(records, ct);
        await ImportRecordsAsync(records, ct);
    }

    protected abstract Task<string> ReadDataAsync(string path, CancellationToken ct);
    protected abstract Task<List<Record>> ParseDataAsync(string data, CancellationToken ct);
    protected virtual Task ValidateRecordsAsync(List<Record> records, CancellationToken ct)
    {
        // Default implementation
        return Task.CompletedTask;
    }

    protected async Task ImportRecordsAsync(List<Record> records, CancellationToken ct)
    {
        foreach (var record in records)
        {
            await SaveRecordAsync(record, ct);
        }
    }

    protected abstract Task SaveRecordAsync(Record record, CancellationToken ct);
}

public class CsvImporter : DataImporter
{
    protected override async Task<string> ReadDataAsync(string path, CancellationToken ct)
    {
        return await File.ReadAllTextAsync(path, ct);
    }

    protected override Task<List<Record>> ParseDataAsync(string data, CancellationToken ct)
    {
        // Parse CSV
    }

    protected override async Task SaveRecordAsync(Record record, CancellationToken ct)
    {
        await _repository.AddAsync(record, ct);
    }
}
```

### Iterator
```csharp
public interface IOrderIterator
{
    bool MoveNext();
    Order Current { get; }
    void Reset();
}

public class OrderCollection : IEnumerable<Order>
{
    private readonly List<Order> _orders = new();

    public IEnumerator<Order> GetEnumerator() => new OrderEnumerator(_orders);
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public class OrderEnumerator : IOrderIterator
{
    private readonly List<Order> _orders;
    private int _position = -1;

    public OrderEnumerator(List<Order> orders) => _orders = orders;

    public bool MoveNext() => ++_position < _orders.Count;
    public Order Current => _orders[_position];
    public void Reset() => _position = -1;
}
```

## Dependency Injection Patterns

### Scrutor (Assembly Scanning)
```csharp
services.Scan(scan => scan
    .FromAssembliesOf(typeof(CreateOrderHandler))
    .AddClasses(classes => classes.AssignableTo(typeof(IRequestHandler<,>)))
    .AsImplementedInterfaces()
    .WithScopedLifetime());
```

### Decorator Registration
```csharp
// Register in correct order (inner first)
services.AddScoped<IOrderRepository, CachingOrderRepository>();
services.Decorate<IOrderRepository, LoggingOrderRepository>();
```

### Options Pattern
```csharp
public class DatabaseOptions
{
    public string ConnectionString { get; set; } = "";
    public int Timeout { get; set; } = 30;
}

services.Configure<DatabaseOptions>(
    Configuration.GetSection("Database"));
```

## Async Patterns

### Async Lazy
```csharp
public class AsyncLazy<T>
{
    private readonly Lazy<Task<T>> _lazy;

    public AsyncLazy(Func<T> factory) =>
        _lazy = new Lazy<Task<T>>(() => Task.Run(factory));

    public AsyncLazy(Func<Task<T>> factory) =>
        _lazy = new Lazy<Task<T>>(factory);

    public Task<T> Value => _lazy.Value;
}
```