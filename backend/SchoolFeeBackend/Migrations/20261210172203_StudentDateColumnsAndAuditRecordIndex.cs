using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolFeeBackend.Migrations
{
    /// <summary>
    /// 1. Students.Dob and Students.AdmissionDate text -> date. Existing text is converted explicitly with the rules of
    ///    StudentDates.TryParseLenient: ISO yyyy-MM-dd (optionally with a time, which is dropped), yyyy/MM/dd, yyyy.MM.dd,
    ///    or day first dd-MM-yyyy, dd/MM/yyyy, dd.MM.yyyy, dd|MM|yyyy (one-digit day/month too). Blank -> null.
    ///    Every value in no known format, with a year outside 1900-2100 or that is not a calendar date (31/09/2021) is
    ///    listed (column, student id, admission no, value, reason) and the migration stops: nothing is silently nulled.
    /// 2. Index AuditLogEntries(RecordId, TableName) for the audit history of one record (a student's History tab).
    /// </summary>
    public partial class StudentDateColumnsAndAuditRecordIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Temporary parse function (dropped below): returns the date, or null and the reason it cannot be converted.
            // make_date rejects impossible dates instead of rolling them over.
            migrationBuilder.Sql(@"
CREATE FUNCTION schoolfee_parse_student_date(raw text, OUT result date, OUT problem text)
LANGUAGE plpgsql IMMUTABLE AS $fn$
DECLARE
    v text := btrim(raw);
    m text[];
    y int;
    mo int;
    d int;
BEGIN
    IF v IS NULL OR v = '' THEN
        RETURN;
    END IF;

    -- Year first: yyyy-MM-dd (optionally followed by a time, which is dropped), yyyy/MM/dd, yyyy.MM.dd.
    m := regexp_match(v, '^(\d{4})-(\d{1,2})-(\d{1,2})(?:[T ].*)?$');
    IF m IS NULL THEN
        m := regexp_match(v, '^(\d{4})[/.](\d{1,2})[/.](\d{1,2})$');
    END IF;
    IF m IS NOT NULL THEN
        y := m[1]::int; mo := m[2]::int; d := m[3]::int;
    ELSE
        -- Day first, as dates are written in India: dd-MM-yyyy, dd/MM/yyyy, dd.MM.yyyy, dd|MM|yyyy.
        m := regexp_match(v, '^(\d{1,2})[-/.|](\d{1,2})[-/.|](\d{4})$');
        IF m IS NULL THEN
            problem := 'not a date in a known format';
            RETURN;
        END IF;
        y := m[3]::int; mo := m[2]::int; d := m[1]::int;
    END IF;

    IF y < 1900 OR y > 2100 THEN
        problem := 'year outside 1900-2100';
        RETURN;
    END IF;

    BEGIN
        result := make_date(y, mo, d);
    EXCEPTION WHEN others THEN
        problem := 'not a valid calendar date';
    END;
END
$fn$;");

            migrationBuilder.Sql(@"
DO $$
DECLARE
    bad text;
    bad_count int;
BEGIN
    WITH problems AS (
        SELECT col, id, admission_no, val, (schoolfee_parse_student_date(val)).problem AS problem
        FROM (
            SELECT 'Students.Dob' AS col, ""Id"" AS id, ""AdmissionNo"" AS admission_no, ""Dob"" AS val FROM ""Students""
            UNION ALL
            SELECT 'Students.AdmissionDate', ""Id"", ""AdmissionNo"", ""AdmissionDate"" FROM ""Students""
        ) dates
    )
    SELECT (SELECT count(*) FROM problems WHERE problem IS NOT NULL),
           (SELECT string_agg(format('%s: student %s (admission no %s) has ""%s"" (%s)', col, id, admission_no, val, problem), '; ')
            FROM (SELECT * FROM problems WHERE problem IS NOT NULL ORDER BY col, admission_no, id LIMIT 50) listed)
    INTO bad_count, bad;

    IF bad_count > 0 THEN
        RAISE EXCEPTION 'Cannot convert student dates to the date type: % value(s) cannot be read: %. Accepted: dd-MM-yyyy, dd/MM/yyyy, dd.MM.yyyy, dd|MM|yyyy, yyyy-MM-dd (years 1900-2100). Correct these values (or clear them) and re-run the migration.', bad_count, bad;
    END IF;
END $$;");

            migrationBuilder.Sql(@"
ALTER TABLE ""Students""
    ALTER COLUMN ""Dob"" TYPE date USING (schoolfee_parse_student_date(""Dob"")).result,
    ALTER COLUMN ""AdmissionDate"" TYPE date USING (schoolfee_parse_student_date(""AdmissionDate"")).result;

DROP FUNCTION schoolfee_parse_student_date(text);");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogEntries_RecordId_TableName",
                table: "AuditLogEntries",
                columns: new[] { "RecordId", "TableName" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AuditLogEntries_RecordId_TableName",
                table: "AuditLogEntries");

            // Back to text, written yyyy-MM-dd (independent of the server's DateStyle).
            migrationBuilder.Sql(@"
ALTER TABLE ""Students""
    ALTER COLUMN ""Dob"" TYPE text USING to_char(""Dob"", 'YYYY-MM-DD'),
    ALTER COLUMN ""AdmissionDate"" TYPE text USING to_char(""AdmissionDate"", 'YYYY-MM-DD');");
        }
    }
}
