using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SportsReservationAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddAnnouncementDeliveryActivationHandled : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ActivationHandled",
                table: "AnnouncementDeliveries",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Addresses already sent before this column existed count as handled, so an
            // announcement in progress sends no activation email to them afterwards.
            migrationBuilder.Sql("UPDATE [AnnouncementDeliveries] SET [ActivationHandled] = 1 WHERE [Sent] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ActivationHandled",
                table: "AnnouncementDeliveries");
        }
    }
}
