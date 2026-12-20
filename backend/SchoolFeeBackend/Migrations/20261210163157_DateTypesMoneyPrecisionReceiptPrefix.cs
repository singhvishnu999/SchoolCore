using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolFeeBackend.Migrations
{
    /// <summary>
    /// 1. Business dates become real dates: StudentCharges.duedate / date and Payments.PaymentDate text -> date. Existing
    ///    text is converted explicitly (ISO yyyy-MM-dd, optionally with a time; yyyy/MM/dd; day-first dd-MM-yyyy,
    ///    dd/MM/yyyy, dd.MM.yyyy, dd|MM|yyyy). A value that is not a date in one of those formats (or a blank due date)
    ///    aborts the migration with a message naming the column, row and value: nothing is silently nulled.
    /// 2. Money columns become numeric(12,2). Values with more than 2 decimals or of 10,000,000,000 or more abort the
    ///    migration (listing them) instead of being rounded/overflowing.
    /// 3. Receipt numbers per school: Schools.ReceiptPrefix (backfilled from the name's initials, mirrored from
    ///    ReceiptPrefixes.DefaultFor / FirstFree), a ReceiptCounters row per school starting after the highest numeric
    ///    suffix of the school's existing receipts, and a unique index on Payments(SchoolId, ReceiptNo) (duplicates abort
    ///    the migration, listed). Existing receipt numbers are not changed.
    /// </summary>
    public partial class DateTypesMoneyPrecisionReceiptPrefix : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ---------------------------------------------------------------- 2. money: check, then numeric(12,2)
            migrationBuilder.Sql(@"
DO $$
DECLARE bad text;
BEGIN
    SELECT string_agg(format('%s.%s = %s (row %s)', tbl, col, val, id), '; ')
    INTO bad
    FROM (
        SELECT * FROM (
            SELECT 'StudentCharges' AS tbl, 'Amount' AS col, ""Amount"" AS val, ""Id"" AS id FROM ""StudentCharges""
            UNION ALL SELECT 'Payments', 'AmountReceived', ""AmountReceived"", ""Id"" FROM ""Payments""
            UNION ALL SELECT 'Payments', 'ConcessionGiven', ""ConcessionGiven"", ""Id"" FROM ""Payments""
            UNION ALL SELECT 'PaymentAllocations', 'AmountApplied', ""AmountApplied"", ""Id"" FROM ""PaymentAllocations""
            UNION ALL SELECT 'FeeStructures', 'MonthlyTuitionFee', ""MonthlyTuitionFee"", ""Id"" FROM ""FeeStructures""
            UNION ALL SELECT 'TransportFees', 'MonthlyFee', ""MonthlyFee"", ""Id"" FROM ""TransportFees""
            UNION ALL SELECT 'ChargeRules', 'Amount', ""Amount"", ""Id"" FROM ""ChargeRules""
            UNION ALL SELECT 'Students', 'AdmissionFee', ""AdmissionFee"", ""Id"" FROM ""Students"" WHERE ""AdmissionFee"" IS NOT NULL
        ) money
        WHERE val <> round(val, 2) OR abs(val) >= 10000000000
        ORDER BY tbl, col, id
        LIMIT 20
    ) offending;

    IF bad IS NOT NULL THEN
        RAISE EXCEPTION 'Cannot convert money columns to numeric(12,2): these values have more than 2 decimals or are 10,000,000,000 or more: %. Correct them and re-run the migration.', bad;
    END IF;
END $$;");

            migrationBuilder.AlterColumn<decimal>(
                name: "MonthlyFee",
                table: "TransportFees",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric");

            migrationBuilder.AlterColumn<decimal>(
                name: "AdmissionFee",
                table: "Students",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "StudentCharges",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric");

            migrationBuilder.AlterColumn<decimal>(
                name: "ConcessionGiven",
                table: "Payments",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric");

            migrationBuilder.AlterColumn<decimal>(
                name: "AmountReceived",
                table: "Payments",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric");

            migrationBuilder.AlterColumn<decimal>(
                name: "AmountApplied",
                table: "PaymentAllocations",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric");

            migrationBuilder.AlterColumn<decimal>(
                name: "MonthlyTuitionFee",
                table: "FeeStructures",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric");

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "ChargeRules",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric");

            // ---------------------------------------------------------------- 1. dates: text -> date
            // A temporary conversion function (dropped below): the USING clause needs per-format parsing, and errors must
            // name the offending row. make_date rejects impossible dates (e.g. 2026-02-30) instead of rolling them over.
            migrationBuilder.Sql(@"
CREATE FUNCTION schoolfee_legacy_text_to_date(raw text, source text, row_id text, required boolean) RETURNS date
LANGUAGE plpgsql AS $fn$
DECLARE
    v text := btrim(raw);
    m text[];
    y int;
    mo int;
    d int;
BEGIN
    IF v IS NULL OR v = '' THEN
        IF required THEN
            RAISE EXCEPTION 'Cannot convert % to a date: row % has no value (it is required). Set a date and re-run the migration.', source, row_id;
        END IF;
        RETURN NULL;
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
            RAISE EXCEPTION 'Cannot convert % to a date: row % has ""%"", which is not a date in a known format (yyyy-MM-dd, dd-MM-yyyy, dd/MM/yyyy). Correct it and re-run the migration.', source, row_id, raw;
        END IF;
        y := m[3]::int; mo := m[2]::int; d := m[1]::int;
    END IF;

    BEGIN
        RETURN make_date(y, mo, d);
    EXCEPTION WHEN others THEN
        RAISE EXCEPTION 'Cannot convert % to a date: row % has ""%"", which is not a valid calendar date. Correct it and re-run the migration.', source, row_id, raw;
    END;
END
$fn$;");

            migrationBuilder.Sql(@"
ALTER TABLE ""StudentCharges""
    ALTER COLUMN duedate TYPE date USING schoolfee_legacy_text_to_date(duedate, 'StudentCharges.duedate', ""Id"", true),
    ALTER COLUMN ""date"" TYPE date USING schoolfee_legacy_text_to_date(""date"", 'StudentCharges.date', ""Id"", false);

ALTER TABLE ""Payments""
    ALTER COLUMN ""PaymentDate"" TYPE date USING schoolfee_legacy_text_to_date(""PaymentDate"", 'Payments.PaymentDate', ""Id"", true);

DROP FUNCTION schoolfee_legacy_text_to_date(text, text, text, boolean);");

            // ---------------------------------------------------------------- 3. receipt prefix per school
            migrationBuilder.AddColumn<string>(
                name: "ReceiptPrefix",
                table: "Schools",
                type: "text",
                nullable: true);

            // Same rules as ReceiptPrefixes.DefaultFor + FirstFree: initials of the name's words (first letter A-Z of each
            // whitespace-separated word, upper-cased, at most 4); fewer than 2 initials -> first 3 letters of the name;
            // fewer than 2 letters -> SCH. Schools are processed in Id order and a prefix already taken gets 2, 3, ...
            // appended (cut to fit 6 characters).
            migrationBuilder.Sql(@"
DO $$
DECLARE
    s record;
    base text;
    candidate text;
    n int;
BEGIN
    FOR s IN SELECT ""Id"", ""Name"" FROM ""Schools"" ORDER BY ""Id"" LOOP
        base := upper(left(coalesce((
            SELECT string_agg(substring(w FROM '[A-Za-z]'), '' ORDER BY ord)
            FROM regexp_split_to_table(btrim(coalesce(s.""Name"", '')), '\s+') WITH ORDINALITY AS words(w, ord)), ''), 4));
        IF length(base) < 2 THEN
            base := upper(left(regexp_replace(coalesce(s.""Name"", ''), '[^A-Za-z]', '', 'g'), 3));
        END IF;
        IF length(base) < 2 THEN
            base := 'SCH';
        END IF;

        candidate := base;
        n := 2;
        WHILE EXISTS (SELECT 1 FROM ""Schools"" WHERE ""ReceiptPrefix"" = candidate) LOOP
            candidate := left(base, 6 - length(n::text)) || n::text;
            n := n + 1;
        END LOOP;

        UPDATE ""Schools"" SET ""ReceiptPrefix"" = candidate WHERE ""Id"" = s.""Id"";
    END LOOP;
END $$;

ALTER TABLE ""Schools"" ALTER COLUMN ""ReceiptPrefix"" SET NOT NULL;");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Schools_ReceiptPrefix",
                table: "Schools",
                sql: "\"ReceiptPrefix\" ~ '^[A-Z0-9]{2,6}$'");

            migrationBuilder.CreateIndex(
                name: "IX_Schools_ReceiptPrefix",
                table: "Schools",
                column: "ReceiptPrefix",
                unique: true);

            migrationBuilder.CreateTable(
                name: "ReceiptCounters",
                columns: table => new
                {
                    SchoolId = table.Column<string>(type: "text", nullable: false),
                    LastNumber = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptCounters", x => x.SchoolId);
                    table.ForeignKey(
                        name: "FK_ReceiptCounters_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalTable: "Schools",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Every school continues after the highest numeric suffix among its own existing receipt numbers (receipts
            // used to be one global RPS- sequence, so a school's next number can start well above 1).
            migrationBuilder.Sql(@"
INSERT INTO ""ReceiptCounters"" (""SchoolId"", ""LastNumber"")
SELECT s.""Id"", coalesce(max(substring(p.""ReceiptNo"" FROM '(\d+)$')::bigint), 0)::int
FROM ""Schools"" s
LEFT JOIN ""Payments"" p ON p.""SchoolId"" = s.""Id""
GROUP BY s.""Id"";");

            migrationBuilder.Sql(@"
DO $$
DECLARE dup text;
BEGIN
    SELECT string_agg(format('%s in school %s (%s payments)', ""ReceiptNo"", ""SchoolId"", copies), '; ')
    INTO dup
    FROM (
        SELECT ""SchoolId"", ""ReceiptNo"", count(*) AS copies
        FROM ""Payments""
        GROUP BY ""SchoolId"", ""ReceiptNo""
        HAVING count(*) > 1
        ORDER BY ""SchoolId"", ""ReceiptNo""
        LIMIT 20
    ) duplicates;

    IF dup IS NOT NULL THEN
        RAISE EXCEPTION 'Cannot add the unique index on Payments(SchoolId, ReceiptNo): duplicate receipt numbers exist: %. Renumber the duplicates and re-run the migration.', dup;
    END IF;
END $$;");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_SchoolId_ReceiptNo",
                table: "Payments",
                columns: new[] { "SchoolId", "ReceiptNo" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Payments_SchoolId_ReceiptNo",
                table: "Payments");

            migrationBuilder.DropTable(
                name: "ReceiptCounters");

            migrationBuilder.DropIndex(
                name: "IX_Schools_ReceiptPrefix",
                table: "Schools");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Schools_ReceiptPrefix",
                table: "Schools");

            migrationBuilder.DropColumn(
                name: "ReceiptPrefix",
                table: "Schools");

            // Back to the yyyy-MM-dd text the application used to store (independent of the server's DateStyle).
            migrationBuilder.Sql(@"
ALTER TABLE ""StudentCharges""
    ALTER COLUMN duedate TYPE text USING to_char(duedate, 'YYYY-MM-DD'),
    ALTER COLUMN ""date"" TYPE text USING to_char(""date"", 'YYYY-MM-DD');

ALTER TABLE ""Payments""
    ALTER COLUMN ""PaymentDate"" TYPE text USING to_char(""PaymentDate"", 'YYYY-MM-DD');");

            migrationBuilder.AlterColumn<decimal>(
                name: "MonthlyFee",
                table: "TransportFees",
                type: "numeric",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(12,2)",
                oldPrecision: 12,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "AdmissionFee",
                table: "Students",
                type: "numeric",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(12,2)",
                oldPrecision: 12,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "StudentCharges",
                type: "numeric",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(12,2)",
                oldPrecision: 12,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "ConcessionGiven",
                table: "Payments",
                type: "numeric",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(12,2)",
                oldPrecision: 12,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "AmountReceived",
                table: "Payments",
                type: "numeric",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(12,2)",
                oldPrecision: 12,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "AmountApplied",
                table: "PaymentAllocations",
                type: "numeric",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(12,2)",
                oldPrecision: 12,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "MonthlyTuitionFee",
                table: "FeeStructures",
                type: "numeric",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(12,2)",
                oldPrecision: 12,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "ChargeRules",
                type: "numeric",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(12,2)",
                oldPrecision: 12,
                oldScale: 2);
        }
    }
}
