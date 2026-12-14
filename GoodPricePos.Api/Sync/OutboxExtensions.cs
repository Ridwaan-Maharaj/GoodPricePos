using System.Text.Json;
using GoodPricePos.Api.Data;

namespace GoodPricePos.Api.Sync;

public static class OutboxExtensions
{
    public static void EnqueueUpsert<T>(this AppDbContext db, string entityType, string entityId, T payload)
    {
        db.SyncOutbox.Add(new SyncOutboxItem
        {
            EntityType = entityType,
            EntityId = entityId,
            Operation = "Upsert",
            PayloadJson = JsonSerializer.Serialize(payload),
            CreatedUtc = DateTime.UtcNow
        });
    }
}