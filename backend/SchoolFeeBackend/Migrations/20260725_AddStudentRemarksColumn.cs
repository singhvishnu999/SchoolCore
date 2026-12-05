using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SchoolFeeBackend.Data;

namespace SchoolFeeBackend.Migrations
{
    [DbContext(typeof(SchoolFeeContext))]
    [Migration("20260725_AddStudentRemarksColumn")]
    public partial class AddStudentRemarksColumn : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Students"" ADD COLUMN IF NOT EXISTS ""Remarks"" text;");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Keep column in production-safe down migration.
        }
    }
}
