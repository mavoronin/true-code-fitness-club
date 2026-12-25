using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataAccessLayer.Configurations;

public class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("idempotency_records", table =>
        {
            table.HasCheckConstraint("ck_idempotency_hashes",
                "octet_length(key_hash) = 32 AND octet_length(request_hash) = 32");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.UserId).HasColumnName("user_id");
        builder.Property(x => x.Operation).HasColumnName("operation").IsRequired();
        builder.Property(x => x.KeyHash).HasColumnName("key_hash").HasColumnType("bytea").IsRequired();
        builder.Property(x => x.RequestHash).HasColumnName("request_hash").HasColumnType("bytea").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.ResponseJson).HasColumnName("response_json").HasColumnType("jsonb");

        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.UserId, x.Operation, x.KeyHash, x.RequestHash })
            .HasDatabaseName("ux_idempotency_request").IsUnique();
    }
}
