using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrintServer.Queue.Migrations
{
    /// <inheritdoc />
    public partial class CentralQueueFolders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "queue_root",
                table: "jobs",
                type: "TEXT",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "queue_root",
                table: "jobs");
        }
    }
}
