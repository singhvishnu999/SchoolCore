using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolFeeBackend.Migrations
{
    /// <summary>
    /// Token revocation (AppUsers.SecurityStamp, RevokedTokens) and the two PaymentAllocations foreign keys.
    /// <para>
    /// The FKs are created with idempotent SQL instead of AddForeignKey: FK_PaymentAllocations_Payments_PaymentId has been
    /// in the model since the start but the hand-written early migrations never created it (databases created by those
    /// migrations lack it, older ones created by EnsureCreated have it). Financial rows are never deleted to make an FK
    /// fit: if orphan allocations exist, the FK is skipped with a NOTICE and must be added after the data is repaired.
    /// </para>
    /// </summary>
    public partial class SecurityStampRevokedTokensAndFks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SecurityStamp",
                table: "AppUsers",
                type: "text",
                nullable: false,
                defaultValue: "");

            // Every existing user gets a distinct random stamp (gen_random_uuid is built in since PostgreSQL 13). Tokens issued
            // before this migration carry no stamp and are rejected anyway, so their users simply sign in again.
            migrationBuilder.Sql(@"UPDATE ""AppUsers"" SET ""SecurityStamp"" = replace(gen_random_uuid()::text, '-', '') WHERE ""SecurityStamp"" = '';");
            migrationBuilder.Sql(@"ALTER TABLE ""AppUsers"" ALTER COLUMN ""SecurityStamp"" DROP DEFAULT;");

            migrationBuilder.CreateTable(
                name: "RevokedTokens",
                columns: table => new
                {
                    Jti = table.Column<string>(type: "text", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RevokedTokens", x => x.Jti);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RevokedTokens_ExpiresAt",
                table: "RevokedTokens",
                column: "ExpiresAt");

            migrationBuilder.Sql(AddForeignKeyIfMissingSql(
                constraintName: "FK_PaymentAllocations_Payments_PaymentId",
                column: "PaymentId",
                principalTable: "Payments",
                onDelete: "CASCADE"));

            migrationBuilder.Sql(AddForeignKeyIfMissingSql(
                constraintName: "FK_PaymentAllocations_StudentCharges_StudentChargeId",
                column: "StudentChargeId",
                principalTable: "StudentCharges",
                onDelete: "RESTRICT"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // FK_PaymentAllocations_Payments_PaymentId is part of the model from before this migration, so it is kept.
            migrationBuilder.Sql(@"ALTER TABLE ""PaymentAllocations"" DROP CONSTRAINT IF EXISTS ""FK_PaymentAllocations_StudentCharges_StudentChargeId"";");

            migrationBuilder.DropTable(
                name: "RevokedTokens");

            migrationBuilder.DropColumn(
                name: "SecurityStamp",
                table: "AppUsers");
        }

        /// <summary>
        /// Adds PaymentAllocations(<paramref name="column"/>) -> <paramref name="principalTable"/>("Id") unless a foreign key
        /// from PaymentAllocations to that table already exists (under any name). Skips with a NOTICE when orphan rows exist.
        /// </summary>
        private static string AddForeignKeyIfMissingSql(string constraintName, string column, string principalTable, string onDelete) => $@"
DO $$
DECLARE
    orphan_count bigint;
BEGIN
    IF EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conrelid = '""PaymentAllocations""'::regclass
          AND (conname = '{constraintName}' OR (contype = 'f' AND confrelid = '""{principalTable}""'::regclass))
    ) THEN
        RETURN;
    END IF;

    SELECT count(*) INTO orphan_count
    FROM ""PaymentAllocations"" a
    WHERE NOT EXISTS (SELECT 1 FROM ""{principalTable}"" p WHERE p.""Id"" = a.""{column}"");

    IF orphan_count > 0 THEN
        RAISE NOTICE 'Skipped creating {constraintName}: % PaymentAllocations row(s) reference a missing {principalTable} row. Repair the data, then add the constraint.', orphan_count;
        RETURN;
    END IF;

    ALTER TABLE ""PaymentAllocations""
        ADD CONSTRAINT ""{constraintName}"" FOREIGN KEY (""{column}"") REFERENCES ""{principalTable}"" (""Id"") ON DELETE {onDelete};
END $$;";
    }
}
