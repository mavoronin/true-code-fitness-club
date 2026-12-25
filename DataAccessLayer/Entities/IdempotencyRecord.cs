using Common.Database.Interfaces;

namespace DataAccessLayer.Entities;

public class IdempotencyRecord : IEntity
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public string Operation { get; set; } = null!;

    public byte[] KeyHash { get; set; } = null!;

    public byte[] RequestHash { get; set; } = null!;

    public DateTime CreatedAt { get; set; }

    public string? ResponseJson { get; set; }
}
