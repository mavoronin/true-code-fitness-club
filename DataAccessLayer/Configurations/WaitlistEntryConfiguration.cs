using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataAccessLayer.Configurations;

public class WaitlistEntryConfiguration : IEntityTypeConfiguration<WaitlistEntry>
{
    public void Configure(EntityTypeBuilder<WaitlistEntry> builder)
    {
        builder.ToTable("waitlist_entries", table =>
        {
            table.HasCheckConstraint("ck_waitlist_seats", "seats > 0");
            table.HasCheckConstraint("ck_waitlist_status",
                "status IN ('waiting', 'promoted', 'cancelled', 'rejected', 'expired', 'class-cancelled')");
            table.HasCheckConstraint("ck_waitlist_promotion", "(status = 'promoted') = (enrollment_id IS NOT NULL)");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.ClassId).HasColumnName("class_id");
        builder.Property(x => x.UserId).HasColumnName("user_id");
        builder.Property(x => x.Seats).HasColumnName("seats");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.Status).HasColumnName("status").IsRequired();
        builder.Property(x => x.EnrollmentId).HasColumnName("enrollment_id");

        builder.HasOne<Class>().WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);

        // решение: составная ссылка запрещает связать заявку с бронью другого клиента или занятия.
        builder.HasOne(x => x.Enrollment)
            .WithOne()
            .HasForeignKey<WaitlistEntry>(x => new { x.EnrollmentId, x.ClassId, x.UserId })
            .HasPrincipalKey<Enrollment>(x => new { x.Id, x.ClassId, x.UserId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.EnrollmentId, x.ClassId, x.UserId })
            .IsUnique().HasFilter("enrollment_id IS NOT NULL");
        builder.HasIndex(x => new { x.ClassId, x.UserId })
            .IsUnique().HasFilter("status = 'waiting'");
        builder.HasIndex(x => new { x.ClassId, x.CreatedAt, x.Id })
            .HasFilter("status = 'waiting'");
    }
}
