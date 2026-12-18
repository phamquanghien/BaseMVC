using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BaseMVC.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RepairItExamResultClassification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Classification",
                table: "ItExamResults");

            migrationBuilder.RenameColumn(
                name: "Note",
                table: "ItExamResults",
                newName: "Classification");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Classification",
                table: "ItExamResults",
                newName: "Note");

            migrationBuilder.AddColumn<string>(
                name: "Classification",
                table: "ItExamResults",
                type: "TEXT",
                maxLength: 50,
                nullable: true);
        }
    }
}
