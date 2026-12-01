using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sems.Api.Shared.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MetasPorDispositivo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "em_device_goals",
                columns: table => new
                {
                    DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserGoalId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonthlyGoalKwh = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_em_device_goals", x => new { x.UserGoalId, x.DeviceId });
                    table.ForeignKey(
                        name: "FK_em_device_goals_em_user_goals_UserGoalId",
                        column: x => x.UserGoalId,
                        principalTable: "em_user_goals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "em_device_goals");
        }
    }
}
