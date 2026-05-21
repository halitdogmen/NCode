using NCode.Metadata.Abstractions.Modules;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

// Metadata system: provider + connection string come from the "Metadata" config section.
builder.Services.AddMetadataFromConfiguration(builder.Configuration);

var app = builder.Build();

// Ensure the metadata store's tables exist before serving requests.
await using (var scope = app.Services.CreateAsyncScope())
{
    var store = scope.ServiceProvider.GetRequiredService<IMetadataStore>();
    await store.EnsureStoreSchemaAsync();
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseAuthorization();

app.MapControllers();

app.Run();
