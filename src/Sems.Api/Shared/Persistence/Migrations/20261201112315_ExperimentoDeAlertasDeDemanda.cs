using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sems.Api.Shared.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ExperimentoDeAlertasDeDemanda : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "al_demand_episodes",
                columns: table => new
                {
                    EpisodeId = table.Column<Guid>(type: "uuid", nullable: false),
                    SiteId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    DemandRuleId = table.Column<Guid>(type: "uuid", nullable: false),
                    Arm = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ThresholdKw = table.Column<double>(type: "double precision", nullable: false),
                    ContractedKw = table.Column<double>(type: "double precision", nullable: false),
                    StartKw = table.Column<double>(type: "double precision", nullable: false),
                    PeakKw = table.Column<double>(type: "double precision", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastReadingAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AlertId = table.Column<Guid>(type: "uuid", nullable: true),
                    AlertSentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    AlertChannel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    AlertOpenedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RecoveredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ConsecutiveBelow = table.Column<int>(type: "integer", nullable: false),
                    ClosedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Excluded = table.Column<bool>(type: "boolean", nullable: false),
                    ExclusionReason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    SuppressionRecorded = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_al_demand_episodes", x => x.EpisodeId);
                });

            migrationBuilder.CreateTable(
                name: "al_experiment_enrollments",
                columns: table => new
                {
                    SiteId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConsentedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConsentedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    WithdrawnAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_al_experiment_enrollments", x => x.SiteId);
                });

            migrationBuilder.CreateTable(
                name: "an_product_events",
                columns: table => new
                {
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    SiteId = table.Column<Guid>(type: "uuid", nullable: true),
                    PropertiesJson = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_an_product_events", x => x.EventId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_al_demand_episodes_Arm_StartedAt",
                table: "al_demand_episodes",
                columns: new[] { "Arm", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_al_demand_episodes_DemandRuleId_ClosedAt",
                table: "al_demand_episodes",
                columns: new[] { "DemandRuleId", "ClosedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_al_demand_episodes_SiteId",
                table: "al_demand_episodes",
                column: "SiteId");

            migrationBuilder.CreateIndex(
                name: "IX_an_product_events_Name_OccurredAt",
                table: "an_product_events",
                columns: new[] { "Name", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_an_product_events_SiteId",
                table: "an_product_events",
                column: "SiteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "al_demand_episodes");

            migrationBuilder.DropTable(
                name: "al_experiment_enrollments");

            migrationBuilder.DropTable(
                name: "an_product_events");
        }
    }
}
