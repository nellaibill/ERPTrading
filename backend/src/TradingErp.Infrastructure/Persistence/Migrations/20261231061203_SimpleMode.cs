using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TradingErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SimpleMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "simple_mode",
                table: "companies",
                type: "boolean",
                nullable: false,
                // Shops already set up start in simple mode too; Company settings turns it off.
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "simple_mode",
                table: "companies");
        }
    }
}
