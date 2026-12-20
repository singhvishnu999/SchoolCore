using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolFeeBackend.Migrations
{
    /// <inheritdoc />
    public partial class AcademicYearRollovers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AcademicYearRollovers",
                columns: table => new
                {
                    Id = table.Column<string>(type: "text", nullable: false),
                    SchoolId = table.Column<string>(type: "text", nullable: false),
                    FromYear = table.Column<string>(type: "text", nullable: false),
                    ToYear = table.Column<string>(type: "text", nullable: false),
                    RunAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RunBy = table.Column<string>(type: "text", nullable: false),
                    PromotedCount = table.Column<int>(type: "integer", nullable: false),
                    DetainedCount = table.Column<int>(type: "integer", nullable: false),
                    GraduatedCount = table.Column<int>(type: "integer", nullable: false),
                    LeftCount = table.Column<int>(type: "integer", nullable: false),
                    ChargesCreated = table.Column<int>(type: "integer", nullable: false),
                    ChargeRulesCopied = table.Column<int>(type: "integer", nullable: false),
                    OldDuesCarriedForward = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcademicYearRollovers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AcademicYearRollovers_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalTable: "Schools",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AcademicYearRollovers_SchoolId_ToYear",
                table: "AcademicYearRollovers",
                columns: new[] { "SchoolId", "ToYear" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AcademicYearRollovers");
        }
    }
}
