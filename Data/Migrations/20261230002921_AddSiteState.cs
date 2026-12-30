using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GlurSolutions.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSiteState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SiteStates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    PendingSinceUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteStates", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "SiteStates",
                columns: new[] { "Id", "PendingSinceUtc" },
                values: new object[] { 1, null });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SiteStates");
        }
    }
}
