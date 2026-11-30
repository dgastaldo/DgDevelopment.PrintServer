using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrintServer.Queue.Migrations
{
    /// <inheritdoc />
    public partial class ManualDuplex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_jobs_active_file",
                table: "jobs");

            migrationBuilder.AddColumn<int>(
                name: "duplex_phase",
                table: "jobs",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "ux_jobs_active_file",
                table: "jobs",
                columns: new[] { "origin_directory", "file_name", "file_created_at", "file_hash" },
                unique: true,
                filter: "state IN ('pending', 'converting', 'printing', 'awaiting-flip')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_jobs_active_file",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "duplex_phase",
                table: "jobs");

            migrationBuilder.CreateIndex(
                name: "ux_jobs_active_file",
                table: "jobs",
                columns: new[] { "origin_directory", "file_name", "file_created_at", "file_hash" },
                unique: true,
                filter: "state IN ('pending', 'converting', 'printing')");
        }
    }
}
