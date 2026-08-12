using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

using SchoolFeeBackend.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace SchoolFeeBackend.Migrations
{
    [DbContext(typeof(SchoolFeeContext))]
    [Migration("20260725_AddMissingSchema")]
    public partial class AddMissingSchema : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Safe, idempotent SQL to add missing columns/tables when migrating older DBs
            migrationBuilder.Sql(@"ALTER TABLE ""Students"" ADD COLUMN IF NOT EXISTS ""AadhaarSubmitted"" boolean NOT NULL DEFAULT false;");
            migrationBuilder.Sql(@"ALTER TABLE ""Students"" ADD COLUMN IF NOT EXISTS ""BirthCertificateSubmitted"" boolean NOT NULL DEFAULT false;");
            migrationBuilder.Sql(@"ALTER TABLE ""Students"" ADD COLUMN IF NOT EXISTS ""AdmissionFee"" numeric;");
            migrationBuilder.Sql(@"ALTER TABLE ""Students"" ADD COLUMN IF NOT EXISTS ""TransportOpted"" boolean NOT NULL DEFAULT false;");
            migrationBuilder.Sql(@"ALTER TABLE ""Students"" ADD COLUMN IF NOT EXISTS ""TransportArea"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Students"" ADD COLUMN IF NOT EXISTS ""PreviousSchool"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Students"" ADD COLUMN IF NOT EXISTS ""TcNumber"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Students"" ADD COLUMN IF NOT EXISTS ""AdmissionDate"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Students"" ADD COLUMN IF NOT EXISTS ""Status"" varchar(255) NOT NULL DEFAULT 'Active';");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""DirectorName"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""DirectorPhone"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""PrincipalName"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""PrincipalPhone"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""Location"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""Email"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""AcademicYearStartMonth"" integer NOT NULL DEFAULT 4;");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""CurrentAcademicYear"" varchar(255) NOT NULL DEFAULT '';");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""Status"" varchar(255) NOT NULL DEFAULT 'Active';");
            migrationBuilder.Sql(@"ALTER TABLE ""AppUsers"" RENAME COLUMN IF EXISTS ""Password"" TO password;");
            migrationBuilder.Sql(@"ALTER TABLE ""AppUsers"" ADD COLUMN IF NOT EXISTS password varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""AppUsers"" RENAME COLUMN IF EXISTS ""Remarks"" TO remarks;");
            migrationBuilder.Sql(@"ALTER TABLE ""AppUsers"" ADD COLUMN IF NOT EXISTS remarks text;");
            migrationBuilder.Sql(@"ALTER TABLE ""StudentCharges"" RENAME COLUMN IF EXISTS ""Date"" TO date;");
            migrationBuilder.Sql(@"ALTER TABLE ""StudentCharges"" ADD COLUMN IF NOT EXISTS date varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""StudentCharges"" RENAME COLUMN IF EXISTS ""Remarks"" TO remarks;");
            migrationBuilder.Sql(@"ALTER TABLE ""StudentCharges"" ADD COLUMN IF NOT EXISTS remarks text;");

            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS ""TransportFees"" (
                ""Id"" varchar(255) PRIMARY KEY,
                ""SchoolId"" varchar(255) NOT NULL,
                ""Area"" varchar(255) NOT NULL,
                ""MonthlyFee"" numeric NOT NULL,
                ""Notes"" text
            ); ");

            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS ""FeeStructures"" (
                ""Id"" varchar(255) PRIMARY KEY,
                ""SchoolId"" varchar(255) NOT NULL,
                ""ClassId"" varchar(255) NOT NULL,
                ""ClassName"" varchar(255) NOT NULL,
                ""MonthlyTuitionFee"" numeric NOT NULL,
                ""Notes"" text
            ); ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Do not drop columns/tables in Down - keep migrations safe for production
        }
    }
}
