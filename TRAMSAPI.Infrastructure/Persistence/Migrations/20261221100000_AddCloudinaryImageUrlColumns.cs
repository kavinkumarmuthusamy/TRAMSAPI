using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TRAMSAPI.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCloudinaryImageUrlColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // tb_trams_user: switch from binary profile_image/profile_image_mime to profile_image_url
            migrationBuilder.DropColumn(
                name: "profile_image",
                schema: "trams",
                table: "tb_trams_user");

            migrationBuilder.DropColumn(
                name: "profile_image_mime",
                schema: "trams",
                table: "tb_trams_user");

            migrationBuilder.AddColumn<string>(
                name: "profile_image_url",
                schema: "trams",
                table: "tb_trams_user",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            // tb_trams_tenant_master: company logo
            migrationBuilder.AddColumn<string>(
                name: "logo_url",
                schema: "trams",
                table: "tb_trams_tenant_master",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            // tb_trams_driver_operator_detail: driving license front/back scans
            migrationBuilder.AddColumn<string>(
                name: "license_front_url",
                schema: "trams",
                table: "tb_trams_driver_operator_detail",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "license_back_url",
                schema: "trams",
                table: "tb_trams_driver_operator_detail",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            // tb_trams_vehicle: compliance document URLs (image_url already exists)
            migrationBuilder.AddColumn<string>(
                name: "rc_book_url",
                schema: "trams",
                table: "tb_trams_vehicle",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "insurance_url",
                schema: "trams",
                table: "tb_trams_vehicle",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "fitness_cert_url",
                schema: "trams",
                table: "tb_trams_vehicle",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "permit_url",
                schema: "trams",
                table: "tb_trams_vehicle",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            // tb_trams_expense: bill/receipt URL
            migrationBuilder.AddColumn<string>(
                name: "bill_image_url",
                schema: "trams",
                table: "tb_trams_expense",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            // tb_trams_vehicle_maintenance_record: service invoice/bill URL
            migrationBuilder.AddColumn<string>(
                name: "invoice_url",
                schema: "trams",
                table: "tb_trams_vehicle_maintenance_record",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "invoice_url",
                schema: "trams",
                table: "tb_trams_vehicle_maintenance_record");

            migrationBuilder.DropColumn(
                name: "bill_image_url",
                schema: "trams",
                table: "tb_trams_expense");

            migrationBuilder.DropColumn(
                name: "permit_url",
                schema: "trams",
                table: "tb_trams_vehicle");

            migrationBuilder.DropColumn(
                name: "fitness_cert_url",
                schema: "trams",
                table: "tb_trams_vehicle");

            migrationBuilder.DropColumn(
                name: "insurance_url",
                schema: "trams",
                table: "tb_trams_vehicle");

            migrationBuilder.DropColumn(
                name: "rc_book_url",
                schema: "trams",
                table: "tb_trams_vehicle");

            migrationBuilder.DropColumn(
                name: "license_back_url",
                schema: "trams",
                table: "tb_trams_driver_operator_detail");

            migrationBuilder.DropColumn(
                name: "license_front_url",
                schema: "trams",
                table: "tb_trams_driver_operator_detail");

            migrationBuilder.DropColumn(
                name: "logo_url",
                schema: "trams",
                table: "tb_trams_tenant_master");

            migrationBuilder.DropColumn(
                name: "profile_image_url",
                schema: "trams",
                table: "tb_trams_user");

            migrationBuilder.AddColumn<byte[]>(
                name: "profile_image",
                schema: "trams",
                table: "tb_trams_user",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "profile_image_mime",
                schema: "trams",
                table: "tb_trams_user",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }
    }
}
