# Performance Optimization Reference Guide

## Benchmarking

### Using BenchmarkDotNet
```csharp
[SimpleJob(RuntimeMoniker.Net80)]
[RPlotExporter]
[MemoryDiagnoser]
public class OrderProcessingBenchmarks
{
    private OrderRepository _repository = null!;

    [GlobalSetup]
    public void Setup() => _repository = new OrderRepository();

    [Benchmark]
    public async Task<List<Order>> GetOrders_WithInclude()
    {
        return await _repository.GetOrdersWithIncludesAsync(1);
    }

    [Benchmark]
    public async Task<List<Order>> GetOrders_AsSplitQuery()
    {
        return await _repository.GetOrdersAsSplitQueryAsync(1);
    }
}
```

## EF Core Performance

### Query Optimization

```csharp
// Bad - N+1 queries
var orders = await _context.Orders.ToListAsync();
foreach (var order in orders)
{
    var customer = await _context.Customers.FindAsync(order.CustomerId);
    // N additional queries!
}

// Good - Single query with join
var orders = await _context.Orders
    .Include(o => o.Customer)
    .ToListAsync();

// Better - AsSplitQuery for multiple includes
var orders = await _context.Orders
    .AsSplitQuery()
    .Include(o => o.Items)
    .ThenInclude(i => i.Product)
    .Include(o => o.Customer)
    .ToListAsync();
```

### Compiled Queries
```csharp
private static readonly Func<ApplicationDbContext, int, IAsyncEnumerable<Order>> _compiledQuery =
    EF.CompileAsyncQuery((ApplicationDbContext ctx, int customerId) =>
        ctx.Orders
            .AsNoTracking()
            .Where(o => o.CustomerId == customerId)
            .Include(o => o.Items));

public async Task<List<Order>> GetCustomerOrdersAsync(int customerId)
{
    await using var ctx = new ApplicationDbContext();
    var orders = new List<Order>();
    await foreach (var order in _compiledQuery(ctx, customerId))
        orders.Add(order);
    return orders;
}
```

### Bulk Operations
```csharp
// Using EF Core Extensions or ExecuteUpdate
// For large deletes
await _context.Orders
    .Where(o => o.Status == OrderStatus.Cancelled && o.CreatedDate < cutoff)
    .ExecuteDeleteAsync(ct);

// For large updates
await _context.Orders
    .Where(o => o.Status == OrderStatus.Shipped)
    .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, OrderStatus.Delivered), ct);

// Bulk insert (via third-party like EFCore.BulkExtensions)
await _context.BulkInsertAsync(orders);
```

### Change Tracking Optimization
```csharp
// No tracking for read-only queries
await _context.Orders
    .AsNoTracking()
    .Where(o => o.CustomerId == customerId)
    .ToListAsync(ct);

// No tracking with identity resolution (for updates)
await _context.Orders
    .AsNoTrackingWithIdentityResolution()
    .FirstOrDefaultAsync(o => o.Id == id, ct);

// Detach all entities
_context.ChangeTracker.Clear();
```

### Indexing
```csharp
public class Order
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public OrderStatus Status { get; set; }
    public DateTime CreatedDate { get; set; }
}

// Fluent API indexes
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    modelBuilder.Entity<Order>()
        .HasIndex(o => o.CustomerId);

    modelBuilder.Entity<Order>()
        .HasIndex(o => new { o.CustomerId, o.Status });

    modelBuilder.Entity<Order>()
        .HasIndex(o => o.CreatedDate)
        .HasFilter("[Status] = 1") // Covering index for active orders
        .IncludeProperties(o => new { o.CustomerId, o.TotalAmount });
}
```

## Memory Optimization

### Array Pooling
```csharp
// Instead of allocating new arrays
var buffer = ArrayPool<byte>.Shared.Rent(1024);
try
{
    // Use buffer
}
finally
{
    ArrayPool<byte>.Shared.Return(buffer);
}

// With async
var owner = MemoryPool<byte>.Shared.Rent(1024);
try
{
    var memory = owner.Memory;
    // Use memory
}
finally
{
    owner.Dispose();
}
```

### Span<T> and Memory<T>
```csharp
// Process data without allocation
public int ParseInts(ReadOnlySpan<char> span)
{
    int sum = 0;
    while (int.TryParse(span, out int value))
    {
        sum += value;
        span = span.Slice(span.IndexOf(',') + 1);
    }
    return sum;
}

// In performance-critical paths
public string BuildCsvLine()
{
    Span<char> buffer = stackalloc char[256];
    var pos = 0;
    foreach (var item in Items)
    {
        item.Name.CopyTo(buffer.Slice(pos));
        pos += item.Name.Length;
        buffer[pos++] = ',';
    }
    return new string(buffer.Slice(0, pos - 1));
}
```

### Stream Optimization
```csharp
// Use Pipelines for high-performance I/O
var pipe = new Pipe();
var reader = pipe.Reader;
var writer = pipe.Writer;

await writer.WriteAsync(data);
writer.Complete();

while (true)
{
    var result = await reader.ReadAsync(ct);
    if (result.IsCompleted) break;
    Process(result.Buffer);
    reader.AdvanceTo(result.Buffer.Start);
}
```

## Caching Strategies

### IMemoryCache
```csharp
public async Task<Order?> GetOrderAsync(Guid id, CancellationToken ct)
{
    var cacheKey = $"order_{id}";

    if (_cache.TryGetValue(cacheKey, out Order? cached))
        return cached;

    var order = await _repository.GetByIdAsync(id, ct);
    if (order != null)
    {
        var options = new MemoryCacheEntryOptions()
            .SetAbsoluteExpiration(TimeSpan.FromMinutes(5))
            .SetSize(1); // For memory pressure handling
        _cache.Set(cacheKey, order, options);
    }

    return order;
}
```

### IDistributedCache
```csharp
public async Task<Order?> GetOrderAsync(Guid id, CancellationToken ct)
{
    var cacheKey = $"order:{id}";
    var cached = await _distributedCache.GetStringAsync(cacheKey, ct);

    if (cached != null)
        return JsonSerializer.Deserialize<Order>(cached);

    var order = await _repository.GetByIdAsync(id, ct);
    if (order != null)
    {
        await _distributedCache.SetStringAsync(
            cacheKey,
            JsonSerializer.Serialize(order),
            new DistributedCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5)
            });
    }

    return order;
}
```

### Polly for Cache Resilience
```csharp
var policy = Policy
    .Handle<Exception>()
    .CircuitBreakerAsync(2, TimeSpan.FromMinutes(1));

var result = await policy.ExecuteAsync(async () =>
{
    var cached = await _cache.GetAsync(key);
    if (cached != null) return cached;
    return await _slowService.GetAsync(key);
});
```

## Async Performance

### Parallel Execution
```csharp
// Sequential (slow)
var customer = await GetCustomerAsync(customerId);
var orders = await GetOrdersAsync(customerId);
var preferences = await GetPreferencesAsync(customerId);

// Parallel (fast)
var customerTask = GetCustomerAsync(customerId);
var ordersTask = GetOrdersAsync(customerId);
var preferencesTask = GetPreferencesAsync(customerId);

await Task.WhenAll(customerTask, ordersTask, preferencesTask);

var customer = customerTask.Result;
var orders = ordersTask.Result;
var preferences = preferencesTask.Result;
```

### WhenAll with Results
```csharp
public async Task<(Customer Customer, List<Order> Orders, Preferences Prefs)> 
    GetCustomerDataAsync(Guid customerId, CancellationToken ct)
{
    Task<Customer> customerTask = GetCustomerAsync(customerId, ct);
    Task<List<Order>> ordersTask = GetOrdersAsync(customerId, ct);
    Task<Preferences> prefsTask = GetPreferencesAsync(customerId, ct);

    await Task.WhenAll(customerTask, ordersTask, prefsTask);

    return (customerTask.Result, ordersTask.Result, prefsTask.Result);
}
```

### Channel for Producer/Consumer
```csharp
var channel = Channel.CreateBounded<Order>(new BoundedChannelOptions(100)
{
    FullMode = BoundedChannelFullMode.Wait
});

var producer = Task.Run(async () =>
{
    await foreach (var order in orderSource.ReadAllAsync(ct))
        await channel.Writer.WriteAsync(order, ct);
    channel.Writer.Complete();
});

var consumers = Task.Run(async () =>
{
    await foreach (var order in channel.Reader.ReadAllAsync(ct))
        await ProcessOrderAsync(order, ct);
});
```

## String Performance

### StringBuilder Pooling
```csharp
var builder = ArrayPool<StringBuilder>.Shared.Rent();
try
{
    builder.Clear();
    foreach (var item in items)
    {
        builder.Append(item.Name);
        builder.Append(':');
        builder.AppendLine(item.Value.ToString());
    }
    return builder.ToString();
}
finally
{
    ArrayPool<StringBuilder>.Shared.Return(builder);
}
```

### String Interpolation
```csharp
// Compiled (in Release) to StringBuilder
var message = $"Order {order.Id} for {customer.Name}";

// For heavy string building
var sb = new StringBuilder();
sb.Append("Order ");
sb.Append(order.Id);
sb.Append(" for ");
sb.Append(customer.Name);
```

## Boxing Avoidance

```csharp
// Bad - boxing
public int Calculate<T>(T value) where T : struct
{
    return Convert.ToInt32(value); // Boxing!
}

// Good - generic constraints
public int Calculate<T>(T value) where T : INumber<T>
{
    return int.CreateSaturating(value); // No boxing
}

// For collections
List<int> ints = new(); // Instead of List<object>
```

## Connection Management

```csharp
// Use connection pooling
var connectionString = "Server=.;Database=AppDb;Pooling=true;MinPoolSize=5;MaxPoolSize=100;";

// For singleton services that need connections
public class OrderService
{
    private readonly DbContext _context;

    // Use exclusive lifetime
    public async Task<Order> GetOrderAsync(Guid id, CancellationToken ct)
    {
        return await _context.Orders.FirstAsync(o => o.Id == id, ct);
    }
}
```

## Response Compression

```csharp
// In Startup or Program.cs
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
});

app.UseResponseCompression();

// With minimal APIs
app.MapGet("/orders", async (ApplicationDbContext db) =>
{
    var orders = await db.Orders.AsNoTracking().ToListAsync(ct);
    return Results.Json(orders);
}).WithResponseCompression();
```

## Profiling Tools

### DiagnosticSource
```csharp
public class OrderActivitySource : ActivitySource
{
    public const string Name = "MyApp.Orders";
    public static readonly ActivitySource Instance = new(Name);

    public Activity? StartProcessOrder(Guid orderId)
    {
        return Instance.StartActivity("ProcessOrder", ActivityKind.Internal,
            tags: new KeyValuePair<string, object?>("order.id", orderId));
    }
}

// Usage
using var activity = OrderActivitySource.StartProcessOrder(orderId);
activity?.SetTag("order.status", order.Status.ToString());
```

## Performance Checklist

1. Use `AsNoTracking()` for read-only queries
2. Use `AsSplitQuery()` for multiple includes
3. Add appropriate indexes
4. Pool arrays and strings
5. Use `Span<T>` for hot paths
6. Avoid boxing with generics
7. Parallelize independent async operations
8. Implement caching appropriately
9. Use connection pooling
10. Enable response compression
11. Profile before optimizing
12. Measure memory allocations