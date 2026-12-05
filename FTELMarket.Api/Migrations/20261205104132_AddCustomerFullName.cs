using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FTELMarket.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerFullName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FullName",
                table: "Customers",
                type: "text",
                nullable: false,
                computedColumnSql: "\"FirstName\" || ' ' || \"LastName\"",
                stored: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FullName",
                table: "Customers");
        }
    }
}
