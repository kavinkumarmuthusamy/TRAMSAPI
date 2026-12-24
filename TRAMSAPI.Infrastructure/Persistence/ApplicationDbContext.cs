using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Common;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using TRAMSAPI.Infrastructure.Persistence.Seeds;

namespace TRAMSAPI.Infrastructure.Persistence;

public class ApplicationDbContext : DbContext
{
    private static readonly HashSet<string> SensitiveAuditProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(User.PasswordHash),
        nameof(UserOtpVerification.OtpHash),
        nameof(AccountNumber.AccountNo)
    };

    private readonly ICurrentUser? _currentUser;
    private readonly IBackgroundWriteQueue? _backgroundWriteQueue;
    private readonly List<DataAudit> _deferredTransactionAudits = new();
    private bool _isSavingAudit;

    public ApplicationDbContext(
        DbContextOptions<ApplicationDbContext> options,
        ICurrentUser? currentUser = null,
        IBackgroundWriteQueue? backgroundWriteQueue = null)
        : base(options)
    {
        _currentUser = currentUser;
        _backgroundWriteQueue = backgroundWriteQueue;
    }

    // Multi-Tenancy & Identity
    public DbSet<TenantMaster> TenantMasters => Set<TenantMaster>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRoleMapping> UserRoleMappings => Set<UserRoleMapping>();
    public DbSet<DriverOperatorDetail> DriverOperatorDetails => Set<DriverOperatorDetail>();
    public DbSet<MenuMaster> MenuMasters => Set<MenuMaster>();
    public DbSet<ActionMaster> ActionMasters => Set<ActionMaster>();
    public DbSet<AccessPermissionMapping> AccessPermissionMappings => Set<AccessPermissionMapping>();
    public DbSet<UserLoginHistory> UserLoginHistories => Set<UserLoginHistory>();
    public DbSet<UserOtpVerification> UserOtpVerifications => Set<UserOtpVerification>();
    public DbSet<MenuActionMapping> MenuActionMappings => Set<MenuActionMapping>();

    // Vehicle Management & Maintenance
    public DbSet<VehicleCategory> VehicleCategories => Set<VehicleCategory>();
    public DbSet<VehicleType> VehicleTypes => Set<VehicleType>();
    public DbSet<VehicleBrand> VehicleBrands => Set<VehicleBrand>();
    public DbSet<FuelType> FuelTypes => Set<FuelType>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<ImplementationMaster> ImplementationMasters => Set<ImplementationMaster>();
    public DbSet<ImplementAsset> ImplementAssets => Set<ImplementAsset>();
    public DbSet<MaintenanceType> MaintenanceTypes => Set<MaintenanceType>();
    public DbSet<VehicleMaintenanceRecord> VehicleMaintenanceRecords => Set<VehicleMaintenanceRecord>();
    public DbSet<ExpenseCategory> ExpenseCategories => Set<ExpenseCategory>();
    public DbSet<Expense> Expenses => Set<Expense>();

    // Job Management & Financials
    public DbSet<RateCard> RateCards => Set<RateCard>();
    public DbSet<RateCardItem> RateCardItems => Set<RateCardItem>();
    public DbSet<Job> Jobs => Set<Job>();
    public DbSet<JobVehicleLog> JobVehicleLogs => Set<JobVehicleLog>();
    public DbSet<JobBillingItem> JobBillingItems => Set<JobBillingItem>();
    public DbSet<JobCrewAssignment> JobCrewAssignments => Set<JobCrewAssignment>();
    public DbSet<AdditionalJob> AdditionalJobs => Set<AdditionalJob>();
    public DbSet<JobPayment> JobPayments => Set<JobPayment>();
    public DbSet<AccountNumber> AccountNumbers => Set<AccountNumber>();
    public DbSet<AmountTally> AmountTallies => Set<AmountTally>();
    public DbSet<SalaryConfig> SalaryConfigs => Set<SalaryConfig>();

    // System & Auditing
    public DbSet<TableList> TablesList => Set<TableList>();
    public DbSet<DataAudit> DataAudits => Set<DataAudit>();
    public DbSet<ErrorLog> ErrorLogs => Set<ErrorLog>();

    // TRAMS AI
    public DbSet<AiConversation> AiConversations => Set<AiConversation>();
    public DbSet<AiMessage> AiMessages => Set<AiMessage>();
    public DbSet<AiActionProposal> AiActionProposals => Set<AiActionProposal>();
    public DbSet<AiFeedback> AiFeedbacks => Set<AiFeedback>();
    public DbSet<AiUsageLog> AiUsageLogs => Set<AiUsageLog>();
    public DbSet<AiAuditLog> AiAuditLogs => Set<AiAuditLog>();
    public DbSet<AiMediaAsset> AiMediaAssets => Set<AiMediaAsset>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Store all TRAMS tables inside the PostgreSQL 'trams' schema
        modelBuilder.HasDefaultSchema("trams");

        // Apply all individual entity configuration files from this assembly (including explicit soft-delete filters)
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);

        // Seed data for Table Master (TableList) from separate seed data file
        TableListSeedData.Seed(modelBuilder);

        // Seed initial Tenant, Developer Role, Admin User and UserRoleMapping
        UserSeedData.Seed(modelBuilder);

        // Seed hierarchical Menus, Actions, MenuActionMappings, and default Owner permissions
        MenuSeedData.Seed(modelBuilder);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        if (_isSavingAudit)
        {
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        ApplySoftDeleteRules();
        var pendingAudits = CapturePendingAuditEntries();

        if (pendingAudits.Count > 0 && pendingAudits.All(a => a.Entry.State != EntityState.Added))
        {
            // Updates and soft-deletes already have primary keys, so persist audits in the same round-trip.
            DataAudits.AddRange(BuildAuditEntities(pendingAudits));
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        var affectedRows = base.SaveChanges(acceptAllChangesOnSuccess);

        if (pendingAudits.Count > 0)
        {
            var auditRows = BuildAuditEntities(pendingAudits);
            if (_backgroundWriteQueue != null)
            {
                if (Database.CurrentTransaction != null)
                {
                    _deferredTransactionAudits.AddRange(auditRows);
                }
                else
                {
                    _backgroundWriteQueue.EnqueueDataAudits(auditRows);
                }
                return affectedRows;
            }

            _isSavingAudit = true;
            try
            {
                DataAudits.AddRange(auditRows);
                base.SaveChanges(acceptAllChangesOnSuccess);
            }
            finally
            {
                _isSavingAudit = false;
            }
        }

        return affectedRows;
    }

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        if (_isSavingAudit)
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        ApplySoftDeleteRules();
        var pendingAudits = CapturePendingAuditEntries();

        if (pendingAudits.Count > 0 && pendingAudits.All(a => a.Entry.State != EntityState.Added))
        {
            // Updates and soft-deletes already have primary keys, so persist audits in the same round-trip.
            await DataAudits.AddRangeAsync(BuildAuditEntities(pendingAudits), cancellationToken);
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        var affectedRows = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);

        if (pendingAudits.Count > 0)
        {
            var auditRows = BuildAuditEntities(pendingAudits);
            if (_backgroundWriteQueue != null)
            {
                if (Database.CurrentTransaction != null)
                {
                    _deferredTransactionAudits.AddRange(auditRows);
                }
                else
                {
                    _backgroundWriteQueue.EnqueueDataAudits(auditRows);
                }
                return affectedRows;
            }

            _isSavingAudit = true;
            try
            {
                await DataAudits.AddRangeAsync(auditRows, cancellationToken);
                await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            }
            finally
            {
                _isSavingAudit = false;
            }
        }

        return affectedRows;
    }

    internal async Task<int> SaveChangesAsAuditDirectAsync(CancellationToken cancellationToken = default)
    {
        _isSavingAudit = true;
        try
        {
            return await base.SaveChangesAsync(true, cancellationToken);
        }
        finally
        {
            _isSavingAudit = false;
        }
    }

    internal void FlushDeferredTransactionAudits()
    {
        if (_deferredTransactionAudits.Count == 0) return;
        var batch = _deferredTransactionAudits.ToArray();
        _deferredTransactionAudits.Clear();
        _backgroundWriteQueue?.EnqueueDataAudits(batch);
    }

    internal void ClearDeferredTransactionAudits() => _deferredTransactionAudits.Clear();

    private void ApplySoftDeleteRules()
    {
        foreach (var entry in ChangeTracker.Entries<ISoftDeletable>())
        {
            if (entry.State != EntityState.Deleted) continue;

            if (entry.Entity is Role role && role.IsSystemRole)
                throw new InvalidOperationException($"System role '{role.RoleName}' cannot be deleted.");

            if (entry.Entity is User user && user.IsSystemUser)
                throw new InvalidOperationException($"System user '{user.Name}' cannot be deleted.");

            entry.State = EntityState.Modified;
            entry.Entity.IsDelete = true;

            switch (entry.Entity)
            {
                case FuelType fuelType:
                    fuelType.Status = VehicleMasterStatus.Deleted;
                    break;
                case VehicleBrand brand:
                    brand.Status = VehicleMasterStatus.Deleted;
                    break;
                case VehicleCategory category:
                    category.Status = VehicleMasterStatus.Deleted;
                    break;
                case VehicleType vehicleType:
                    vehicleType.Status = VehicleMasterStatus.Deleted;
                    break;
            }
        }
    }

    private List<PendingAuditEntry> CapturePendingAuditEntries()
    {
        ChangeTracker.DetectChanges();
        var list = new List<PendingAuditEntry>();

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is DataAudit or ErrorLog or TableList or UserOtpVerification or UserLoginHistory)
                continue;

            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
                continue;

            var tableName = entry.Metadata.GetTableName() ?? entry.Metadata.ClrType.Name;
            if (tableName.Length > 150) tableName = tableName[..150];

            var action = ResolveAuditAction(entry);
            var oldValues = new Dictionary<string, object?>();
            var newValues = new Dictionary<string, object?>();
            var changedColumns = new List<string>();

            foreach (var prop in entry.Properties)
            {
                var propName = prop.Metadata.Name;
                if (SensitiveAuditProperties.Contains(propName))
                    continue;

                var colName = prop.Metadata.GetColumnName() ?? propName;

                switch (entry.State)
                {
                    case EntityState.Added:
                        newValues[colName] = prop.CurrentValue;
                        break;

                    case EntityState.Deleted:
                        oldValues[colName] = prop.OriginalValue;
                        break;

                    case EntityState.Modified:
                        if (!Equals(prop.OriginalValue, prop.CurrentValue))
                        {
                            changedColumns.Add(colName);
                            oldValues[colName] = prop.OriginalValue;
                            newValues[colName] = prop.CurrentValue;
                        }
                        break;
                }
            }

            if (entry.State == EntityState.Modified && changedColumns.Count == 0)
                continue;

            long? tenantId = _currentUser?.TenantId;
            if (!tenantId.HasValue)
            {
                var tenantProp = entry.Properties.FirstOrDefault(p => p.Metadata.Name == "TenantId");
                if (tenantProp?.CurrentValue is long tid)
                    tenantId = tid;
            }

            var joinedColumns = changedColumns.Count > 0 ? string.Join(",", changedColumns) : null;
            if (joinedColumns is { Length: > 500 }) joinedColumns = joinedColumns[..500];

            list.Add(new PendingAuditEntry
            {
                Entry = entry,
                TenantId = tenantId,
                UserId = _currentUser?.UserId,
                TableName = tableName,
                Action = action,
                OldValuesJson = oldValues.Count > 0 ? JsonSerializer.Serialize(oldValues) : null,
                NewValuesJson = newValues.Count > 0 ? JsonSerializer.Serialize(newValues) : null,
                ChangedColumns = joinedColumns
            });
        }

        return list;
    }

    private static List<DataAudit> BuildAuditEntities(List<PendingAuditEntry> pendingEntries)
    {
        var now = DateTime.UtcNow;
        var audits = new List<DataAudit>(pendingEntries.Count);

        foreach (var pending in pendingEntries)
        {
            var pkValues = pending.Entry.Metadata.FindPrimaryKey()?.Properties
                .Select(p => pending.Entry.Property(p.Name).CurrentValue?.ToString() ?? string.Empty)
                .ToList();

            var recordId = pkValues is { Count: > 0 } ? string.Join(",", pkValues) : "0";
            if (recordId.Length > 100) recordId = recordId[..100];

            audits.Add(new DataAudit
            {
                TenantId = pending.TenantId,
                TableName = pending.TableName,
                RecordId = recordId,
                Action = pending.Action,
                OldValues = pending.OldValuesJson,
                NewValues = pending.NewValuesJson,
                ChangedColumns = pending.ChangedColumns,
                UserId = pending.UserId,
                Timestamp = now
            });
        }

        return audits;
    }

    private static AuditActionType ResolveAuditAction(EntityEntry entry)
    {
        if (entry.State == EntityState.Added)
            return AuditActionType.INSERT;

        if (entry.State == EntityState.Deleted)
            return AuditActionType.DELETE;

        if (entry.Entity is ISoftDeletable)
        {
            var isDeleteProp = entry.Property(nameof(ISoftDeletable.IsDelete));
            if (isDeleteProp.IsModified && isDeleteProp.CurrentValue is true)
                return AuditActionType.DELETE;
        }

        return AuditActionType.UPDATE;
    }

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

    private sealed class PendingAuditEntry
    {
        public required EntityEntry Entry { get; init; }
        public long? TenantId { get; init; }
        public long? UserId { get; init; }
        public required string TableName { get; init; }
        public AuditActionType Action { get; init; }
        public string? OldValuesJson { get; init; }
        public string? NewValuesJson { get; init; }
        public string? ChangedColumns { get; init; }
    }
}
