using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TRAMSAPI.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddImplementAssetIdToExpense : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "implement_asset_id",
                schema: "trams",
                table: "tb_trams_expense",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_tb_trams_expense_implement_asset_id",
                schema: "trams",
                table: "tb_trams_expense",
                column: "implement_asset_id");

            migrationBuilder.AddForeignKey(
                name: "FK_tb_trams_expense_tb_trams_implement_asset_implement_asset_id",
                schema: "trams",
                table: "tb_trams_expense",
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
                name: "FK_tb_trams_expense_tb_trams_implement_asset_implement_asset_id",
                schema: "trams",
                table: "tb_trams_expense");

            migrationBuilder.DropIndex(
                name: "IX_tb_trams_expense_implement_asset_id",
                schema: "trams",
                table: "tb_trams_expense");

            migrationBuilder.DropColumn(
                name: "implement_asset_id",
                schema: "trams",
                table: "tb_trams_expense");
        }
    }
}
