using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public partial class FinancialRepository
{
    public async Task<PagedResultDto<VehicleUtilizationReportRowDto>> GetVehicleUtilizationReportAsync(
        long tenantId,
        ReportFilterDto filter,
        CancellationToken ct = default)
    {
        var vehicleQuery = _context.Vehicles
            .AsNoTracking()
            .Where(v => v.TenantId == tenantId);

        if (filter.NormalizedSearch is { } s)
        {
            vehicleQuery = vehicleQuery.Where(v =>
                v.VehicleNumber.ToLower().Contains(s) ||
                (v.ModelName != null && v.ModelName.ToLower().Contains(s)));
        }

        var pageQuery = vehicleQuery
            .OrderBy(v => v.VehicleNumber)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(v => new VehicleUtilProjection
            {
                VehicleId = v.VehicleId,
                VehicleNumber = v.VehicleNumber,
                ModelName = v.ModelName,
                JobsCount = _context.JobVehicleLogs
                    .Where(l => l.TenantId == tenantId &&
                                l.VehicleId == v.VehicleId &&
                                l.Job != null &&
                                !l.Job.IsDelete &&
                                l.Job.JobStatus != JobStatusType.Cancelled)
                    .Select(l => l.JobId)
                    .Distinct()
                    .Count(),
                TotalJobRevenue = _context.JobVehicleLogs
                    .Where(l => l.TenantId == tenantId &&
                                l.VehicleId == v.VehicleId &&
                                l.Job != null &&
                                !l.Job.IsDelete &&
                                l.Job.JobStatus != JobStatusType.Cancelled)
                    .Sum(l => (decimal?)l.LineTotalAmount) ?? 0m,
                TotalExpenses = _context.Expenses
                    .Where(e => e.TenantId == tenantId && e.VehicleId == v.VehicleId)
                    .Sum(e => (decimal?)e.Amount) ?? 0m,
                MaintenanceCount = _context.VehicleMaintenanceRecords.Count(m => m.TenantId == tenantId && m.VehicleId == v.VehicleId)
            });

        var (projected, totalCount) = await PagedQueryHelper.ExecutePagedAsync(
            vehicleQuery,
            pageQuery,
            filter.NormalizedPageNumber,
            ct);

        var rows = projected.Select(item => new VehicleUtilizationReportRowDto
        {
            VehicleId = item.VehicleId,
            VehicleNumber = item.VehicleNumber,
            ModelName = item.ModelName,
            JobsCount = item.JobsCount,
            TotalJobRevenue = item.TotalJobRevenue,
            TotalExpenses = item.TotalExpenses,
            MaintenanceCount = item.MaintenanceCount,
            NetProfit = item.TotalJobRevenue - item.TotalExpenses
        }).ToList();

        return PagedResultDto<VehicleUtilizationReportRowDto>.Create(rows, totalCount, filter.NormalizedPageNumber, filter.NormalizedPageSize);
    }

    public async Task<PagedResultDto<DriverPayrollReportRowDto>> GetDriverPayrollReportAsync(
        long tenantId,
        ReportFilterDto filter,
        CancellationToken ct = default)
    {
        var staffQuery = _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId &&
                        !u.IsSystemUser &&
                        (_context.DriverOperatorDetails.Any(d => d.TenantId == tenantId && d.UserId == u.UserId) ||
                         _context.SalaryConfigs.Any(sc => sc.TenantId == tenantId && sc.UserId == u.UserId && sc.IsActive) ||
                         _context.JobCrewAssignments.Any(ca =>
                             ca.TenantId == tenantId &&
                             ca.UserId == u.UserId &&
                             ca.JobVehicleLog != null &&
                             !ca.JobVehicleLog.IsDelete &&
                             ca.JobVehicleLog.Job != null &&
                             !ca.JobVehicleLog.Job.IsDelete &&
                             ca.JobVehicleLog.Job.JobStatus != JobStatusType.Cancelled)));

        if (filter.NormalizedSearch is { } s)
        {
            staffQuery = staffQuery.Where(u =>
                u.Name.ToLower().Contains(s) ||
                u.PhoneNo.ToLower().Contains(s));
        }

        var pageQuery = staffQuery
            .OrderBy(u => u.Name)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(u => new DriverPayrollProjection
            {
                UserId = u.UserId,
                DriverName = u.Name,
                PhoneNo = u.PhoneNo,
                ConfiguredSalary = _context.SalaryConfigs
                    .Where(sc => sc.TenantId == tenantId && sc.UserId == u.UserId && sc.IsActive)
                    .OrderByDescending(sc => sc.IsTemporaryOverride)
                    .ThenByDescending(sc => sc.EffectiveFrom)
                    .ThenByDescending(sc => sc.SalaryConfigId)
                    .Select(sc => (decimal?)sc.SalaryAmount)
                    .FirstOrDefault(),
                SalaryBasis = _context.SalaryConfigs
                    .Where(sc => sc.TenantId == tenantId && sc.UserId == u.UserId && sc.IsActive)
                    .OrderByDescending(sc => sc.IsTemporaryOverride)
                    .ThenByDescending(sc => sc.EffectiveFrom)
                    .ThenByDescending(sc => sc.SalaryConfigId)
                    .Select(sc => (SalaryBasisType?)sc.SalaryBasis)
                    .FirstOrDefault(),
                CompletedJobs = _context.JobCrewAssignments
                    .Where(c => c.TenantId == tenantId &&
                                c.UserId == u.UserId &&
                                c.JobVehicleLog != null &&
                                !c.JobVehicleLog.IsDelete &&
                                c.JobVehicleLog.Job != null &&
                                !c.JobVehicleLog.Job.IsDelete &&
                                c.JobVehicleLog.Job.JobStatus == JobStatusType.Completed)
                    .Select(c => c.JobVehicleLog!.JobId)
                    .Distinct()
                    .Count(),
                TotalEarnedWages = _context.JobCrewAssignments
                    .Where(c => c.TenantId == tenantId &&
                                c.UserId == u.UserId &&
                                c.JobVehicleLog != null &&
                                !c.JobVehicleLog.IsDelete &&
                                c.JobVehicleLog.Job != null &&
                                !c.JobVehicleLog.Job.IsDelete &&
                                c.JobVehicleLog.Job.JobStatus != JobStatusType.Cancelled)
                    .Sum(c => (decimal?)(c.EarnedAmount + (c.BataAllowance ?? 0m))) ?? 0m,
                TotalPaidSalaryAndBonuses = _context.AmountTallies
                    .Where(t => t.TenantId == tenantId &&
                                t.UserId == u.UserId &&
                                (t.TransactionType == TransactionType.Salary || t.TransactionType == TransactionType.Bonus) &&
                                (!t.JobCrewId.HasValue ||
                                 (t.JobCrewAssignment != null &&
                                  !t.JobCrewAssignment.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog != null &&
                                  !t.JobCrewAssignment.JobVehicleLog.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog.Job != null &&
                                  !t.JobCrewAssignment.JobVehicleLog.Job.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog.Job.JobStatus != JobStatusType.Cancelled)))
                    .Sum(t => (decimal?)t.Amount) ?? 0m,
                TotalIncentives = _context.AmountTallies
                    .Where(t => t.TenantId == tenantId &&
                                t.UserId == u.UserId &&
                                (!t.JobCrewId.HasValue ||
                                 (t.JobCrewAssignment != null &&
                                  !t.JobCrewAssignment.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog != null &&
                                  !t.JobCrewAssignment.JobVehicleLog.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog.Job != null &&
                                  !t.JobCrewAssignment.JobVehicleLog.Job.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog.Job.JobStatus != JobStatusType.Cancelled)))
                    .Sum(t => t.Incentive ?? 0m),
                TotalDeductions = _context.AmountTallies
                    .Where(t => t.TenantId == tenantId &&
                                t.UserId == u.UserId &&
                                (t.TransactionType == TransactionType.Fine || t.TransactionType == TransactionType.Withdrawal) &&
                                (!t.JobCrewId.HasValue ||
                                 (t.JobCrewAssignment != null &&
                                  !t.JobCrewAssignment.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog != null &&
                                  !t.JobCrewAssignment.JobVehicleLog.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog.Job != null &&
                                  !t.JobCrewAssignment.JobVehicleLog.Job.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog.Job.JobStatus != JobStatusType.Cancelled)))
                    .Sum(t => (decimal?)t.Amount) ?? 0m
            });

        var (projected, totalCount) = await PagedQueryHelper.ExecutePagedAsync(
            staffQuery,
            pageQuery,
            filter.NormalizedPageNumber,
            ct);

        var rows = projected.Select(item => new DriverPayrollReportRowDto
        {
            UserId = item.UserId,
            DriverName = item.DriverName,
            PhoneNo = item.PhoneNo,
            ConfiguredSalary = item.ConfiguredSalary,
            SalaryType = item.SalaryBasis?.ToString(),
            CompletedJobs = item.CompletedJobs,
            TotalEarnedWages = item.TotalEarnedWages,
            TotalPaidSalaryAndBonuses = item.TotalPaidSalaryAndBonuses,
            TotalIncentives = item.TotalIncentives,
            TotalDeductions = item.TotalDeductions
        }).ToList();

        return PagedResultDto<DriverPayrollReportRowDto>.Create(rows, totalCount, filter.NormalizedPageNumber, filter.NormalizedPageSize);
    }

    private sealed class VehicleUtilProjection
    {
        public long VehicleId { get; init; }
        public required string VehicleNumber { get; init; }
        public string? ModelName { get; init; }
        public int JobsCount { get; init; }
        public decimal TotalJobRevenue { get; init; }
        public decimal TotalExpenses { get; init; }
        public int MaintenanceCount { get; init; }
    }

    private sealed class DriverPayrollProjection
    {
        public long UserId { get; init; }
        public required string DriverName { get; init; }
        public required string PhoneNo { get; init; }
        public decimal? ConfiguredSalary { get; init; }
        public SalaryBasisType? SalaryBasis { get; init; }
        public int CompletedJobs { get; init; }
        public decimal TotalEarnedWages { get; init; }
        public decimal TotalPaidSalaryAndBonuses { get; init; }
        public decimal TotalIncentives { get; init; }
        public decimal TotalDeductions { get; init; }
    }
}
