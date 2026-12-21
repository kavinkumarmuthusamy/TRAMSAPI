using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TRAMSAPI.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReplaceCrewRoleTypeWithRoleTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Remove unused 'Test' row on role_id = 5, relocate any non-matching role on 6..8 if present, and seed global crew roles 5..8
            migrationBuilder.Sql(@"
DO $$
DECLARE
    v_new_id bigint;
    r_rec record;
BEGIN
    -- Remove unused legacy 'Test' role on role_id = 5
    IF EXISTS (SELECT 1 FROM trams.tb_trams_role WHERE role_id = 5 AND LOWER(role_name) <> 'operator') THEN
        DELETE FROM trams.tb_trams_user_role_mapping WHERE role_id = 5;
        DELETE FROM trams.tb_trams_access_permission_mapping WHERE role_id = 5;
        DELETE FROM trams.tb_trams_role WHERE role_id = 5;
    END IF;

    -- Safely vacate role_id = 6..8 if occupied by custom rows in another environment
    FOR r_rec IN
        SELECT role_id
        FROM trams.tb_trams_role
        WHERE role_id IN (6, 7, 8)
          AND (
              (role_id = 6 AND LOWER(role_name) <> 'helper') OR
              (role_id = 7 AND LOWER(role_name) <> 'conductor') OR
              (role_id = 8 AND LOWER(role_name) <> 'loader/unloader')
          )
        ORDER BY role_id
    LOOP
        INSERT INTO trams.tb_trams_role (tenant_id, role_name, description, is_system_role, is_active, is_delete, created_at, created_by)
        SELECT tenant_id, role_name || '_tmp_' || role_id, description, is_system_role, is_active, is_delete, created_at, created_by
        FROM trams.tb_trams_role WHERE role_id = r_rec.role_id
        RETURNING role_id INTO v_new_id;

        UPDATE trams.tb_trams_user_role_mapping SET role_id = v_new_id WHERE role_id = r_rec.role_id;
        UPDATE trams.tb_trams_access_permission_mapping SET role_id = v_new_id WHERE role_id = r_rec.role_id;
        DELETE FROM trams.tb_trams_role WHERE role_id = r_rec.role_id;
        UPDATE trams.tb_trams_role SET role_name = REGEXP_REPLACE(role_name, '_tmp_' || r_rec.role_id || '$', '') WHERE role_id = v_new_id;
    END LOOP;

    -- Upsert global crew roles 5..8
    INSERT INTO trams.tb_trams_role (role_id, tenant_id, role_name, description, is_system_role, is_active, is_delete, created_at)
    VALUES
        (5, 0, 'Operator', 'Vehicle / equipment operator crew role', FALSE, TRUE, FALSE, TIMESTAMPTZ '2026-01-01 00:00:00Z'),
        (6, 0, 'Helper', 'Job helper / assistant crew role', FALSE, TRUE, FALSE, TIMESTAMPTZ '2026-01-01 00:00:00Z'),
        (7, 0, 'Conductor', 'Trip conductor crew role', FALSE, TRUE, FALSE, TIMESTAMPTZ '2026-01-01 00:00:00Z'),
        (8, 0, 'Loader/Unloader', 'Loader / unloader crew role', FALSE, TRUE, FALSE, TIMESTAMPTZ '2026-01-01 00:00:00Z')
    ON CONFLICT (role_id) DO UPDATE
    SET tenant_id = 0,
        role_name = EXCLUDED.role_name,
        description = EXCLUDED.description,
        is_system_role = FALSE,
        is_active = TRUE,
        is_delete = FALSE;

    PERFORM setval(
        pg_get_serial_sequence('trams.tb_trams_role', 'role_id'),
        GREATEST((SELECT COALESCE(MAX(role_id), 1) FROM trams.tb_trams_role), 8)
    );
END $$;
");

            // 2. Add nullable role_id columns first so existing crew_role_type values can be backfilled
            migrationBuilder.AddColumn<long>(
                name: "role_id",
                schema: "trams",
                table: "tb_trams_salary_config",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "role_id",
                schema: "trams",
                table: "tb_trams_job_crew_assignment",
                type: "bigint",
                nullable: true);

            // 3. Backfill role_id from CrewRoleType enum (1->4 Driver, 2->5 Operator, 3->6 Helper, 4->7 Conductor, 5->8 Loader/Unloader)
            migrationBuilder.Sql(@"
UPDATE trams.tb_trams_job_crew_assignment
SET role_id = CASE crew_role_type
    WHEN 1 THEN 4
    WHEN 2 THEN 5
    WHEN 3 THEN 6
    WHEN 4 THEN 7
    WHEN 5 THEN 8
    ELSE 4
END
WHERE role_id IS NULL;

UPDATE trams.tb_trams_salary_config
SET role_id = CASE crew_role_type
    WHEN 1 THEN 4
    WHEN 2 THEN 5
    WHEN 3 THEN 6
    WHEN 4 THEN 7
    WHEN 5 THEN 8
    ELSE 4
END
WHERE role_id IS NULL;
");

            // 4. Make role_id NOT NULL
            migrationBuilder.AlterColumn<long>(
                name: "role_id",
                schema: "trams",
                table: "tb_trams_salary_config",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "role_id",
                schema: "trams",
                table: "tb_trams_job_crew_assignment",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            // 5. Drop old CrewRoleType index & columns
            migrationBuilder.DropIndex(
                name: "ix_tb_trams_salary_config_lookup",
                schema: "trams",
                table: "tb_trams_salary_config");

            migrationBuilder.DropColumn(
                name: "crew_role_type",
                schema: "trams",
                table: "tb_trams_salary_config");

            migrationBuilder.DropColumn(
                name: "crew_role_type",
                schema: "trams",
                table: "tb_trams_job_crew_assignment");

            // 6. Create new RoleId indexes & foreign keys
            migrationBuilder.CreateIndex(
                name: "IX_tb_trams_salary_config_role_id",
                schema: "trams",
                table: "tb_trams_salary_config",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "ix_tb_trams_salary_config_lookup",
                schema: "trams",
                table: "tb_trams_salary_config",
                columns: new[] { "tenant_id", "user_id", "role_id", "is_active" },
                filter: "is_delete = false");

            migrationBuilder.CreateIndex(
                name: "IX_tb_trams_job_crew_assignment_role_id",
                schema: "trams",
                table: "tb_trams_job_crew_assignment",
                column: "role_id");

            migrationBuilder.AddForeignKey(
                name: "FK_tb_trams_job_crew_assignment_tb_trams_role_role_id",
                schema: "trams",
                table: "tb_trams_job_crew_assignment",
                column: "role_id",
                principalSchema: "trams",
                principalTable: "tb_trams_role",
                principalColumn: "role_id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_tb_trams_salary_config_tb_trams_role_role_id",
                schema: "trams",
                table: "tb_trams_salary_config",
                column: "role_id",
                principalSchema: "trams",
                principalTable: "tb_trams_role",
                principalColumn: "role_id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_tb_trams_job_crew_assignment_tb_trams_role_role_id",
                schema: "trams",
                table: "tb_trams_job_crew_assignment");

            migrationBuilder.DropForeignKey(
                name: "FK_tb_trams_salary_config_tb_trams_role_role_id",
                schema: "trams",
                table: "tb_trams_salary_config");

            migrationBuilder.DropIndex(
                name: "IX_tb_trams_salary_config_role_id",
                schema: "trams",
                table: "tb_trams_salary_config");

            migrationBuilder.DropIndex(
                name: "ix_tb_trams_salary_config_lookup",
                schema: "trams",
                table: "tb_trams_salary_config");

            migrationBuilder.DropIndex(
                name: "IX_tb_trams_job_crew_assignment_role_id",
                schema: "trams",
                table: "tb_trams_job_crew_assignment");

            migrationBuilder.AddColumn<int>(
                name: "crew_role_type",
                schema: "trams",
                table: "tb_trams_salary_config",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "crew_role_type",
                schema: "trams",
                table: "tb_trams_job_crew_assignment",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql(@"
UPDATE trams.tb_trams_job_crew_assignment
SET crew_role_type = CASE role_id
    WHEN 4 THEN 1
    WHEN 5 THEN 2
    WHEN 6 THEN 3
    WHEN 7 THEN 4
    WHEN 8 THEN 5
    ELSE 1
END;

UPDATE trams.tb_trams_salary_config
SET crew_role_type = CASE role_id
    WHEN 4 THEN 1
    WHEN 5 THEN 2
    WHEN 6 THEN 3
    WHEN 7 THEN 4
    WHEN 8 THEN 5
    ELSE 1
END;
");

            migrationBuilder.DropColumn(
                name: "role_id",
                schema: "trams",
                table: "tb_trams_salary_config");

            migrationBuilder.DropColumn(
                name: "role_id",
                schema: "trams",
                table: "tb_trams_job_crew_assignment");

            migrationBuilder.DeleteData(
                schema: "trams",
                table: "tb_trams_role",
                keyColumn: "role_id",
                keyValue: 5L);

            migrationBuilder.DeleteData(
                schema: "trams",
                table: "tb_trams_role",
                keyColumn: "role_id",
                keyValue: 6L);

            migrationBuilder.DeleteData(
                schema: "trams",
                table: "tb_trams_role",
                keyColumn: "role_id",
                keyValue: 7L);

            migrationBuilder.DeleteData(
                schema: "trams",
                table: "tb_trams_role",
                keyColumn: "role_id",
                keyValue: 8L);

            migrationBuilder.CreateIndex(
                name: "ix_tb_trams_salary_config_lookup",
                schema: "trams",
                table: "tb_trams_salary_config",
                columns: new[] { "tenant_id", "user_id", "crew_role_type", "is_active" },
                filter: "is_delete = false");
        }
    }
}
