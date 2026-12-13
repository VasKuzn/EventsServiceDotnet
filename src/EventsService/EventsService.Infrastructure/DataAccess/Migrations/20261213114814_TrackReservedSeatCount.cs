using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EventsService.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class TrackReservedSeatCount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "seat_count",
                table: "seat_reservations",
                type: "integer",
                nullable: false,
                defaultValue: 1);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "seat_count",
                table: "seat_reservations");
        }
    }
}
