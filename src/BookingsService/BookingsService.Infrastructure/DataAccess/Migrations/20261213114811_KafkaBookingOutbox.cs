using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace BookingsService.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class KafkaBookingOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "booking_outbox",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    occurred_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_booking_outbox", x => x.id);
                });

            migrationBuilder.Sql("""
                INSERT INTO booking_outbox (booking_id, event_id, user_id, status, occurred_at)
                SELECT id, event_id, user_id, status, COALESCE(processed_at, created_at)
                FROM bookings
                WHERE release_pending AND status = 'Cancelled'
                ORDER BY processed_at, id
                """);

            migrationBuilder.DropIndex(
                name: "IX_bookings_release_pending",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "release_pending",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "reservation_failure",
                table: "bookings");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "release_pending",
                table: "bookings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "reservation_failure",
                table: "bookings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE bookings AS booking
                SET release_pending = true
                FROM booking_outbox AS message
                WHERE message.booking_id = booking.id AND message.status = 'Cancelled' AND booking.status = 'Cancelled'
                """);

            migrationBuilder.Sql("""
                UPDATE bookings AS booking
                SET status = 'Pending', processed_at = NULL
                FROM booking_outbox AS message
                WHERE message.booking_id = booking.id AND message.status = 'Confirmed' AND booking.status = 'Confirmed'
                """);

            migrationBuilder.DropTable(
                name: "booking_outbox");

            migrationBuilder.CreateIndex(
                name: "IX_bookings_release_pending",
                table: "bookings",
                column: "release_pending",
                filter: "release_pending");
        }
    }
}
