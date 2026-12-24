using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TRAMSAPI.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTramsAiModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "tb_trams_ai_audit_log",
                schema: "trams",
                columns: table => new
                {
                    ai_audit_log_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    tenant_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    conversation_id = table.Column<long>(type: "bigint", nullable: true),
                    proposal_id = table.Column<long>(type: "bigint", nullable: true),
                    event_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    tool_name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    menu_key = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    required_action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    target_entity_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    target_entity_id = table.Column<long>(type: "bigint", nullable: true),
                    outcome = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    detail = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tb_trams_ai_audit_log", x => x.ai_audit_log_id);
                });

            migrationBuilder.CreateTable(
                name: "tb_trams_ai_conversation",
                schema: "trams",
                columns: table => new
                {
                    conversation_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    tenant_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    language = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    provider_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    model_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_delete = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tb_trams_ai_conversation", x => x.conversation_id);
                });

            migrationBuilder.CreateTable(
                name: "tb_trams_ai_feedback",
                schema: "trams",
                columns: table => new
                {
                    feedback_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    tenant_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    conversation_id = table.Column<long>(type: "bigint", nullable: true),
                    message_id = table.Column<long>(type: "bigint", nullable: true),
                    rating = table.Column<int>(type: "integer", nullable: false),
                    user_prompt = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    assistant_response = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    corrected_guidance = table.Column<string>(type: "character varying(1500)", maxLength: 1500, nullable: true),
                    approval_status = table.Column<int>(type: "integer", nullable: false),
                    approved_by = table.Column<long>(type: "bigint", nullable: true),
                    approved_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    is_delete = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tb_trams_ai_feedback", x => x.feedback_id);
                });

            migrationBuilder.CreateTable(
                name: "tb_trams_ai_media_asset",
                schema: "trams",
                columns: table => new
                {
                    media_asset_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    tenant_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    conversation_id = table.Column<long>(type: "bigint", nullable: true),
                    asset_kind = table.Column<int>(type: "integer", nullable: false),
                    storage_url = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    public_id = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    file_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    content_type = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    file_size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    extraction_json = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    injection_detected = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    is_delete = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tb_trams_ai_media_asset", x => x.media_asset_id);
                });

            migrationBuilder.CreateTable(
                name: "tb_trams_ai_usage_log",
                schema: "trams",
                columns: table => new
                {
                    usage_log_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    tenant_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    conversation_id = table.Column<long>(type: "bigint", nullable: true),
                    purpose = table.Column<int>(type: "integer", nullable: false),
                    provider_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    model_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    prompt_tokens = table.Column<int>(type: "integer", nullable: false),
                    completion_tokens = table.Column<int>(type: "integer", nullable: false),
                    total_tokens = table.Column<int>(type: "integer", nullable: false),
                    estimated_cost_usd = table.Column<decimal>(type: "numeric(12,6)", nullable: false),
                    latency_ms = table.Column<int>(type: "integer", nullable: false),
                    succeeded = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tb_trams_ai_usage_log", x => x.usage_log_id);
                });

            migrationBuilder.CreateTable(
                name: "tb_trams_ai_action_proposal",
                schema: "trams",
                columns: table => new
                {
                    proposal_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    conversation_id = table.Column<long>(type: "bigint", nullable: false),
                    tenant_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    tool_name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    menu_key = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    required_action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    target_entity_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    target_entity_id = table.Column<long>(type: "bigint", nullable: true),
                    target_record_version = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    payload_json = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    payload_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    preview_json = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    confirmation_token_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    is_destructive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    executed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    error_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tb_trams_ai_action_proposal", x => x.proposal_id);
                    table.ForeignKey(
                        name: "FK_tb_trams_ai_action_proposal_tb_trams_ai_conversation_conver~",
                        column: x => x.conversation_id,
                        principalSchema: "trams",
                        principalTable: "tb_trams_ai_conversation",
                        principalColumn: "conversation_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tb_trams_ai_message",
                schema: "trams",
                columns: table => new
                {
                    message_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    conversation_id = table.Column<long>(type: "bigint", nullable: false),
                    tenant_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    content = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    language = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    provider_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    model_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    metadata_json = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tb_trams_ai_message", x => x.message_id);
                    table.ForeignKey(
                        name: "FK_tb_trams_ai_message_tb_trams_ai_conversation_conversation_id",
                        column: x => x.conversation_id,
                        principalSchema: "trams",
                        principalTable: "tb_trams_ai_conversation",
                        principalColumn: "conversation_id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Idempotent seed for AI menus, table catalog entries, menu actions, and Owner defaults without PK collisions
            migrationBuilder.Sql(@"
DO $$
DECLARE
    v_ai_menu_id bigint;
    v_usage_menu_id bigint;
    v_act bigint;
    v_tbl text;
BEGIN
    SELECT menu_id INTO v_ai_menu_id FROM trams.tb_trams_menu_master WHERE menu_key = 'ai_assistant' LIMIT 1;
    IF v_ai_menu_id IS NULL THEN
        INSERT INTO trams.tb_trams_menu_master (menu_id, menu_key, menu_name, parent_menu_id, display_order, is_active, created_at)
        VALUES (
            GREATEST((SELECT COALESCE(MAX(menu_id), 0) + 1 FROM trams.tb_trams_menu_master), 37),
            'ai_assistant', 'TRAMS AI', NULL, 13, TRUE, TIMESTAMPTZ '2026-01-01 00:00:00Z'
        )
        RETURNING menu_id INTO v_ai_menu_id;
    END IF;

    SELECT menu_id INTO v_usage_menu_id FROM trams.tb_trams_menu_master WHERE menu_key = 'ai_usage' LIMIT 1;
    IF v_usage_menu_id IS NULL THEN
        INSERT INTO trams.tb_trams_menu_master (menu_id, menu_key, menu_name, parent_menu_id, display_order, is_active, created_at)
        VALUES (
            GREATEST((SELECT COALESCE(MAX(menu_id), 0) + 1 FROM trams.tb_trams_menu_master), 38),
            'ai_usage', 'AI Usage & Governance', v_ai_menu_id, 1, TRUE, TIMESTAMPTZ '2026-01-01 00:00:00Z'
        )
        RETURNING menu_id INTO v_usage_menu_id;
    END IF;

    PERFORM setval(pg_get_serial_sequence('trams.tb_trams_menu_master', 'menu_id'),
        GREATEST((SELECT COALESCE(MAX(menu_id), 1) FROM trams.tb_trams_menu_master), 38));

    FOREACH v_tbl IN ARRAY ARRAY[
        'tb_trams_ai_conversation',
        'tb_trams_ai_message',
        'tb_trams_ai_action_proposal',
        'tb_trams_ai_feedback',
        'tb_trams_ai_usage_log',
        'tb_trams_ai_audit_log',
        'tb_trams_ai_media_asset'
    ]
    LOOP
        IF NOT EXISTS (SELECT 1 FROM trams.tb_trams_table_list WHERE table_name = v_tbl) THEN
            INSERT INTO trams.tb_trams_table_list (table_list_id, table_name, created_at)
            VALUES (
                (SELECT COALESCE(MAX(table_list_id), 0) + 1 FROM trams.tb_trams_table_list),
                v_tbl,
                TIMESTAMPTZ '2026-01-01 00:00:00Z'
            );
        END IF;
    END LOOP;

    PERFORM setval(pg_get_serial_sequence('trams.tb_trams_table_list', 'table_list_id'),
        GREATEST((SELECT COALESCE(MAX(table_list_id), 1) FROM trams.tb_trams_table_list), 43));

    FOREACH v_act IN ARRAY ARRAY[1, 2, 3, 4]
    LOOP
        IF NOT EXISTS (SELECT 1 FROM trams.tb_trams_menu_action_mapping WHERE menu_id = v_ai_menu_id AND action_id = v_act) THEN
            INSERT INTO trams.tb_trams_menu_action_mapping (menu_action_mapping_id, menu_id, action_id, is_active, created_at)
            VALUES (
                (SELECT COALESCE(MAX(menu_action_mapping_id), 0) + 1 FROM trams.tb_trams_menu_action_mapping),
                v_ai_menu_id, v_act, TRUE, TIMESTAMPTZ '2026-01-01 00:00:00Z'
            );
        END IF;

        IF NOT EXISTS (SELECT 1 FROM trams.tb_trams_access_permission_mapping WHERE tenant_id = 1 AND role_id = 2 AND user_id IS NULL AND menu_id = v_ai_menu_id AND action_id = v_act) THEN
            INSERT INTO trams.tb_trams_access_permission_mapping (access_permission_id, tenant_id, role_id, user_id, menu_id, action_id, is_active, created_at)
            VALUES (
                (SELECT COALESCE(MAX(access_permission_id), 0) + 1 FROM trams.tb_trams_access_permission_mapping),
                1, 2, NULL, v_ai_menu_id, v_act, TRUE, TIMESTAMPTZ '2026-01-01 00:00:00Z'
            );
        END IF;
    END LOOP;

    FOREACH v_act IN ARRAY ARRAY[1, 3]
    LOOP
        IF NOT EXISTS (SELECT 1 FROM trams.tb_trams_menu_action_mapping WHERE menu_id = v_usage_menu_id AND action_id = v_act) THEN
            INSERT INTO trams.tb_trams_menu_action_mapping (menu_action_mapping_id, menu_id, action_id, is_active, created_at)
            VALUES (
                (SELECT COALESCE(MAX(menu_action_mapping_id), 0) + 1 FROM trams.tb_trams_menu_action_mapping),
                v_usage_menu_id, v_act, TRUE, TIMESTAMPTZ '2026-01-01 00:00:00Z'
            );
        END IF;

        IF NOT EXISTS (SELECT 1 FROM trams.tb_trams_access_permission_mapping WHERE tenant_id = 1 AND role_id = 2 AND user_id IS NULL AND menu_id = v_usage_menu_id AND action_id = v_act) THEN
            INSERT INTO trams.tb_trams_access_permission_mapping (access_permission_id, tenant_id, role_id, user_id, menu_id, action_id, is_active, created_at)
            VALUES (
                (SELECT COALESCE(MAX(access_permission_id), 0) + 1 FROM trams.tb_trams_access_permission_mapping),
                1, 2, NULL, v_usage_menu_id, v_act, TRUE, TIMESTAMPTZ '2026-01-01 00:00:00Z'
            );
        END IF;
    END LOOP;

    PERFORM setval(pg_get_serial_sequence('trams.tb_trams_menu_action_mapping', 'menu_action_mapping_id'),
        GREATEST((SELECT COALESCE(MAX(menu_action_mapping_id), 1) FROM trams.tb_trams_menu_action_mapping), 124));
    PERFORM setval(pg_get_serial_sequence('trams.tb_trams_access_permission_mapping', 'access_permission_id'),
        GREATEST((SELECT COALESCE(MAX(access_permission_id), 1) FROM trams.tb_trams_access_permission_mapping), 106));
END $$;
");

            migrationBuilder.CreateIndex(
                name: "IX_tb_trams_ai_action_proposal_conversation_id",
                schema: "trams",
                table: "tb_trams_ai_action_proposal",
                column: "conversation_id");

            migrationBuilder.CreateIndex(
                name: "IX_tb_trams_ai_action_proposal_tenant_id_user_id_status",
                schema: "trams",
                table: "tb_trams_ai_action_proposal",
                columns: new[] { "tenant_id", "user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_tb_trams_ai_audit_log_tenant_id_created_at",
                schema: "trams",
                table: "tb_trams_ai_audit_log",
                columns: new[] { "tenant_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_tb_trams_ai_conversation_tenant_id_user_id_updated_at",
                schema: "trams",
                table: "tb_trams_ai_conversation",
                columns: new[] { "tenant_id", "user_id", "updated_at" });

            migrationBuilder.CreateIndex(
                name: "IX_tb_trams_ai_feedback_tenant_id_approval_status_created_at",
                schema: "trams",
                table: "tb_trams_ai_feedback",
                columns: new[] { "tenant_id", "approval_status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_tb_trams_ai_media_asset_tenant_id_user_id_created_at",
                schema: "trams",
                table: "tb_trams_ai_media_asset",
                columns: new[] { "tenant_id", "user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_tb_trams_ai_message_conversation_id_created_at",
                schema: "trams",
                table: "tb_trams_ai_message",
                columns: new[] { "conversation_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_tb_trams_ai_usage_log_tenant_id_created_at",
                schema: "trams",
                table: "tb_trams_ai_usage_log",
                columns: new[] { "tenant_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "tb_trams_ai_action_proposal",
                schema: "trams");

            migrationBuilder.DropTable(
                name: "tb_trams_ai_audit_log",
                schema: "trams");

            migrationBuilder.DropTable(
                name: "tb_trams_ai_feedback",
                schema: "trams");

            migrationBuilder.DropTable(
                name: "tb_trams_ai_media_asset",
                schema: "trams");

            migrationBuilder.DropTable(
                name: "tb_trams_ai_message",
                schema: "trams");

            migrationBuilder.DropTable(
                name: "tb_trams_ai_usage_log",
                schema: "trams");

            migrationBuilder.DropTable(
                name: "tb_trams_ai_conversation",
                schema: "trams");

            migrationBuilder.Sql(@"
DELETE FROM trams.tb_trams_access_permission_mapping WHERE menu_id IN (SELECT menu_id FROM trams.tb_trams_menu_master WHERE menu_key IN ('ai_assistant', 'ai_usage'));
DELETE FROM trams.tb_trams_menu_action_mapping WHERE menu_id IN (SELECT menu_id FROM trams.tb_trams_menu_master WHERE menu_key IN ('ai_assistant', 'ai_usage'));
DELETE FROM trams.tb_trams_menu_master WHERE menu_key IN ('ai_usage', 'ai_assistant');
DELETE FROM trams.tb_trams_table_list WHERE table_name IN (
    'tb_trams_ai_conversation',
    'tb_trams_ai_message',
    'tb_trams_ai_action_proposal',
    'tb_trams_ai_feedback',
    'tb_trams_ai_usage_log',
    'tb_trams_ai_audit_log',
    'tb_trams_ai_media_asset'
);
");
        }
    }
}
