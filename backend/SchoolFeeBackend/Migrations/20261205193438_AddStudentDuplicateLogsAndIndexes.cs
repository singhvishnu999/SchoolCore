using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolFeeBackend.Migrations
{
    /// <inheritdoc />
    public partial class AddStudentDuplicateLogsAndIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StudentDuplicateLogs",
                columns: table => new
                {
                    Id = table.Column<string>(type: "text", nullable: false),
                    SchoolId = table.Column<string>(type: "text", nullable: false),
                    AdmissionNo = table.Column<int>(type: "integer", nullable: false),
                    StudentName = table.Column<string>(type: "text", nullable: true),
                    FatherName = table.Column<string>(type: "text", nullable: true),
                    MotherName = table.Column<string>(type: "text", nullable: true),
                    ErrorMessage = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentDuplicateLogs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Students_SchoolId_AdmissionNo",
                table: "Students",
                columns: new[] { "SchoolId", "AdmissionNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StudentCharges_StudentId",
                table: "StudentCharges",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_StudentId",
                table: "Payments",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocations_StudentChargeId",
                table: "PaymentAllocations",
                column: "StudentChargeId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentDuplicateLogs_SchoolId_AdmissionNo",
                table: "StudentDuplicateLogs",
                columns: new[] { "SchoolId", "AdmissionNo" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StudentDuplicateLogs");

            migrationBuilder.DropIndex(
                name: "IX_Students_SchoolId_AdmissionNo",
                table: "Students");

            migrationBuilder.DropIndex(
                name: "IX_StudentCharges_StudentId",
                table: "StudentCharges");

            migrationBuilder.DropIndex(
                name: "IX_Payments_StudentId",
                table: "Payments");

            migrationBuilder.DropIndex(
                name: "IX_PaymentAllocations_StudentChargeId",
                table: "PaymentAllocations");
        }
    }
}
