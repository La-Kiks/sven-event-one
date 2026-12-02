using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SportsReservationAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddAnnouncementActivationLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Announcements started before this option never included the link.
            migrationBuilder.AddColumn<bool>(
                name: "IncludeActivationLink",
                table: "Announcements",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IncludeActivationLink",
                table: "Announcements");
        }
    }
}
