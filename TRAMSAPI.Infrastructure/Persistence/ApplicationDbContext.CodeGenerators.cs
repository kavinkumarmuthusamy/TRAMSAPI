using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace TRAMSAPI.Infrastructure.Persistence;

public partial class ApplicationDbContext
{
    internal Task<string> GenerateNextTenantCodeAsync(CancellationToken ct = default) =>
        GenerateNextCodeScalarAsync(
            scope: 1,
            tenantId: null,
            prefix: "TNT-",
            tableName: "trams.tb_trams_tenant_master",
            columnName: "tenant_code",
            acquireLock: true,
            ct);

    internal Task<string> GenerateNextJobKeyAsync(long tenantId, CancellationToken ct = default) =>
        GenerateNextCodeScalarAsync(
            scope: 2,
            tenantId: tenantId,
            prefix: "JOB-",
            tableName: "trams.tb_trams_job",
            columnName: "job_key",
            acquireLock: true,
            ct);

    internal Task<string> GenerateNextImplementCodeAsync(long tenantId, CancellationToken ct = default) =>
        GenerateNextCodeScalarAsync(
            scope: 3,
            tenantId: tenantId,
            prefix: "IMP-",
            tableName: "trams.tb_trams_implement_asset",
            columnName: "implement_code",
            acquireLock: true,
            ct);

    internal Task<string> PreviewNextImplementCodeAsync(long tenantId, CancellationToken ct = default) =>
        GenerateNextCodeScalarAsync(
            scope: 3,
            tenantId: tenantId,
            prefix: "IMP-",
            tableName: "trams.tb_trams_implement_asset",
            columnName: "implement_code",
            acquireLock: false,
            ct);

    private async Task<string> GenerateNextCodeScalarAsync(
        int scope,
        long? tenantId,
        string prefix,
        string tableName,
        string columnName,
        bool acquireLock,
        CancellationToken ct)
    {
        if (!Database.IsRelational())
        {
            IEnumerable<string?> existingCodes = scope switch
            {
                1 => await TenantMasters.AsNoTracking().Select(t => t.TenantCode).ToListAsync(ct),
                2 => await Jobs.AsNoTracking().Where(j => !tenantId.HasValue || j.TenantId == tenantId.Value).Select(j => j.JobKey).ToListAsync(ct),
                3 => await ImplementAssets.AsNoTracking().Where(a => !tenantId.HasValue || a.TenantId == tenantId.Value).Select(a => a.ImplementCode).ToListAsync(ct),
                _ => Array.Empty<string?>()
            };

            long maxInMem = 0;
            foreach (var code in existingCodes)
            {
                if (!string.IsNullOrWhiteSpace(code) &&
                    code.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                    long.TryParse(code[prefix.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) &&
                    num > maxInMem)
                {
                    maxInMem = num;
                }
            }

            return $"{prefix}{(maxInMem + 1).ToString("D4", CultureInfo.InvariantCulture)}";
        }

        var scopedTenant = tenantId ?? 0;
        var lockKey = unchecked(((long)scope << 48) | (scopedTenant & 0x0000_FFFF_FFFF_FFFFL));
        var substrStart = prefix.Length + 1;
        var pattern = $"^{prefix}[0-9]{{1,18}}$";
        var whereClause = tenantId.HasValue
            ? $"WHERE tenant_id = @tid AND {columnName} ~* @pat"
            : $"WHERE {columnName} ~* @pat";

        var sql = acquireLock
            ? $"WITH lock_acq AS (SELECT pg_advisory_xact_lock(@lockKey)) SELECT COALESCE(MAX(CAST(SUBSTRING({columnName} FROM {substrStart}) AS BIGINT)), 0) FROM {tableName}, lock_acq {whereClause};"
            : $"SELECT COALESCE(MAX(CAST(SUBSTRING({columnName} FROM {substrStart}) AS BIGINT)), 0) FROM {tableName} {whereClause};";

        var conn = Database.GetDbConnection();
        var shouldClose = conn.State != ConnectionState.Open;
        if (shouldClose)
        {
            await conn.OpenAsync(ct);
        }

        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = Database.CurrentTransaction?.GetDbTransaction();
            cmd.CommandText = sql;

            if (acquireLock)
            {
                cmd.Parameters.Add(new NpgsqlParameter("lockKey", lockKey));
            }
            if (tenantId.HasValue)
            {
                cmd.Parameters.Add(new NpgsqlParameter("tid", tenantId.Value));
            }
            cmd.Parameters.Add(new NpgsqlParameter("pat", pattern));

            var scalar = await cmd.ExecuteScalarAsync(ct);
            var max = scalar is null || scalar is DBNull ? 0L : Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
            return $"{prefix}{(max + 1).ToString("D4", CultureInfo.InvariantCulture)}";
        }
        finally
        {
            if (shouldClose)
            {
                await conn.CloseAsync();
            }
        }
    }
}
