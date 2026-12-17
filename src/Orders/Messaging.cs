using System.Text.Json;
using System.Text;
using RabbitMQ.Client;
using Npgsql;
namespace Orders;
internal static class Broker
{
    public const string Queue = "orders.created";
    public static IConnection Connect(IConfiguration config) => new ConnectionFactory
    {
        Uri = new Uri(config["RabbitMq"] ?? "amqp://guest:guest@localhost:5672/"),
        AutomaticRecoveryEnabled = false
    }.CreateConnection();
    public static void Declare(IModel channel)
    {
        channel.ExchangeDeclare("orders.dead", "direct", true);
        channel.QueueDeclare("orders.failed", true, false, false);
        channel.QueueBind("orders.failed","orders.dead","failed");
        channel.QueueDeclare(Queue,true,false,false,new Dictionary<string,object>{{"x-dead-letter-exchange","orders.dead"},{"x-dead-letter-routing-key","failed"}});
    }
}
public sealed class OutboxPublisher(NpgsqlDataSource source, IConfiguration config, ILogger<OutboxPublisher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Do not block host startup on the first broker connection.
        await Task.Yield();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var connection = Broker.Connect(config);
                using var channel = connection.CreateModel();
                Broker.Declare(channel); channel.ConfirmSelect();
                while (!ct.IsCancellationRequested)
                {
                    await using var conn = await source.OpenConnectionAsync(ct);
                    await using var tx = await conn.BeginTransactionAsync(ct);
                    await using var select = new NpgsqlCommand("SELECT id,payload::text FROM outbox WHERE published_at IS NULL ORDER BY created_at LIMIT 1 FOR UPDATE SKIP LOCKED",conn,tx);
                    await using var reader = await select.ExecuteReaderAsync(ct);
                    if (!await reader.ReadAsync(ct))
                    {
                        await reader.CloseAsync(); await tx.CommitAsync(ct); await Task.Delay(500,ct); continue;
                    }
                    var id = reader.GetGuid(0); var payload = reader.GetString(1); await reader.CloseAsync();
                    var props = channel.CreateBasicProperties(); props.Persistent=true; props.MessageId=id.ToString(); props.ContentType="application/json";
                    channel.BasicPublish("",Broker.Queue,props,Encoding.UTF8.GetBytes(payload));
                    channel.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));
                    await using var mark = new NpgsqlCommand("UPDATE outbox SET published_at=now() WHERE id=$1",conn,tx);
                    mark.Parameters.Add(new NpgsqlParameter { Value = id }); await mark.ExecuteNonQueryAsync(ct); await tx.CommitAsync(ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex,"Publisher unavailable; retrying"); await Task.Delay(2000,ct); }
        }
    }
}
public sealed class OrderConsumer(NpgsqlDataSource source,IConfiguration config,ILogger<OrderConsumer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var connection = Broker.Connect(config); using var channel = connection.CreateModel(); Broker.Declare(channel);
                while (!ct.IsCancellationRequested)
                {
                    var delivery = channel.BasicGet(Broker.Queue,false);
                    if (delivery is null) { await Task.Delay(300,ct); continue; }
                    OrderCreated? order;
                    try { order=JsonSerializer.Deserialize<OrderCreated>(delivery.Body.Span); }
                    catch (JsonException) { channel.BasicReject(delivery.DeliveryTag,false); continue; }
                    if (order is null || order.Id == Guid.Empty) { channel.BasicReject(delivery.DeliveryTag,false); continue; }
                    // A repeated delivery has no further effect: update a terminal state only once.
                    await using var cmd = source.CreateCommand("UPDATE orders SET status='processed' WHERE id=$1 AND status='accepted'");
                    cmd.Parameters.Add(new NpgsqlParameter { Value = order.Id }); await cmd.ExecuteNonQueryAsync(ct);
                    channel.BasicAck(delivery.DeliveryTag,false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex,"Consumer unavailable; retrying"); await Task.Delay(2000,ct); }
        }
    }
}
