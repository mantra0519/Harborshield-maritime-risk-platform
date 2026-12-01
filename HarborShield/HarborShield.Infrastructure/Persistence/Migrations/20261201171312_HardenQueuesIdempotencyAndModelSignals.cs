using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HarborShield.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HardenQueuesIdempotencyAndModelSignals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM idempotency_records;");

            migrationBuilder.DropIndex(
                name: "IX_risk_cases_Status",
                table: "risk_cases");

            migrationBuilder.DropIndex(
                name: "IX_idempotency_records_Key_Path",
                table: "idempotency_records");

            migrationBuilder.AlterColumn<string>(
                name: "LastError",
                table: "webhook_deliveries",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeadLetteredAt",
                table: "webhook_deliveries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextAttemptAt",
                table: "webhook_deliveries",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "DeclaredType",
                table: "vessels",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Mmsi",
                table: "vessels",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModelVersion",
                table: "risk_cases",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "risk_cases",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Rule");

            migrationBuilder.AlterColumn<int>(
                name: "ResponseStatusCode",
                table: "idempotency_records",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<string>(
                name: "ResponseBody",
                table: "idempotency_records",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "jsonb");

            migrationBuilder.AddColumn<string>(
                name: "ClientId",
                table: "idempotency_records",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ExpiresAt",
                table: "idempotency_records",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "Method",
                table: "idempotency_records",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "RequestHash",
                table: "idempotency_records",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "idempotency_records",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_webhook_deliveries_due",
                table: "webhook_deliveries",
                column: "NextAttemptAt",
                filter: "\"Status\" = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_vessels_Mmsi",
                table: "vessels",
                column: "Mmsi",
                unique: true,
                filter: "\"Mmsi\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_risk_cases_Status_CreatedAt",
                table: "risk_cases",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_idempotency_records_ClientId_Key",
                table: "idempotency_records",
                columns: new[] { "ClientId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_idempotency_records_ExpiresAt",
                table: "idempotency_records",
                column: "ExpiresAt");

            migrationBuilder.Sql("""
                UPDATE webhook_deliveries SET "Status" = 'DeadLettered', "DeadLetteredAt" = now() WHERE "Status" = 'Failed';
                UPDATE webhook_deliveries SET "NextAttemptAt" = "CreatedAt";
                UPDATE risk_cases SET "Source" = 'Rule' WHERE "Source" = '';

                CREATE OR REPLACE FUNCTION hs_notify_work() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    PERFORM pg_notify(TG_ARGV[0], '');
                    RETURN NULL;
                END;
                $$;

                CREATE TRIGGER trg_positions_notify AFTER INSERT ON vessel_position_events
                    FOR EACH STATEMENT EXECUTE FUNCTION hs_notify_work('hs_positions');
                CREATE TRIGGER trg_vessels_notify AFTER INSERT ON vessels
                    FOR EACH STATEMENT EXECUTE FUNCTION hs_notify_work('hs_vessels');
                CREATE TRIGGER trg_risk_cases_notify AFTER INSERT ON risk_cases
                    FOR EACH STATEMENT EXECUTE FUNCTION hs_notify_work('hs_risk_cases');
                CREATE TRIGGER trg_webhooks_notify AFTER INSERT OR UPDATE OF "Status" ON webhook_deliveries
                    FOR EACH STATEMENT EXECUTE FUNCTION hs_notify_work('hs_webhooks');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_positions_notify ON vessel_position_events;
                DROP TRIGGER IF EXISTS trg_vessels_notify ON vessels;
                DROP TRIGGER IF EXISTS trg_risk_cases_notify ON risk_cases;
                DROP TRIGGER IF EXISTS trg_webhooks_notify ON webhook_deliveries;
                DROP FUNCTION IF EXISTS hs_notify_work();
                """);

            migrationBuilder.DropIndex(
                name: "IX_webhook_deliveries_due",
                table: "webhook_deliveries");

            migrationBuilder.DropIndex(
                name: "IX_vessels_Mmsi",
                table: "vessels");

            migrationBuilder.DropIndex(
                name: "IX_risk_cases_Status_CreatedAt",
                table: "risk_cases");

            migrationBuilder.DropIndex(
                name: "IX_idempotency_records_ClientId_Key",
                table: "idempotency_records");

            migrationBuilder.DropIndex(
                name: "IX_idempotency_records_ExpiresAt",
                table: "idempotency_records");

            migrationBuilder.DropColumn(
                name: "DeadLetteredAt",
                table: "webhook_deliveries");

            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                table: "webhook_deliveries");

            migrationBuilder.DropColumn(
                name: "DeclaredType",
                table: "vessels");

            migrationBuilder.DropColumn(
                name: "Mmsi",
                table: "vessels");

            migrationBuilder.DropColumn(
                name: "ModelVersion",
                table: "risk_cases");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "risk_cases");

            migrationBuilder.DropColumn(
                name: "ClientId",
                table: "idempotency_records");

            migrationBuilder.DropColumn(
                name: "ExpiresAt",
                table: "idempotency_records");

            migrationBuilder.DropColumn(
                name: "Method",
                table: "idempotency_records");

            migrationBuilder.DropColumn(
                name: "RequestHash",
                table: "idempotency_records");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "idempotency_records");

            migrationBuilder.AlterColumn<string>(
                name: "LastError",
                table: "webhook_deliveries",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "ResponseStatusCode",
                table: "idempotency_records",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ResponseBody",
                table: "idempotency_records",
                type: "jsonb",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_risk_cases_Status",
                table: "risk_cases",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_idempotency_records_Key_Path",
                table: "idempotency_records",
                columns: new[] { "Key", "Path" },
                unique: true);
        }
    }
}
