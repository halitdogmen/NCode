# Testing Best Practices Reference Guide

## Test Pyramid

```
        ┌─────────┐
        │   E2E   │        Few, Slow, Expensive
        │  Tests  │        ~10%
       ┌┴─────────┴┐
       │Integration │       More, Faster
       │   Tests   │       ~20%
      ┌┴───────────┴┐
      │    Unit     │       Many, Fast, Cheap
      │   Tests     │       ~70%
      └─────────────┘
```

## Unit Testing

### Structure (Arrange-Act-Assert)
```csharp
[Fact]
public async Task CreateOrder_WithValidData_ReturnsOrderId()
{
    // Arrange
    var command = new CreateOrderCommand(
        CustomerId: Guid.NewGuid(),
        Items: new List<OrderItemData>
        {
            new(OrderItemData { ProductId = 1, Quantity = 2, UnitPrice = 100 })
        });

    var handler = new CreateOrderHandler(_repositoryMock.Object);

    // Act
    var result = await handler.Handle(command, CancellationToken.None);

    // Assert
    result.IsSuccess.Should().BeTrue();
    result.Value.Should().NotBeEmpty();
    _repositoryMock.Verify(r => r.AddAsync(It.IsAny<Order>(), It.IsAny<CancellationToken>()), Times.Once);
}
```

### Naming Conventions
```csharp
[Fact]
public void OrderService_CreateOrder_WithValidData_ReturnsSuccess()
{
    // Method_Name_Scenario_ExpectedResult
}

[Theory]
[InlineData(0, 0, 0)]
[InlineData(1, 2, 2)]
[InlineData(5, 3, 15)]
public void OrderItem_Subtotal_CalculatesCorrectly(int quantity, decimal price, decimal expected)
{
    // Parameterized test
}
```

### Test Doubles

```csharp
// Mock creation
var repositoryMock = new Mock<IOrderRepository>();
var emailServiceMock = new Mock<IEmailService>();

// Configure behavior
repositoryMock
    .Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
    .ReturnsAsync((Guid id, CancellationToken ct) => new Order(id));

// Strict vs Loose mocks
var looseMock = new Mock<IEmailService>(); // Returns default values
var strictMock = new Mock<IEmailService>(MockBehavior.Strict); // Throws on unexpected calls
```

### AutoMoq
```csharp
// With AutoMoq
public class OrderServiceTests
{
    private readonly Mock<IOrderRepository> _repositoryMock;
    private readonly OrderService _service;

    public OrderServiceTests()
    {
        _repositoryMock = new Mock<IOrderRepository>();
        _service = new OrderService(_repositoryMock.Object);
    }
}

// Using AutoFixture with Moq
[Theory, AutoMoqData]
public void CreateOrder_WithValidCommand_CallsRepository(
    [Frozen] Mock<IOrderRepository> repositoryMock,
    CreateOrderCommandHandler handler,
    CreateOrderCommand command)
{
    // Act
    var result = handler.Handle(command);

    // Assert
    repositoryMock.Verify(r => r.AddAsync(It.IsAny<Order>(), It.IsAny<CancellationToken>()), Times.Once);
}
```

### FluentAssertions
```csharp
using FluentAssertions;

// Simple assertions
result.IsSuccess.Should().BeTrue();
result.Value.Should().NotBeNull();
result.Value.Id.Should().Be(expectedId);

// Collections
orders.Should().HaveCount(3);
orders.Should().ContainSingle(o => o.Status == OrderStatus.Pending);
orders.Should().BeInAscendingOrder(o => o.CreatedDate);
orders.Select(o => o.Total).Should().OnlyContain(t => t > 0);

// Exceptions
Action act = () => order.AddItem(null!);
act.Should().Throw<ArgumentNullException>()
   .WithParameterName("product");

// Events
Action act = () => order.Confirm();
act.Should().Raise("OrderConfirmedEvent")
   .WithSender(order);
```

### Test Data Builders
```csharp
public class OrderBuilder
{
    private Guid _id = Guid.NewGuid();
    private Guid _customerId = Guid.NewGuid();
    private OrderStatus _status = OrderStatus.Draft;
    private readonly List<OrderItem> _items = new();

    public OrderBuilder WithId(Guid id)
    {
        _id = id;
        return this;
    }

    public OrderBuilder WithCustomer(Guid customerId)
    {
        _customerId = customerId;
        return this;
    }

    public OrderBuilder AddItem(Product product, int quantity = 1)
    {
        _items.Add(OrderItem.Create(product, quantity));
        return this;
    }

    public Order Build()
    {
        var order = new Order(_id, _customerId);
        foreach (var item in _items)
            order.AddItem(item);
        if (_status != OrderStatus.Draft)
            order.SetStatus(_status);
        return order;
    }
}

// Usage in tests
var order = new OrderBuilder()
    .WithCustomer(customerId)
    .AddItem(_products[0], 2)
    .AddItem(_products[1], 1)
    .Build();
```

## Integration Testing

### Database Setup
```csharp
public class DatabaseFixture : IDisposable
{
    public ApplicationDbContext Context { get; }

    public DatabaseFixture()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        Context = new ApplicationDbContext(options);
        SeedData();
    }

    private void SeedData()
    {
        Context.Customers.Add(_testCustomer);
        Context.SaveChanges();
    }

    public void Dispose() => Context.Dispose();
}

public class OrderRepositoryTests : IClassFixture<DatabaseFixture>
{
    private readonly DatabaseFixture _fixture;

    public OrderRepositoryTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task GetById_WithExistingOrder_ReturnsOrder()
    {
        // Arrange
        var repository = new OrderRepository(_fixture.Context);

        // Act
        var result = await repository.GetByIdAsync(_fixture.TestOrder.Id);

        // Assert
        result.Should().NotBeNull();
        result!.CustomerId.Should().Be(_fixture.TestOrder.CustomerId);
    }
}
```

### TestContainers
```csharp
public class TestcontainersFixture : IAsyncLifetime
{
    public MsSqlTestcontainer Container { get; }

    public TestcontainersFixture()
    {
        Container = new ContainerBuilder<MsSqlTestcontainer>()
            .WithDatabase(new MsSqlBuilder())
            .Build();
    }

    public async Task InitializeAsync()
    {
        await Container.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await Container.DisposeAsync();
    }
}

public class OrderRepositoryTests : IClassFixture<TestcontainersFixture>
{
    private readonly ApplicationDbContext _context;

    public OrderRepositoryTests(TestcontainersFixture fixture)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(fixture.Container.ConnectionString)
            .Options;

        _context = new ApplicationDbContext(options);
    }
}
```

### WebApplicationFactory (ASP.NET Core)
```csharp
public class WebApiFixture : WebApplicationFactory<IApiMarker>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            // Remove real DB
            var descriptor = services.SingleOrDefault(
                d => d.ServiceType == typeof(DbContextOptions<AppDbContext>));
            if (descriptor != null)
                services.Remove(descriptor);

            // Add test DB
            services.AddDbContext<AppDbContext>(options =>
                options.UseInMemoryDatabase("TestDb"));
        });
    }
}

public class OrdersControllerTests : IClassFixture<WebApiFixture>
{
    private readonly HttpClient _client;
    private readonly WebApiFixture _factory;

    public OrdersControllerTests(WebApiFixture factory)
    {
        _factory = factory;
        _client = _factory.CreateClient();
    }

    [Fact]
    public async Task CreateOrder_WithValidData_ReturnsCreated()
    {
        var command = new { CustomerId = Guid.NewGuid(), Items = new[] { new { ProductId = 1, Quantity = 2 } } };

        var response = await _client.PostAsJsonAsync("/api/orders", command);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
    }
}
```

## E2E Testing

### Playwright
```csharp
[Fact]
public async Task CreateOrder_Flow_CompletesSuccessfully()
{
    // Arrange
    var playwright = await Playwright.CreateAsync();
    var browser = await playwright.Chromium.LaunchAsync();
    var page = await browser.NewPageAsync();

    // Act
    await page.GotoAsync("https://localhost:5001/orders/new");

    await page.FillAsync("#customer-email", "test@example.com");
    await page.SelectOptionAsync("#product", "1");
    await page.FillAsync("#quantity", "2");
    await page.ClickAsync("#submit-order");

    // Assert
    await page.WaitForSelectorAsync(".order-confirmation");
    var confirmationText = await page.TextContentAsync(".order-id");
    confirmationText.Should().NotBeNullOrEmpty();
}
```

## Testing Patterns

### Test Domain Logic
```csharp
[Fact]
public void Order_AddItem_WithValidProduct_UpdatesTotal()
{
    // Arrange
    var order = new OrderBuilder().Build();
    var product = new ProductBuilder().WithPrice(100).Build();

    // Act
    order.AddItem(product, 2);

    // Assert
    order.TotalAmount.Should().Be(200);
    order.Items.Should().HaveCount(1);
}

[Fact]
public void Order_AddItem_WhenConfirmed_ThrowsException()
{
    // Arrange
    var order = new OrderBuilder()
        .WithStatus(OrderStatus.Confirmed)
        .Build();
    var product = new ProductBuilder().Build();

    // Act
    Action act = () => order.AddItem(product, 1);

    // Assert
    act.Should().Throw<InvalidOperationException>()
       .WithMessage("*cannot add*");
}
```

### Test Use Cases
```csharp
[Fact]
public async Task CreateOrderHandler_WithoutInventory_ReturnFailure()
{
    // Arrange
    var command = new CreateOrderCommand(customerId, items);
    _inventoryServiceMock
        .Setup(x => x.CheckAvailabilityAsync(It.IsAny<List<OrderItemData>>(), It.IsAny<CancellationToken>()))
        .ReturnsAsync((false, new List<string> { "Product 1 out of stock" }));

    // Act
    var result = await _handler.Handle(command, CancellationToken.None);

    // Assert
    result.IsFailure.Should().BeTrue();
    result.Error.Should().BeOfType<InventoryError>();
}
```

### Test Edge Cases
```csharp
[Theory]
[InlineData(0, "quantity must be positive")]
[InlineData(-1, "quantity must be positive")]
[InlineData(10001, "quantity exceeds maximum")]
public void CreateOrderCommand_InvalidQuantity_ReturnsValidationError(int quantity, string expectedMessage)
{
    // Arrange & Act
    var command = new CreateOrderCommand(customerId, quantity);
    var validationResult = new CreateOrderCommandValidator().Validate(command);

    // Assert
    validationResult.IsValid.Should().BeFalse();
    validationResult.Errors.Should().Contain(e => e.ErrorMessage.Contains(expectedMessage));
}
```

## Mocking Guidelines

### What to Mock
- External services (HTTP, Database)
- File system
- Email service
- Date/time (via IDateTimeProvider)

### What NOT to Mock
- Domain entities (test directly)
- Value objects (test equality)
- Simple DTOs
- Configuration

### Moq Syntax
```csharp
// Returns
mock.Setup(x => x.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
    .ReturnsAsync(new Order());

// Throws
mock.Setup(x => x.ProcessAsync(It.IsAny<PaymentData>(), It.IsAny<CancellationToken>()))
    .ThrowsAsync(new PaymentDeclinedException());

// Callback
var capturedOrders = new List<Order>();
mock.Setup(x => x.AddAsync(It.IsAny<Order>(), It.IsAny<CancellationToken>()))
    .Callback<Order, CancellationToken>((o, ct) => capturedOrders.Add(o))
    .Returns(Task.CompletedTask);

// Sequence
var callCount = 0;
mock.Setup(x => x.UpdateAsync(It.IsAny<Order>(), It.IsAny<CancellationToken>()))
    .Returns(() =>
    {
        callCount++;
        return callCount == 1 ? Task.CompletedTask : throw new Exception("Called twice");
    });

// Verification
mock.Verify(x => x.AddAsync(It.IsAny<Order>(), It.IsAny<CancellationToken>()), Times.Once);
mock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
```

## Coverage

### Coverlet
```bash
dotnet test /p:CollectCoverage=true /p:CoverletOutputFormat=opencover
```

### Minimum Coverage (guideline, not target)
```csharp
// .coveragerc
[run]
branch = true
partial_after_v_hit = true

[report]
exclude = [*]Migrations*
exclude = [*]AssemblyInfo*
exclude = [*]Program.cs
```

## Continuous Testing

### Watch Tests
```bash
dotnet watch test
```

### Parallel Tests
```xml
<!-- xunit.runner.json -->
{
  "parallelizeTestCollection": true,
  "maxParallelThreads": 4
}
```

## Testing Anti-Patterns

### Don't Test Implementation Details
```csharp
// Bad
var handler = new CreateOrderHandler(repository);
var field = typeof(CreateOrderHandler).GetField("_unitOfWork",
    BindingFlags.NonPublic | BindingFlags.Instance);
var unitOfWork = field.GetValue(handler);

// Good
var result = await handler.Handle(command, ct);
result.IsSuccess.Should().BeTrue();
```

### Don't Share State Between Tests
```csharp
// Bad
public class OrderServiceTests : IDisposable
{
    private readonly Order _order = new Order(); // Shared state!

    [Fact]
    public void Test1() => _order.AddItem(product1, 1);

    [Fact]
    public void Test2() => _order.AddItem(product2, 1); // Depends on Test1!
}

// Good
[Fact]
public void Test1()
{
    var order = new Order(); // Fresh instance per test
    order.AddItem(product1, 1);
    order.Items.Should().HaveCount(1);
}
```

### Don't Write Brittle Tests
```csharp
// Bad
var json = await response.Content.ReadAsStringAsync();
Assert.Contains("\"id\":\"1\"", json); // Brittle string matching

// Good
var dto = await response.Content.ReadFromJsonAsync<OrderDto>();
dto.Id.Should().Be(1);
```

## Best Practices Summary

1. **Test behavior, not implementation**
2. **Use descriptive test names**
3. **Follow AAA pattern**
4. **Test edge cases and errors**
5. **Don't share state between tests**
6. **Use test data builders**
7. **Favor integration tests for DB code**
8. **Mock external dependencies**
9. **Keep tests fast (<100ms)**
10. **Review test coverage but don't chase 100%**