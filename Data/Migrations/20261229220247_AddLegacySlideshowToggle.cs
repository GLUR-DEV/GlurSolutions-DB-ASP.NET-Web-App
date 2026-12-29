using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GlurSolutions.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLegacySlideshowToggle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ShowLegacySlideshow",
                table: "Projects",
                type: "bit",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ShowLegacySlideshow",
                table: "Projects");
        }
    }
}
