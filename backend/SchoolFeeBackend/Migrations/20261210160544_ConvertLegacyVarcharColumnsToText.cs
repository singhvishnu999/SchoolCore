using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolFeeBackend.Migrations
{
    /// <summary>
    /// The model maps every string to text, but the hand-written legacy migrations created some columns as varchar(255)
    /// (FeeStructures, TransportFees, the optional Schools contact columns, and on older databases several Students /
    /// AppUsers / StudentCharges columns). A longer value then failed with "value too long" (a 500) instead of being
    /// saved. No model change: this only aligns existing databases with the snapshot. varchar -> text is binary
    /// compatible in PostgreSQL (no table rewrite). Only the application's tables are touched (not the EF history table).
    /// </summary>
    public partial class ConvertLegacyVarcharColumnsToText : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DO $$
DECLARE col record;
BEGIN
    FOR col IN
        SELECT table_name, column_name
        FROM information_schema.columns
        WHERE table_schema = current_schema()
          AND data_type = 'character varying'
          AND table_name IN ('AppUsers', 'AuditLogEntries', 'ChargeRules', 'ChargeTypes', 'ClassRooms', 'FeeStructures',
                             'PaymentAllocations', 'Payments', 'RevokedTokens', 'Schools', 'StudentCharges', 'StudentDuplicateLogs',
                             'Students', 'TransportFees')
    LOOP
        EXECUTE format('ALTER TABLE %I ALTER COLUMN %I TYPE text', col.table_name, col.column_name);
    END LOOP;
END $$;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty: narrowing columns back to varchar(255) could fail or truncate data.
        }
    }
}
