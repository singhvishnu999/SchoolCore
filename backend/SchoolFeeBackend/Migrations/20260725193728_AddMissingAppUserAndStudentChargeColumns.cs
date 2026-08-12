using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolFeeBackend.Migrations
{
    /// <inheritdoc />
    public partial class AddMissingAppUserAndStudentChargeColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS ""AppUsers"" (
                ""Id"" text PRIMARY KEY,
                ""SchoolId"" text,
                ""Password"" text,
                ""Username"" text NOT NULL,
                ""Role"" text NOT NULL,
                ""Active"" boolean NOT NULL,
                ""LastLogin"" text,
                ""Remarks"" text
            );");

            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS ""AuditLogEntries"" (
                ""Id"" text PRIMARY KEY,
                ""SchoolId"" text NOT NULL,
                ""TableName"" text NOT NULL,
                ""RecordId"" text NOT NULL,
                ""Field"" text,
                ""OldValue"" text,
                ""NewValue"" text,
                ""ChangedBy"" text NOT NULL,
                ""ChangedAt"" text NOT NULL,
                ""Reason"" text
            );");

            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS ""ChargeRules"" (
                ""Id"" text PRIMARY KEY,
                ""SchoolId"" text NOT NULL,
                ""ClassId"" text,
                ""ClassName"" text NOT NULL,
                ""ChargeTypeId"" text NOT NULL,
                ""ChargeTypeName"" text NOT NULL,
                ""MonthIndex"" integer NOT NULL,
                ""Amount"" numeric NOT NULL,
                ""Mandatory"" boolean NOT NULL,
                ""Remarks"" text,
                ""AcademicYear"" text NOT NULL
            );");

            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS ""ChargeTypes"" (
                ""Id"" text PRIMARY KEY,
                ""Name"" text NOT NULL,
                ""IsRecurringMonthly"" boolean NOT NULL
            );");

            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS ""ClassRooms"" (
                ""Id"" text PRIMARY KEY,
                ""SchoolId"" text NOT NULL,
                ""Name"" text NOT NULL,
                ""SortOrder"" integer NOT NULL
            );");

            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS ""FeeStructures"" (
                ""Id"" text PRIMARY KEY,
                ""SchoolId"" text NOT NULL,
                ""ClassId"" text NOT NULL,
                ""ClassName"" text NOT NULL,
                ""MonthlyTuitionFee"" numeric NOT NULL,
                ""Notes"" text
            );");

            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS ""Payments"" (
                ""Id"" text PRIMARY KEY,
                ""SchoolId"" text NOT NULL,
                ""StudentId"" text NOT NULL,
                ""StudentName"" text NOT NULL,
                ""AdmissionNo"" integer NOT NULL,
                ""ClassName"" text NOT NULL,
                ""ReceiptNo"" text NOT NULL,
                ""PaymentDate"" text NOT NULL,
                ""AmountReceived"" numeric NOT NULL,
                ""ConcessionGiven"" numeric NOT NULL,
                ""Mode"" text NOT NULL,
                ""ReceivedBy"" text NOT NULL,
                ""Remarks"" text,
                ""Status"" text NOT NULL
            );");

            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS ""Schools"" (
                ""Id"" text PRIMARY KEY,
                ""Name"" text NOT NULL,
                ""Address"" text,
                ""AcademicYearStartMonth"" integer NOT NULL,
                ""Status"" text NOT NULL
            );");

            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""DirectorName"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""DirectorPhone"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""PrincipalName"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""PrincipalPhone"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""Location"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""Email"" varchar(255);");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""AcademicYearStartMonth"" integer NOT NULL DEFAULT 4;");
            migrationBuilder.Sql(@"ALTER TABLE ""Schools"" ADD COLUMN IF NOT EXISTS ""Status"" varchar(255) NOT NULL DEFAULT 'Active';");

            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS ""StudentCharges"" (
                ""Id"" text PRIMARY KEY,
                ""SchoolId"" text NOT NULL,
                ""StudentId"" text NOT NULL,
                ""ChargeTypeId"" text NOT NULL,
                ""ChargeTypeName"" text NOT NULL,
                ""date"" text,
                ""description"" text,
                ""remarks"" text,
                ""Amount"" numeric NOT NULL,
                ""dueDate"" text NOT NULL,
                ""academicYear"" text NOT NULL,
                ""status"" text NOT NULL
            );");

            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS ""Students"" (
                ""Id"" text PRIMARY KEY,
                ""SchoolId"" text NOT NULL,
                ""AdmissionNo"" integer NOT NULL,
                ""Name"" text NOT NULL,
                ""ClassId"" text NOT NULL,
                ""ClassName"" text NOT NULL,
                ""Dob"" text,
                ""FatherName"" text,
                ""MotherName"" text,
                ""Gender"" text,
                ""Address"" text,
                ""Village"" text,
                ""ContactNo"" text,
                ""TransportOpted"" boolean NOT NULL,
                ""TransportArea"" text,
                ""AdmissionFee"" numeric,
                ""PreviousSchool"" text,
                ""TcNumber"" text,
                ""BirthCertificateSubmitted"" boolean NOT NULL,
                ""AadhaarSubmitted"" boolean NOT NULL,
                ""Remarks"" text,
                ""AdmissionDate"" text,
                ""Status"" text NOT NULL
            );");

            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS ""TransportFees"" (
                ""Id"" text PRIMARY KEY,
                ""SchoolId"" text NOT NULL,
                ""Area"" text NOT NULL,
                ""MonthlyFee"" numeric NOT NULL,
                ""Notes"" text
            );");

            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS ""PaymentAllocations"" (
                ""Id"" text PRIMARY KEY,
                ""PaymentId"" text NOT NULL,
                ""StudentChargeId"" text NOT NULL,
                ""ChargeTypeName"" text NOT NULL,
                ""AmountApplied"" numeric NOT NULL
            );");

            migrationBuilder.Sql(@"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_AppUsers_Username"" ON ""AppUsers"" (""Username"");");
            migrationBuilder.Sql(@"CREATE INDEX IF NOT EXISTS ""IX_PaymentAllocations_PaymentId"" ON ""PaymentAllocations"" (""PaymentId"");");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppUsers");

            migrationBuilder.DropTable(
                name: "AuditLogEntries");

            migrationBuilder.DropTable(
                name: "ChargeRules");

            migrationBuilder.DropTable(
                name: "ChargeTypes");

            migrationBuilder.DropTable(
                name: "ClassRooms");

            migrationBuilder.DropTable(
                name: "FeeStructures");

            migrationBuilder.DropTable(
                name: "PaymentAllocations");

            migrationBuilder.DropTable(
                name: "Schools");

            migrationBuilder.DropTable(
                name: "StudentCharges");

            migrationBuilder.DropTable(
                name: "Students");

            migrationBuilder.DropTable(
                name: "TransportFees");

            migrationBuilder.DropTable(
                name: "Payments");
        }
    }
}
