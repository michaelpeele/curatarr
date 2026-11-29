using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Curatarr.Engine.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRuleGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Combinator",
                table: "LibraryRules",
                type: "TEXT",
                nullable: false,
                defaultValue: "and");

            migrationBuilder.AddColumn<string>(
                name: "GroupId",
                table: "LibraryRules",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Combinator",
                table: "LibraryRules");

            migrationBuilder.DropColumn(
                name: "GroupId",
                table: "LibraryRules");
        }
    }
}
