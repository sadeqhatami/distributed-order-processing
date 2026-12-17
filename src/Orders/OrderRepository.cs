using Npgsql;
using System.Text.Json;
namespace Orders;
public sealed class OrderRepository(NpgsqlDataSource source)
{
    public async Task<(OrderView Order, bool Conflict)> Create(CreateOrder input, string key, CancellationToken ct)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var id = Guid.NewGuid();
        await using var insert = new NpgsqlCommand("INSERT INTO orders(id, request_key, sku, quantity) VALUES ($1,$2,$3,$4) ON CONFLICT(request_key) DO NOTHING RETURNING id", conn, tx);
        insert.Parameters.Add(new NpgsqlParameter { Value = id }); insert.Parameters.Add(new NpgsqlParameter { Value = key }); insert.Parameters.Add(new NpgsqlParameter { Value = input.Sku }); insert.Parameters.Add(new NpgsqlParameter { Value = input.Quantity });
        var created = await insert.ExecuteScalarAsync(ct);
        if (created is null)
        {
            await using var existing = new NpgsqlCommand("SELECT id, sku, quantity, status FROM orders WHERE request_key=$1", conn, tx);
            existing.Parameters.Add(new NpgsqlParameter { Value = key });
            await using var reader = await existing.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) throw new InvalidOperationException("Order not found after conflict");
            var order = Read(reader);
            await reader.CloseAsync(); await tx.CommitAsync(ct);
            return (order, order.Sku != input.Sku || order.Quantity != input.Quantity);
        }
        await using var outbox = new NpgsqlCommand("INSERT INTO outbox(id,payload) VALUES ($1,$2::jsonb)", conn, tx);
        outbox.Parameters.Add(new NpgsqlParameter { Value = id });
        outbox.Parameters.Add(new NpgsqlParameter { Value = JsonSerializer.Serialize(new OrderCreated(id,input.Sku,input.Quantity)) });
        await outbox.ExecuteNonQueryAsync(ct); await tx.CommitAsync(ct);
        return (new OrderView(id,input.Sku,input.Quantity,"accepted"),false);
    }
    public async Task<OrderView?> Get(Guid id, CancellationToken ct)
    {
        await using var cmd = source.CreateCommand("SELECT id, sku, quantity, status FROM orders WHERE id=$1");
        cmd.Parameters.Add(new NpgsqlParameter { Value = id });
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Read(reader) : null;
    }
    private static OrderView Read(NpgsqlDataReader reader) => new(reader.GetGuid(0),reader.GetString(1),reader.GetInt32(2),reader.GetString(3));
}
