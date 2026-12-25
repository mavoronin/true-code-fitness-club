using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DataAccessLayer.Migrations
{
    /// <inheritdoc />
    public partial class BookingAndWaitlist : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "refunded_visits",
                table: "enrollments",
                type: "integer",
                nullable: true);

            // решение: для старых отмен известен только текущий признак отмены клубом. Остатки сохраняем.
            migrationBuilder.Sql("""
                UPDATE enrollments AS e
                SET refunded_visits = CASE
                    WHEN c.is_cancelled OR e.cancelled_at <= c.starts_at - interval '2 hours' THEN e.seats
                    ELSE 0
                END
                FROM classes AS c
                WHERE e.class_id = c.id AND e.status = 'cancelled'
                """);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_enrollments_id_class_id_user_id",
                table: "enrollments",
                columns: new[] { "id", "class_id", "user_id" });

            migrationBuilder.CreateTable(
                name: "idempotency_records",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    operation = table.Column<string>(type: "text", nullable: false),
                    key_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    request_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    response_json = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_idempotency_records", x => x.id);
                    table.CheckConstraint("ck_idempotency_hashes", "octet_length(key_hash) = 32 AND octet_length(request_hash) = 32");
                    table.ForeignKey(
                        name: "FK_idempotency_records_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "waitlist_entries",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    class_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    seats = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    enrollment_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_waitlist_entries", x => x.id);
                    table.CheckConstraint("ck_waitlist_promotion", "(status = 'promoted') = (enrollment_id IS NOT NULL)");
                    table.CheckConstraint("ck_waitlist_seats", "seats > 0");
                    table.CheckConstraint("ck_waitlist_status", "status IN ('waiting', 'promoted', 'cancelled', 'rejected', 'expired', 'class-cancelled')");
                    table.ForeignKey(
                        name: "FK_waitlist_entries_classes_class_id",
                        column: x => x.class_id,
                        principalTable: "classes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_waitlist_entries_enrollments_enrollment_id_class_id_user_id",
                        columns: x => new { x.enrollment_id, x.class_id, x.user_id },
                        principalTable: "enrollments",
                        principalColumns: new[] { "id", "class_id", "user_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_waitlist_entries_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_passes_balance",
                table: "passes",
                sql: "remaining_visits >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_enrollments_class_id_user_id",
                table: "enrollments",
                columns: new[] { "class_id", "user_id" },
                filter: "status = 'active'")
                .Annotation("Npgsql:IndexInclude", new[] { "seats" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_enrollments_refund",
                table: "enrollments",
                sql: "(status = 'active' AND cancelled_at IS NULL AND refunded_visits IS NULL) OR (status = 'cancelled' AND cancelled_at IS NOT NULL AND refunded_visits IS NOT NULL AND refunded_visits IN (0, seats))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_enrollments_seats",
                table: "enrollments",
                sql: "seats > 0");

            migrationBuilder.CreateIndex(
                name: "IX_classes_room_id_starts_at_id",
                table: "classes",
                columns: new[] { "room_id", "starts_at", "id" },
                filter: "NOT is_cancelled");

            migrationBuilder.CreateIndex(
                name: "IX_classes_starts_at_id",
                table: "classes",
                columns: new[] { "starts_at", "id" },
                filter: "NOT is_cancelled");

            migrationBuilder.CreateIndex(
                name: "ux_idempotency_request",
                table: "idempotency_records",
                columns: new[] { "user_id", "operation", "key_hash", "request_hash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_waitlist_entries_class_id_created_at_id",
                table: "waitlist_entries",
                columns: new[] { "class_id", "created_at", "id" },
                filter: "status = 'waiting'");

            migrationBuilder.CreateIndex(
                name: "IX_waitlist_entries_class_id_user_id",
                table: "waitlist_entries",
                columns: new[] { "class_id", "user_id" },
                unique: true,
                filter: "status = 'waiting'");

            migrationBuilder.CreateIndex(
                name: "IX_waitlist_entries_enrollment_id_class_id_user_id",
                table: "waitlist_entries",
                columns: new[] { "enrollment_id", "class_id", "user_id" },
                unique: true,
                filter: "enrollment_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_waitlist_entries_user_id",
                table: "waitlist_entries",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "idempotency_records");

            migrationBuilder.DropTable(
                name: "waitlist_entries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_passes_balance",
                table: "passes");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_enrollments_id_class_id_user_id",
                table: "enrollments");

            migrationBuilder.DropIndex(
                name: "IX_enrollments_class_id_user_id",
                table: "enrollments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_enrollments_refund",
                table: "enrollments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_enrollments_seats",
                table: "enrollments");

            migrationBuilder.DropIndex(
                name: "IX_classes_room_id_starts_at_id",
                table: "classes");

            migrationBuilder.DropIndex(
                name: "IX_classes_starts_at_id",
                table: "classes");

            migrationBuilder.DropColumn(
                name: "refunded_visits",
                table: "enrollments");
        }
    }
}
