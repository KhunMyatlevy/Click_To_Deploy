using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Code2Deploy_HelperAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddNewColum : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BaseDirectory",
                table: "Applications",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BaseDirectory",
                table: "Applications");
        }
    }
}
