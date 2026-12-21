using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TRAMSAPI.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddImplementAssetIdToVehicleMaintenanceRecord : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<long>(
                name: "vehicle_id",
                schema: "trams",
                table: "tb_trams_vehicle_maintenance_record",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddColumn<long>(
                name: "implement_asset_id",
                schema: "trams",
                table: "tb_trams_vehicle_maintenance_record",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_tb_trams_vehicle_maintenance_record_implement_asset_id",
                schema: "trams",
                table: "tb_trams_vehicle_maintenance_record",
                column: "implement_asset_id");

            migrationBuilder.AddForeignKey(
                name: "FK_tb_trams_vehicle_maintenance_record_tb_trams_implement_asse~",
                schema: "trams",
                table: "tb_trams_vehicle_maintenance_record",
                column: "implement_asset_id",
                principalSchema: "trams",
                principalTable: "tb_trams_implement_asset",
                principalColumn: "implement_asset_id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_tb_trams_vehicle_maintenance_record_tb_trams_implement_asse~",
                schema: "trams",
                table: "tb_trams_vehicle_maintenance_record");

            migrationBuilder.DropIndex(
                name: "IX_tb_trams_vehicle_maintenance_record_implement_asset_id",
                schema: "trams",
                table: "tb_trams_vehicle_maintenance_record");

            migrationBuilder.DropColumn(
                name: "implement_asset_id",
                schema: "trams",
                table: "tb_trams_vehicle_maintenance_record");

            migrationBuilder.AlterColumn<long>(
                name: "vehicle_id",
                schema: "trams",
                table: "tb_trams_vehicle_maintenance_record",
                type: "bigint",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);
        }
    }
}
