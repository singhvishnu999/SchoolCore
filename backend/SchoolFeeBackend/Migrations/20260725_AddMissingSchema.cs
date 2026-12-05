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
            // Safe, idempotent SQL to add missing columns/tables when migrating older DBs.
            // ALTER TABLE IF EXISTS / conditional renames keep this runnable on a fresh database regardless of the
            // order in which it runs relative to 20260725193728 (PostgreSQL has no RENAME COLUMN IF EXISTS).
            // Schools.CurrentAcademicYear is intentionally not added here: AddCurrentAcademicYearColumn adds it.
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Students"" ADD COLUMN IF NOT EXISTS ""AadhaarSubmitted"" boolean NOT NULL DEFAULT false;");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Students"" ADD COLUMN IF NOT EXISTS ""BirthCertificateSubmitted"" boolean NOT NULL DEFAULT false;");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Students"" ADD COLUMN IF NOT EXISTS ""AdmissionFee"" numeric;");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Students"" ADD COLUMN IF NOT EXISTS ""TransportOpted"" boolean NOT NULL DEFAULT false;");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Students"" ADD COLUMN IF NOT EXISTS ""TransportArea"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Students"" ADD COLUMN IF NOT EXISTS ""PreviousSchool"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Students"" ADD COLUMN IF NOT EXISTS ""TcNumber"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Students"" ADD COLUMN IF NOT EXISTS ""AdmissionDate"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Students"" ADD COLUMN IF NOT EXISTS ""Status"" varchar(255) NOT NULL DEFAULT 'Active';");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Schools"" ADD COLUMN IF NOT EXISTS ""DirectorName"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Schools"" ADD COLUMN IF NOT EXISTS ""DirectorPhone"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Schools"" ADD COLUMN IF NOT EXISTS ""PrincipalName"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Schools"" ADD COLUMN IF NOT EXISTS ""PrincipalPhone"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Schools"" ADD COLUMN IF NOT EXISTS ""Location"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Schools"" ADD COLUMN IF NOT EXISTS ""Email"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Schools"" ADD COLUMN IF NOT EXISTS ""AcademicYearStartMonth"" integer NOT NULL DEFAULT 4;");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""Schools"" ADD COLUMN IF NOT EXISTS ""Status"" varchar(255) NOT NULL DEFAULT 'Active';");
            migrationBuilder.Sql(@"DO $$ BEGIN IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'AppUsers' AND column_name = 'Password') AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'AppUsers' AND column_name = 'password') THEN ALTER TABLE ""AppUsers"" RENAME COLUMN ""Password"" TO password; END IF; END $$;");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""AppUsers"" ADD COLUMN IF NOT EXISTS password varchar(255);");
            migrationBuilder.Sql(@"DO $$ BEGIN IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'AppUsers' AND column_name = 'Remarks') AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'AppUsers' AND column_name = 'remarks') THEN ALTER TABLE ""AppUsers"" RENAME COLUMN ""Remarks"" TO remarks; END IF; END $$;");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""AppUsers"" ADD COLUMN IF NOT EXISTS remarks text;");
            migrationBuilder.Sql(@"DO $$ BEGIN IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'StudentCharges' AND column_name = 'Date') AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'StudentCharges' AND column_name = 'date') THEN ALTER TABLE ""StudentCharges"" RENAME COLUMN ""Date"" TO date; END IF; END $$;");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""StudentCharges"" ADD COLUMN IF NOT EXISTS date varchar(255);");
            migrationBuilder.Sql(@"DO $$ BEGIN IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'StudentCharges' AND column_name = 'Remarks') AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'StudentCharges' AND column_name = 'remarks') THEN ALTER TABLE ""StudentCharges"" RENAME COLUMN ""Remarks"" TO remarks; END IF; END $$;");
            migrationBuilder.Sql(@"DO $$ BEGIN IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'StudentCharges' AND column_name = 'dueDate') AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'StudentCharges' AND column_name = 'duedate') THEN ALTER TABLE ""StudentCharges"" RENAME COLUMN ""dueDate"" TO duedate; END IF; END $$;");
            migrationBuilder.Sql(@"DO $$ BEGIN IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'StudentCharges' AND column_name = 'academicYear') AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'StudentCharges' AND column_name = 'academicyear') THEN ALTER TABLE ""StudentCharges"" RENAME COLUMN ""academicYear"" TO academicyear; END IF; END $$;");
            migrationBuilder.Sql(@"ALTER TABLE IF EXISTS ""StudentCharges"" ADD COLUMN IF NOT EXISTS remarks text;");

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
