using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TRAMSAPI.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RestrictSystemLogMenusToDeveloper : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 101L);

            migrationBuilder.DeleteData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 102L);

            migrationBuilder.DeleteData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 103L);

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 88L,
                column: "menu_id",
                value: 29L);

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 89L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 1L, 31L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 90L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 2L, 31L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 91L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 3L, 31L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 92L,
                column: "action_id",
                value: 4L);

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 93L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 1L, 32L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 94L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 2L, 32L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 95L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 3L, 32L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 96L,
                column: "action_id",
                value: 4L);

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 97L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 1L, 33L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 98L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 2L, 33L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 99L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 3L, 33L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 100L,
                column: "action_id",
                value: 4L);

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_menu_master",
                keyColumn: "menu_id",
                keyValue: 28L,
                column: "is_system_menu",
                value: true);

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_menu_master",
                keyColumn: "menu_id",
                keyValue: 30L,
                column: "is_system_menu",
                value: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 88L,
                column: "menu_id",
                value: 28L);

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 89L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 4L, 28L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 90L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 1L, 29L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 91L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 1L, 30L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 92L,
                column: "action_id",
                value: 1L);

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 93L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 2L, 31L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 94L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 3L, 31L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 95L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 4L, 31L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 96L,
                column: "action_id",
                value: 1L);

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 97L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 2L, 32L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 98L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 3L, 32L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 99L,
                columns: new[] { "action_id", "menu_id" },
                values: new object[] { 4L, 32L });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                keyColumn: "access_permission_id",
                keyValue: 100L,
                column: "action_id",
                value: 1L);

            migrationBuilder.InsertData(
                schema: "trams",
                table: "tb_trams_access_permission_mapping",
                columns: new[] { "access_permission_id", "action_id", "created_at", "created_by", "is_active", "menu_id", "role_id", "tenant_id", "user_id" },
                values: new object[,]
                {
                    { 101L, 2L, new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), null, true, 33L, 2L, 1L, null },
                    { 102L, 3L, new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), null, true, 33L, 2L, 1L, null },
                    { 103L, 4L, new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), null, true, 33L, 2L, 1L, null }
                });

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_menu_master",
                keyColumn: "menu_id",
                keyValue: 28L,
                column: "is_system_menu",
                value: false);

            migrationBuilder.UpdateData(
                schema: "trams",
                table: "tb_trams_menu_master",
                keyColumn: "menu_id",
                keyValue: 30L,
                column: "is_system_menu",
                value: false);
        }
    }
}
