using System.Text.Json;
using Npgsql;
using StackExchange.Redis;
using Orders;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(configuration.GetConnectionString("Postgres") ?? throw new InvalidOperationException("Postgres is required")));
builder.Services.AddSingleton<ConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(configuration["Redis"] ?? "localhost:6379,abortConnect=false"));
builder.Services.AddSingleton<OrderRepository>();
var worker = configuration["Mode"] == "worker";
if (worker) builder.Services.AddHostedService<OrderConsumer>();
else builder.Services.AddHostedService<OutboxPublisher>();
var app = builder.Build();
app.MapGet("/health", () => Results.Ok(new { status = "running", mode = worker ? "worker" : "api" }));
if (!worker)
{
    app.MapPost("/orders", async (CreateOrder input, HttpRequest request, OrderRepository repository, CancellationToken ct) =>
    {
        var key = request.Headers["Idempotency-Key"].ToString().Trim();
        if (OrderRules.Validate(input, key) is { } error) return Results.BadRequest(new { error });
        var (order, conflict) = await repository.Create(input, key, ct);
        if (conflict) return Results.Conflict(new { error = "Idempotency key already used for a different order" });
        return Results.Accepted($"/orders/{order.Id}", order);
    });
    app.MapGet("/orders/{id:guid}", async (Guid id, OrderRepository repository, ConnectionMultiplexer redis, CancellationToken ct) =>
    {
        var key = $"order:{id}";
        var cache = redis.GetDatabase();
        try
        {
            var cached = await cache.StringGetAsync(key);
            if (cached.HasValue) return Results.Ok(JsonSerializer.Deserialize<OrderView>(cached.ToString()));
        }
        catch (RedisException) { /* Cache failure does not affect the source of truth. */ }
        var order = await repository.Get(id, ct);
        if (order is null) return Results.NotFound();
        // Only terminal, immutable state is cached.
        if (order.Status == "processed")
            try { await cache.StringSetAsync(key, JsonSerializer.Serialize(order), TimeSpan.FromMinutes(5)); }
            catch (RedisException) { }
        return Results.Ok(order);
    });
}
app.Run();
