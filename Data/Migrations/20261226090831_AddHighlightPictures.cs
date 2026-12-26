using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GlurSolutions.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddHighlightPictures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BeforeImageAlt",
                table: "ProjectHighlights",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BeforeImageFullPath",
                table: "ProjectHighlights",
                type: "nvarchar(260)",
                maxLength: 260,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BeforeImagePath",
                table: "ProjectHighlights",
                type: "nvarchar(260)",
                maxLength: 260,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BeforeVersion",
                table: "ProjectHighlights",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImageFullPath",
                table: "ProjectHighlights",
                type: "nvarchar(260)",
                maxLength: 260,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Key",
                table: "ProjectHighlights",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SampleData",
                table: "ProjectHighlights",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BeforeImageAlt",
                table: "ProjectHighlights");

            migrationBuilder.DropColumn(
                name: "BeforeImageFullPath",
                table: "ProjectHighlights");

            migrationBuilder.DropColumn(
                name: "BeforeImagePath",
                table: "ProjectHighlights");

            migrationBuilder.DropColumn(
                name: "BeforeVersion",
                table: "ProjectHighlights");

            migrationBuilder.DropColumn(
                name: "ImageFullPath",
                table: "ProjectHighlights");

            migrationBuilder.DropColumn(
                name: "Key",
                table: "ProjectHighlights");

            migrationBuilder.DropColumn(
                name: "SampleData",
                table: "ProjectHighlights");
        }
    }
}
