using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TracePulse.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Teams_traces_and_goals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Demos are temporary, and their data goes along while the tables are still connected.
            migrationBuilder.Sql("delete from users where is_demo;");

            migrationBuilder.DropForeignKey(
                name: "fk_monitors_users_user_id",
                table: "monitors");

            migrationBuilder.DropForeignKey(
                name: "fk_status_pages_users_user_id",
                table: "status_pages");

            migrationBuilder.RenameColumn(
                name: "user_id",
                table: "status_pages",
                newName: "team_id");

            migrationBuilder.RenameIndex(
                name: "ix_status_pages_user_id",
                table: "status_pages",
                newName: "ix_status_pages_team_id");

            migrationBuilder.RenameColumn(
                name: "user_id",
                table: "monitors",
                newName: "team_id");

            migrationBuilder.RenameIndex(
                name: "ix_monitors_user_id",
                table: "monitors",
                newName: "ix_monitors_team_id");

            migrationBuilder.AddColumn<string>(
                name: "role",
                table: "users",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Owner");

            migrationBuilder.AddColumn<Guid>(
                name: "team_id",
                table: "users",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "beat_token",
                table: "monitors",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "collection_id",
                table: "monitors",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "grace_seconds",
                table: "monitors",
                type: "integer",
                nullable: false,
                defaultValue: 300);

            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "monitors",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Http");

            migrationBuilder.AddColumn<DateTime>(
                name: "last_beat_at",
                table: "monitors",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "record_type",
                table: "monitors",
                type: "character varying(5)",
                maxLength: 5,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "service",
                table: "monitors",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "warn_days",
                table: "monitors",
                type: "integer",
                nullable: false,
                defaultValue: 14);

            migrationBuilder.AlterColumn<Guid>(
                name: "monitor_id",
                table: "incidents",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<DateTime>(
                name: "acknowledged_at",
                table: "incidents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "assignee_id",
                table: "incidents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "service",
                table: "incidents",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "team_id",
                table: "incidents",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "trace_id",
                table: "check_results",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "user_id",
                table: "alerts",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "incident_events",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    incident_id = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    step = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    who = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_incident_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_incident_events_incidents_incident_id",
                        column: x => x.incident_id,
                        principalTable: "incidents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "teams",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    webhook_url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    is_demo = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    intake_day = table.Column<DateOnly>(type: "date", nullable: true),
                    intake_count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_teams", x => x.id);
                });

            // Everybody who has an account becomes the owner of an own team with the same id.
            migrationBuilder.Sql("""
                insert into teams (id, name, webhook_url, is_demo, created_at, intake_count) select id, left(name, 70) || '''s team', webhook_url, false, created_at, 0 from users;
                update users set team_id = id;
                update incidents set team_id = m.team_id from monitors m where m.id = incidents.monitor_id;
                update alerts set user_id = i.team_id from incidents i where i.id = alerts.incident_id and alerts.channel = 'Email';
                """);

            migrationBuilder.DropColumn(
                name: "webhook_url",
                table: "users");

            migrationBuilder.CreateTable(
                name: "api_collections",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    environments = table.Column<string>(type: "text", nullable: false),
                    requests = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_api_collections", x => x.id);
                    table.ForeignKey(
                        name: "fk_api_collections_teams_team_id",
                        column: x => x.team_id,
                        principalTable: "teams",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "audit_entries",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    who = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    text = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audit_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_audit_entries_teams_team_id",
                        column: x => x.team_id,
                        principalTable: "teams",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "goals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    monitor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    service = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    within_ms = table.Column<int>(type: "integer", nullable: true),
                    target = table.Column<double>(type: "double precision", nullable: false),
                    days = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_goals", x => x.id);
                    table.ForeignKey(
                        name: "fk_goals_monitors_monitor_id",
                        column: x => x.monitor_id,
                        principalTable: "monitors",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_goals_teams_team_id",
                        column: x => x.team_id,
                        principalTable: "teams",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ingest_keys",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ending = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_used_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ingest_keys", x => x.id);
                    table.ForeignKey(
                        name: "fk_ingest_keys_teams_team_id",
                        column: x => x.team_id,
                        principalTable: "teams",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "invites",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invites", x => x.id);
                    table.ForeignKey(
                        name: "fk_invites_teams_team_id",
                        column: x => x.team_id,
                        principalTable: "teams",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "logs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trace_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    span_id = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    service = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    severity = table.Column<int>(type: "integer", nullable: false),
                    text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    attributes = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_logs", x => x.id);
                    table.ForeignKey(
                        name: "fk_logs_teams_team_id",
                        column: x => x.team_id,
                        principalTable: "teams",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "maintenances",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    starts_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_maintenances", x => x.id);
                    table.ForeignKey(
                        name: "fk_maintenances_teams_team_id",
                        column: x => x.team_id,
                        principalTable: "teams",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "releases",
                columns: table => new
                {
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    version = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    first_seen_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_releases", x => new { x.team_id, x.service, x.version });
                    table.ForeignKey(
                        name: "fk_releases_teams_team_id",
                        column: x => x.team_id,
                        principalTable: "teams",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "service_hours",
                columns: table => new
                {
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    hour = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    requests = table.Column<int>(type: "integer", nullable: false),
                    errors = table.Column<int>(type: "integer", nullable: false),
                    within = table.Column<int[]>(type: "integer[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_service_hours", x => new { x.team_id, x.service, x.hour });
                    table.ForeignKey(
                        name: "fk_service_hours_teams_team_id",
                        column: x => x.team_id,
                        principalTable: "teams",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "services",
                columns: table => new
                {
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    first_seen_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    max_error_percent = table.Column<double>(type: "double precision", nullable: false),
                    max_p95ms = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_services", x => new { x.team_id, x.name });
                    table.ForeignKey(
                        name: "fk_services_teams_team_id",
                        column: x => x.team_id,
                        principalTable: "teams",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "spans",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trace_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    span_id = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    parent_id = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    service = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    is_entry = table.Column<bool>(type: "boolean", nullable: false),
                    target = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    duration_ms = table.Column<double>(type: "double precision", nullable: false),
                    is_error = table.Column<bool>(type: "boolean", nullable: false),
                    error = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    attributes = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_spans", x => x.id);
                    table.ForeignKey(
                        name: "fk_spans_teams_team_id",
                        column: x => x.team_id,
                        principalTable: "teams",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "api_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    collection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    environment = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    passed = table.Column<int>(type: "integer", nullable: false),
                    failed = table.Column<int>(type: "integer", nullable: false),
                    duration_ms = table.Column<int>(type: "integer", nullable: false),
                    results = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_api_runs", x => x.id);
                    table.ForeignKey(
                        name: "fk_api_runs_api_collections_collection_id",
                        column: x => x.collection_id,
                        principalTable: "api_collections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "maintenance_monitors",
                columns: table => new
                {
                    maintenance_id = table.Column<Guid>(type: "uuid", nullable: false),
                    monitors_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_maintenance_monitors", x => new { x.maintenance_id, x.monitors_id });
                    table.ForeignKey(
                        name: "fk_maintenance_monitors_maintenances_maintenance_id",
                        column: x => x.maintenance_id,
                        principalTable: "maintenances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_maintenance_monitors_monitors_monitors_id",
                        column: x => x.monitors_id,
                        principalTable: "monitors",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_users_team_id",
                table: "users",
                column: "team_id");

            migrationBuilder.CreateIndex(
                name: "ix_monitors_beat_token",
                table: "monitors",
                column: "beat_token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_monitors_collection_id",
                table: "monitors",
                column: "collection_id");

            migrationBuilder.CreateIndex(
                name: "ix_incidents_assignee_id",
                table: "incidents",
                column: "assignee_id");

            migrationBuilder.CreateIndex(
                name: "ix_incidents_one_open_for_service",
                table: "incidents",
                columns: new[] { "team_id", "service" },
                unique: true,
                filter: "resolved_at is null and service is not null");

            migrationBuilder.CreateIndex(
                name: "ix_incidents_team_id_started_at",
                table: "incidents",
                columns: new[] { "team_id", "started_at" });

            migrationBuilder.CreateIndex(
                name: "ix_alerts_user_id",
                table: "alerts",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_api_collections_team_id",
                table: "api_collections",
                column: "team_id");

            migrationBuilder.CreateIndex(
                name: "ix_api_runs_collection_id_started_at",
                table: "api_runs",
                columns: new[] { "collection_id", "started_at" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_entries_team_id_at",
                table: "audit_entries",
                columns: new[] { "team_id", "at" });

            migrationBuilder.CreateIndex(
                name: "ix_goals_monitor_id",
                table: "goals",
                column: "monitor_id");

            migrationBuilder.CreateIndex(
                name: "ix_goals_team_id",
                table: "goals",
                column: "team_id");

            migrationBuilder.CreateIndex(
                name: "ix_incident_events_incident_id",
                table: "incident_events",
                column: "incident_id");

            migrationBuilder.CreateIndex(
                name: "ix_ingest_keys_hash",
                table: "ingest_keys",
                column: "hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ingest_keys_team_id",
                table: "ingest_keys",
                column: "team_id");

            migrationBuilder.CreateIndex(
                name: "ix_invites_hash",
                table: "invites",
                column: "hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_invites_team_id",
                table: "invites",
                column: "team_id");

            migrationBuilder.CreateIndex(
                name: "ix_logs_at",
                table: "logs",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "ix_logs_team_id_at",
                table: "logs",
                columns: new[] { "team_id", "at" });

            migrationBuilder.CreateIndex(
                name: "ix_logs_team_id_trace_id",
                table: "logs",
                columns: new[] { "team_id", "trace_id" },
                filter: "trace_id is not null");

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_monitors_monitors_id",
                table: "maintenance_monitors",
                column: "monitors_id");

            migrationBuilder.CreateIndex(
                name: "ix_maintenances_team_id_ends_at",
                table: "maintenances",
                columns: new[] { "team_id", "ends_at" });

            migrationBuilder.CreateIndex(
                name: "ix_spans_started_at",
                table: "spans",
                column: "started_at");

            migrationBuilder.CreateIndex(
                name: "ix_spans_team_id_started_at",
                table: "spans",
                columns: new[] { "team_id", "started_at" });

            migrationBuilder.CreateIndex(
                name: "ix_spans_team_id_trace_id_span_id",
                table: "spans",
                columns: new[] { "team_id", "trace_id", "span_id" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_alerts_users_user_id",
                table: "alerts",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_incidents_teams_team_id",
                table: "incidents",
                column: "team_id",
                principalTable: "teams",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_incidents_users_assignee_id",
                table: "incidents",
                column: "assignee_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_monitors_api_collections_collection_id",
                table: "monitors",
                column: "collection_id",
                principalTable: "api_collections",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_monitors_teams_team_id",
                table: "monitors",
                column: "team_id",
                principalTable: "teams",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_status_pages_teams_team_id",
                table: "status_pages",
                column: "team_id",
                principalTable: "teams",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_users_teams_team_id",
                table: "users",
                column: "team_id",
                principalTable: "teams",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_alerts_users_user_id",
                table: "alerts");

            migrationBuilder.DropForeignKey(
                name: "fk_incidents_teams_team_id",
                table: "incidents");

            migrationBuilder.DropForeignKey(
                name: "fk_incidents_users_assignee_id",
                table: "incidents");

            migrationBuilder.DropForeignKey(
                name: "fk_monitors_api_collections_collection_id",
                table: "monitors");

            migrationBuilder.DropForeignKey(
                name: "fk_monitors_teams_team_id",
                table: "monitors");

            migrationBuilder.DropForeignKey(
                name: "fk_status_pages_teams_team_id",
                table: "status_pages");

            migrationBuilder.DropForeignKey(
                name: "fk_users_teams_team_id",
                table: "users");

            migrationBuilder.DropTable(
                name: "api_runs");

            migrationBuilder.DropTable(
                name: "audit_entries");

            migrationBuilder.DropTable(
                name: "goals");

            migrationBuilder.DropTable(
                name: "incident_events");

            migrationBuilder.DropTable(
                name: "ingest_keys");

            migrationBuilder.DropTable(
                name: "invites");

            migrationBuilder.DropTable(
                name: "logs");

            migrationBuilder.DropTable(
                name: "maintenance_monitors");

            migrationBuilder.DropTable(
                name: "releases");

            migrationBuilder.DropTable(
                name: "service_hours");

            migrationBuilder.DropTable(
                name: "services");

            migrationBuilder.DropTable(
                name: "spans");

            migrationBuilder.DropTable(
                name: "api_collections");

            migrationBuilder.DropTable(
                name: "maintenances");

            migrationBuilder.DropTable(
                name: "teams");

            migrationBuilder.DropIndex(
                name: "ix_users_team_id",
                table: "users");

            migrationBuilder.DropIndex(
                name: "ix_monitors_beat_token",
                table: "monitors");

            migrationBuilder.DropIndex(
                name: "ix_monitors_collection_id",
                table: "monitors");

            migrationBuilder.DropIndex(
                name: "ix_incidents_assignee_id",
                table: "incidents");

            migrationBuilder.DropIndex(
                name: "ix_incidents_one_open_for_service",
                table: "incidents");

            migrationBuilder.DropIndex(
                name: "ix_incidents_team_id_started_at",
                table: "incidents");

            migrationBuilder.DropIndex(
                name: "ix_alerts_user_id",
                table: "alerts");

            migrationBuilder.DropColumn(
                name: "role",
                table: "users");

            migrationBuilder.DropColumn(
                name: "team_id",
                table: "users");

            migrationBuilder.DropColumn(
                name: "beat_token",
                table: "monitors");

            migrationBuilder.DropColumn(
                name: "collection_id",
                table: "monitors");

            migrationBuilder.DropColumn(
                name: "grace_seconds",
                table: "monitors");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "monitors");

            migrationBuilder.DropColumn(
                name: "last_beat_at",
                table: "monitors");

            migrationBuilder.DropColumn(
                name: "record_type",
                table: "monitors");

            migrationBuilder.DropColumn(
                name: "service",
                table: "monitors");

            migrationBuilder.DropColumn(
                name: "warn_days",
                table: "monitors");

            migrationBuilder.DropColumn(
                name: "acknowledged_at",
                table: "incidents");

            migrationBuilder.DropColumn(
                name: "assignee_id",
                table: "incidents");

            migrationBuilder.DropColumn(
                name: "service",
                table: "incidents");

            migrationBuilder.DropColumn(
                name: "team_id",
                table: "incidents");

            migrationBuilder.DropColumn(
                name: "trace_id",
                table: "check_results");

            migrationBuilder.DropColumn(
                name: "user_id",
                table: "alerts");

            migrationBuilder.RenameColumn(
                name: "team_id",
                table: "status_pages",
                newName: "user_id");

            migrationBuilder.RenameIndex(
                name: "ix_status_pages_team_id",
                table: "status_pages",
                newName: "ix_status_pages_user_id");

            migrationBuilder.RenameColumn(
                name: "team_id",
                table: "monitors",
                newName: "user_id");

            migrationBuilder.RenameIndex(
                name: "ix_monitors_team_id",
                table: "monitors",
                newName: "ix_monitors_user_id");

            migrationBuilder.AddColumn<string>(
                name: "webhook_url",
                table: "users",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "monitor_id",
                table: "incidents",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "fk_monitors_users_user_id",
                table: "monitors",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_status_pages_users_user_id",
                table: "status_pages",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
