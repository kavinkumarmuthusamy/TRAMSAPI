using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TRAMSAPI.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddImplementMasterIdToRateCard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "implement_master_id",
                schema: "trams",
                table: "tb_trams_rate_card",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_tb_trams_rate_card_implement_master_id",
                schema: "trams",
                table: "tb_trams_rate_card",
                column: "implement_master_id");

            migrationBuilder.AddForeignKey(
                name: "FK_tb_trams_rate_card_tb_trams_implementation_master_implement~",
                schema: "trams",
                table: "tb_trams_rate_card",
                column: "implement_master_id",
                principalSchema: "trams",
                principalTable: "tb_trams_implementation_master",
                principalColumn: "implementation_master_id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_tb_trams_rate_card_tb_trams_implementation_master_implement~",
                schema: "trams",
                table: "tb_trams_rate_card");

            migrationBuilder.DropIndex(
                name: "IX_tb_trams_rate_card_implement_master_id",
                schema: "trams",
                table: "tb_trams_rate_card");

            migrationBuilder.DropColumn(
                name: "implement_master_id",
                schema: "trams",
                table: "tb_trams_rate_card");
        }
    }
}
