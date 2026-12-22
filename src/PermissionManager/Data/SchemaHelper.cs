using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace PermissionManager.Data;

/// <summary>
/// Keeps the package's tables up to date without migrations and without ever touching existing data:
/// creates the database if needed, creates missing tables (with their indexes) and adds missing columns
/// to existing tables. Newer package versions that add tables or columns upgrade existing databases this way.
/// Columns are never dropped, renamed or altered.
/// </summary>
internal static class SchemaHelper
{
    private const int MaxAttempts = 3;

    public static async Task EnsureTablesAsync(DbContext db, ILogger logger, CancellationToken ct)
    {
        if (!db.Database.IsRelational())
        {
            await db.Database.EnsureCreatedAsync(ct);
            return;
        }

        var creator = db.GetService<IRelationalDatabaseCreator>();
        if (!await creator.ExistsAsync(ct))
        {
            try
            {
                await creator.CreateAsync(ct);
                logger.LogInformation("PermissionManager: database created.");
            }
            catch (DbException)
            {
                // Another instance may have created it at the same time.
                if (!await creator.ExistsAsync(ct))
                    throw;
            }
        }

        // Several instances may start together and race to create the same tables: if a statement fails,
        // look at the database again and apply only what is still missing.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await ApplyMissingAsync(db, logger, ct);
                return;
            }
            catch (DbException ex) when (attempt < MaxAttempts)
            {
                logger.LogWarning(ex, "PermissionManager: schema update failed (attempt {Attempt}), probably another instance is updating it. Retrying.", attempt);
                await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt), ct);
            }
        }
    }

    private static async Task ApplyMissingAsync(DbContext db, ILogger logger, CancellationToken ct)
    {
        var model = db.GetService<IDesignTimeModel>().Model;
        var relationalModel = model.GetRelationalModel();

        var missingTables = new HashSet<(string Name, string? Schema)>();
        var missingColumns = new HashSet<(string Table, string? Schema, string Column)>();

        foreach (var table in relationalModel.Tables)
        {
            var columns = table.Columns.Select(c => c.Name).ToList();
            if (await ColumnsExistAsync(db, table.Name, table.Schema, columns, ct))
                continue;

            if (!await TableExistsAsync(db, table.Name, table.Schema, ct))
            {
                missingTables.Add((table.Name, table.Schema));
                continue;
            }

            foreach (var column in columns)
            {
                if (!await ColumnsExistAsync(db, table.Name, table.Schema, new[] { column }, ct))
                    missingColumns.Add((table.Name, table.Schema, column));
            }
        }

        if (missingTables.Count == 0 && missingColumns.Count == 0)
            return;

        var differences = db.GetService<IMigrationsModelDiffer>().GetDifferences(null, relationalModel);
        var operations = new List<MigrationOperation>();

        // 1) Missing tables, with their indexes
        operations.AddRange(differences.Where(op => op switch
        {
            EnsureSchemaOperation => true,
            CreateTableOperation t => missingTables.Contains((t.Name, t.Schema)),
            CreateIndexOperation i => missingTables.Contains((i.Table, i.Schema)),
            _ => false
        }));

        // 2) Missing columns of existing tables (taken from the table's full definition)
        foreach (var create in differences.OfType<CreateTableOperation>())
        {
            foreach (var column in create.Columns)
            {
                if (!missingColumns.Contains((create.Name, create.Schema, column.Name)))
                    continue;

                column.Table = create.Name;
                column.Schema = create.Schema;

                // Existing rows need a value: required columns without a default get the CLR default.
                if (!column.IsNullable && column.DefaultValue is null && column.DefaultValueSql is null && column.ComputedColumnSql is null)
                    column.DefaultValue = DefaultFor(column.ClrType);

                operations.Add(column);
            }
        }

        // 3) Indexes that use a newly added column
        operations.AddRange(differences.OfType<CreateIndexOperation>().Where(i =>
            !missingTables.Contains((i.Table, i.Schema))
            && i.Columns.Any(c => missingColumns.Contains((i.Table, i.Schema, c)))));

        var commands = db.GetService<IMigrationsSqlGenerator>().Generate(operations, model);
        await db.GetService<IMigrationCommandExecutor>()
            .ExecuteNonQueryAsync(commands, db.GetService<IRelationalConnection>(), ct);

        if (missingTables.Count > 0)
            logger.LogInformation("PermissionManager: created missing tables: {Tables}",
                string.Join(", ", missingTables.Select(t => t.Name)));
        if (missingColumns.Count > 0)
            logger.LogInformation("PermissionManager: added missing columns: {Columns}",
                string.Join(", ", missingColumns.Select(c => c.Table + "." + c.Column)));
    }

    private static object DefaultFor(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string)) return string.Empty;
        if (type == typeof(DateTime)) return DateTime.UnixEpoch;
        if (type == typeof(DateTimeOffset)) return DateTimeOffset.UnixEpoch;
        if (type == typeof(byte[])) return Array.Empty<byte>();
        return Activator.CreateInstance(type)!;
    }

    private static Task<bool> TableExistsAsync(DbContext db, string table, string? schema, CancellationToken ct) =>
        CanQueryAsync(db, "SELECT 1 FROM " + Delimit(db, table, schema) + " WHERE 1 = 0", ct);

    private static Task<bool> ColumnsExistAsync(DbContext db, string table, string? schema, IReadOnlyCollection<string> columns, CancellationToken ct)
    {
        // Columns are qualified with a table alias: SQLite treats an unknown *unqualified* double-quoted
        // identifier as a string literal, so "SELECT "Missing" FROM t" would succeed for a missing column.
        var helper = db.GetService<ISqlGenerationHelper>();
        var alias = helper.DelimitIdentifier("t");
        var list = string.Join(", ", columns.Select(c => alias + "." + helper.DelimitIdentifier(c)));
        return CanQueryAsync(db, "SELECT " + list + " FROM " + Delimit(db, table, schema) + " " + alias + " WHERE 1 = 0", ct);
    }

    private static string Delimit(DbContext db, string table, string? schema) =>
        db.GetService<ISqlGenerationHelper>().DelimitIdentifier(table, schema);

    private static async Task<bool> CanQueryAsync(DbContext db, string sql, CancellationToken ct)
    {
        try
        {
#pragma warning disable EF1002 // identifiers come from the EF model and are delimited
            await db.Database.ExecuteSqlRawAsync(sql, ct);
#pragma warning restore EF1002
            return true;
        }
        catch (DbException)
        {
            return false;
        }
    }
}
