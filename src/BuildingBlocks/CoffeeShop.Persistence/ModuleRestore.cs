#pragma warning disable CA2100 // identifiers (schema, table, column, sequence names) come from the catalog or are validated; they cannot be parameters
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CoffeeShop.Persistence;

/// <summary>Row counts of one table of a module schema before a restore.</summary>
public sealed record RestoreTable(string Name, long SourceRows, long TargetRows);

/// <summary>What <see cref="ModuleRestore.RestoreAsync"/> found or did.</summary>
/// <param name="Schema">The module schema.</param>
/// <param name="Tables">Its tables in the order they were filled, with the row counts found before.</param>
/// <param name="Applied">Whether the target was changed (false: a dry run).</param>
/// <param name="BackupSchema">Where the target's rows were kept before they were replaced (only when applied).</param>
public sealed record RestoreReport(string Schema, IReadOnlyList<RestoreTable> Tables, bool Applied, string? BackupSchema);

/// <summary>
/// Restores one module's schema from another database (a point-in-time restore of the server, T34) into the live
/// database, leaving every other module as it is: the module's tables are emptied and filled with the source's rows,
/// and its sequences set to the source's values, in one transaction. The rows that were there are first copied to
/// <c>&lt;schema&gt;_pre_restore_&lt;yyyyMMddHHmm&gt;</c> (plain tables, no constraints), for comparison and rollback.
/// </summary>
/// <remarks>
/// Both sides must have the same migrations applied (the restore copies rows, not structure). Rows are copied with
/// binary <c>COPY</c>, so both servers must run the same Postgres major version (a PITR restore always does), tables
/// in foreign-key order. Run it with the host stopped: nothing else may write the schema meanwhile.
/// </remarks>
public static partial class ModuleRestore
{
    private const string HistoryTable = PersistenceExtensions.MigrationsHistoryTable;

    /// <summary>
    /// Compares the module's tables in <paramref name="source"/> and <paramref name="target"/> and, when
    /// <paramref name="apply"/> is set, replaces the target's rows with the source's.
    /// </summary>
    /// <exception cref="InvalidOperationException">Unknown schema, different migrations, or a table that cannot be ordered.</exception>
    public static async Task<RestoreReport> RestoreAsync(
        NpgsqlDataSource source, NpgsqlDataSource target, string schema, bool apply, ILogger logger, TimeProvider clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(clock);
        if (!SchemaName().IsMatch(schema))
        {
            throw new InvalidOperationException($"Invalid schema name '{schema}'.");
        }

        await using var from = await source.OpenConnectionAsync(cancellationToken);
        await using var to = await target.OpenConnectionAsync(cancellationToken);

        var sourceMigrations = await MigrationsAsync(from, schema, "source", cancellationToken);
        var targetMigrations = await MigrationsAsync(to, schema, "target", cancellationToken);
        if (!sourceMigrations.SequenceEqual(targetMigrations, StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                $"Schema {schema}: the source has {sourceMigrations.Count} migration(s) up to '{sourceMigrations.LastOrDefault()}', the target "
                + $"{targetMigrations.Count} up to '{targetMigrations.LastOrDefault()}'. Migrate the restored server to the same migration first.");
        }

        var tables = await TablesInForeignKeyOrderAsync(from, schema, cancellationToken);
        var counts = new List<RestoreTable>(tables.Count);
        foreach (var table in tables)
        {
            counts.Add(new RestoreTable(table, await CountAsync(from, schema, table, cancellationToken), await CountAsync(to, schema, table, cancellationToken)));
        }

        if (!apply)
        {
            return new RestoreReport(schema, counts, Applied: false, BackupSchema: null);
        }

        var backup = $"{schema}_pre_restore_{clock.GetUtcNow():yyyyMMddHHmm}";
        await using (var transaction = await to.BeginTransactionAsync(cancellationToken))
        {
            await ExecuteAsync(to, $"""create schema "{backup}" """, cancellationToken);
            foreach (var table in tables)
            {
                await ExecuteAsync(to, $"""create table "{backup}"."{table}" as table "{schema}"."{table}" """, cancellationToken);
            }

            if (tables.Count > 0)
            {
                await ExecuteAsync(to, $"truncate table {string.Join(", ", tables.Select(t => $"\"{schema}\".\"{t}\""))}", cancellationToken);
            }

            foreach (var table in tables)
            {
                var columns = string.Join(", ", (await ColumnsAsync(from, schema, table, cancellationToken)).Select(c => $"\"{c}\""));
                await using (var reader = await from.BeginRawBinaryCopyAsync(
                    $"""copy (select {columns} from "{schema}"."{table}") to stdout (format binary)""", cancellationToken))
                await using (var writer = await to.BeginRawBinaryCopyAsync(
                    $"""copy "{schema}"."{table}" ({columns}) from stdin (format binary)""", cancellationToken))
                {
                    await reader.CopyToAsync(writer, cancellationToken);
                }

                LogTableRestored(logger, schema, table);
            }

            foreach (var (sequence, lastValue, isCalled) in await SequencesAsync(from, schema, cancellationToken))
            {
                await ExecuteAsync(
                    to,
                    $"""select setval('"{schema}"."{sequence}"', {lastValue.ToString(CultureInfo.InvariantCulture)}, {(isCalled ? "true" : "false")})""",
                    cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        foreach (var table in counts)
        {
            var now = await CountAsync(to, schema, table.Name, cancellationToken);
            if (now != table.SourceRows)
            {
                throw new InvalidOperationException($"Schema {schema}: table {table.Name} has {now} rows after the restore, the source {table.SourceRows}.");
            }
        }

        LogRestored(logger, schema, tables.Count, counts.Sum(c => c.SourceRows), backup);
        return new RestoreReport(schema, counts, Applied: true, BackupSchema: backup);
    }

    private static async Task<List<string>> MigrationsAsync(NpgsqlConnection connection, string schema, string side, CancellationToken ct)
    {
        await using var exists = new NpgsqlCommand("select to_regclass($1) is not null", connection);
        exists.Parameters.Add(new NpgsqlParameter { Value = $"\"{schema}\".\"{HistoryTable}\"" });
        if (await exists.ExecuteScalarAsync(ct) is not true)
        {
            throw new InvalidOperationException($"Schema {schema} has no migration history in the {side} database.");
        }

        return await ListAsync(connection, $"""select migration_id from "{schema}"."{HistoryTable}" order by 1""", ct);
    }

    /// <summary>Ordinary tables of the schema (not the migration history), parents before the tables that reference them.</summary>
    private static async Task<List<string>> TablesInForeignKeyOrderAsync(NpgsqlConnection connection, string schema, CancellationToken ct)
    {
        var tables = await ListAsync(connection, $"""
            select c.relname from pg_class c join pg_namespace n on n.oid = c.relnamespace
            where n.nspname = '{schema}' and c.relkind in ('r', 'p') and not c.relispartition and c.relname <> '{HistoryTable}'
            order by 1
            """, ct);
        var edges = new List<(string Child, string Parent)>();
        await using (var command = new NpgsqlCommand($"""
            select c.relname, p.relname from pg_constraint k
            join pg_class c on c.oid = k.conrelid join pg_class p on p.oid = k.confrelid
            join pg_namespace cn on cn.oid = c.relnamespace join pg_namespace pn on pn.oid = p.relnamespace
            where k.contype = 'f' and cn.nspname = '{schema}' and pn.nspname = '{schema}'
            """, connection))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                edges.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        if (edges.FirstOrDefault(e => e.Child == e.Parent) is { Child: not null } self)
        {
            throw new InvalidOperationException($"Table {schema}.{self.Child} references itself; the restore cannot order its rows.");
        }

        var ordered = new List<string>(tables.Count);
        var remaining = new SortedSet<string>(tables, StringComparer.Ordinal);
        while (remaining.Count > 0)
        {
            var ready = remaining.Where(t => !edges.Any(e => e.Child == t && remaining.Contains(e.Parent))).ToList();
            if (ready.Count == 0)
            {
                throw new InvalidOperationException($"Tables {string.Join(", ", remaining)} of {schema} reference each other in a cycle.");
            }

            ordered.AddRange(ready);
            remaining.ExceptWith(ready);
        }

        return ordered;
    }

    private static Task<List<string>> ColumnsAsync(NpgsqlConnection connection, string schema, string table, CancellationToken ct) =>
        ListAsync(connection, $"""
            select a.attname from pg_attribute a
            where a.attrelid = '"{schema}"."{table}"'::regclass and a.attnum > 0 and not a.attisdropped and a.attgenerated = ''
            order by a.attnum
            """, ct);

    private static async Task<List<(string Name, long LastValue, bool IsCalled)>> SequencesAsync(NpgsqlConnection connection, string schema, CancellationToken ct)
    {
        var result = new List<(string, long, bool)>();
        foreach (var sequence in await ListAsync(connection, $"select sequencename from pg_sequences where schemaname = '{schema}' order by 1", ct))
        {
            await using var command = new NpgsqlCommand($"""select last_value, is_called from "{schema}"."{sequence}" """, connection);
            await using var reader = await command.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            result.Add((sequence, reader.GetInt64(0), reader.GetBoolean(1)));
        }

        return result;
    }

    private static async Task<long> CountAsync(NpgsqlConnection connection, string schema, string table, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand($"""select count(*) from "{schema}"."{table}" """, connection);
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }

    private static async Task<List<string>> ListAsync(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var result = new List<string>();
        while (await reader.ReadAsync(ct))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    [GeneratedRegex("^[a-z_][a-z0-9_]*$")]
    private static partial Regex SchemaName();

    [LoggerMessage(Level = LogLevel.Information, Message = "Schema {Schema}: table {Table} restored")]
    private static partial void LogTableRestored(ILogger logger, string schema, string table);

    [LoggerMessage(Level = LogLevel.Information, Message = "Schema {Schema}: restored {Tables} tables ({Rows} rows); the previous rows are in {Backup}")]
    private static partial void LogRestored(ILogger logger, string schema, int tables, long rows, string backup);
}
