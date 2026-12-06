using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using SchoolFeeBackend.Tests.Infrastructure;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>The throwaway database is built purely from the migrations, so these check what a fresh install gets.</summary>
[Collection(ApiCollection.Name)]
public class SchemaIntegrityTests
{
    private readonly ApiFactory _factory;

    public SchemaIntegrityTests(ApiFactory factory) => _factory = factory;

    private Task<List<string[]>> QueryAsync(string sql) => _factory.WithDbAsync(async db =>
    {
        var connection = db.Database.GetDbConnection();
        await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await using DbDataReader reader = await command.ExecuteReaderAsync();
            var rows = new List<string[]>();
            while (await reader.ReadAsync())
            {
                rows.Add(Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i))!).ToArray());
            }

            return rows;
        }
        finally
        {
            await connection.CloseAsync();
        }
    });

    [Fact]
    public async Task Payment_allocations_have_both_foreign_keys()
    {
        var fks = (await QueryAsync(@"SELECT conname, pg_get_constraintdef(oid) FROM pg_constraint WHERE conrelid = '""PaymentAllocations""'::regclass AND contype = 'f'"))
            .ToDictionary(r => r[0], r => r[1]);

        Assert.Contains("REFERENCES \"Payments\"(\"Id\") ON DELETE CASCADE", fks["FK_PaymentAllocations_Payments_PaymentId"]);
        Assert.Contains("REFERENCES \"StudentCharges\"(\"Id\") ON DELETE RESTRICT", fks["FK_PaymentAllocations_StudentCharges_StudentChargeId"]);
    }

    [Fact]
    public async Task Security_stamp_is_required_has_no_default_and_is_set_for_every_user()
    {
        var column = Assert.Single(await QueryAsync(
            "SELECT is_nullable, COALESCE(column_default, '') FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'AppUsers' AND column_name = 'SecurityStamp'"));
        Assert.Equal("NO", column[0]);
        Assert.Equal("", column[1]);

        var stamps = await _factory.WithDbAsync(db => db.AppUsers.Select(u => u.SecurityStamp).ToListAsync());
        Assert.All(stamps, s => Assert.False(string.IsNullOrWhiteSpace(s)));
        Assert.Equal(stamps.Count, stamps.Distinct().Count());
    }

    [Fact]
    public async Task Revoked_tokens_table_exists_with_expiry_index()
    {
        var indexes = (await QueryAsync("SELECT indexname FROM pg_indexes WHERE tablename = 'RevokedTokens'")).Select(r => r[0]).ToList();
        Assert.Contains("PK_RevokedTokens", indexes);
        Assert.Contains("IX_RevokedTokens_ExpiresAt", indexes);
    }

    [Fact]
    public async Task The_model_has_no_pending_changes()
    {
        // A model change without a migration would make Migrate() leave the schema behind the code.
        var pending = await _factory.WithDbAsync(db => Task.FromResult(db.Database.GetPendingMigrations().ToList()));
        Assert.Empty(pending);
        var hasChanges = await _factory.WithDbAsync(db =>
        {
            var differ = db.GetService<IMigrationsModelDiffer>();
            var designTimeModel = db.GetService<IDesignTimeModel>();
            IModel snapshotModel = db.GetService<IMigrationsAssembly>().ModelSnapshot!.Model;
            if (snapshotModel is IMutableModel mutable) snapshotModel = mutable.FinalizeModel();
            snapshotModel = db.GetService<IModelRuntimeInitializer>().Initialize(snapshotModel, designTime: true);
            return Task.FromResult(differ.HasDifferences(snapshotModel.GetRelationalModel(), designTimeModel.Model.GetRelationalModel()));
        });
        Assert.False(hasChanges, "The EF model differs from the migrations snapshot: add a migration.");
    }
}
