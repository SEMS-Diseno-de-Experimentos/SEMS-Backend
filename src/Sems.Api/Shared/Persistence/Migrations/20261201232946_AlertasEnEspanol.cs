using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sems.Api.Shared.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AlertasEnEspanol : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MessageEs",
                table: "al_alerts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TitleEs",
                table: "al_alerts",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MessageEs",
                table: "al_alerts");

            migrationBuilder.DropColumn(
                name: "TitleEs",
                table: "al_alerts");
        }
    }
}
