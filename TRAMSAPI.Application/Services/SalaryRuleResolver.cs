using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

/// <summary>
/// Shared salary rule priority resolver and wage calculator used by both Job Crew Assignment and Salary Config preview APIs.
/// </summary>
public static class SalaryRuleResolver
{
    public static ResolveSalaryRuleDto Resolve(
        IReadOnlyList<SalaryConfig> candidates,
        long userId,
        long roleId,
        long? vehicleId,
        long? vehicleTypeId,
        long? implementAssetId,
        DateOnly workDate)
    {
        var active = candidates
            .Where(c => c.IsActive && !c.IsDelete && c.EffectiveFrom <= workDate && (!c.EffectiveTo.HasValue || c.EffectiveTo.Value >= workDate))
            .ToList();

        if (active.Count == 0)
            return new ResolveSalaryRuleDto { Matched = false, MatchTier = "None" };

        // 1. Temporary Override matching user_id + role_id (prefer matching vehicle / vehicle type)
        var tempMatch = active
            .Where(c => c.IsTemporaryOverride
                        && c.UserId == userId
                        && c.RoleId == roleId
                        && (!c.VehicleId.HasValue || c.VehicleId == vehicleId)
                        && (!c.VehicleTypeId.HasValue || c.VehicleTypeId == vehicleTypeId))
            .OrderByDescending(c => (c.VehicleId.HasValue && c.VehicleId == vehicleId ? 4 : 0)
                                  + (c.VehicleTypeId.HasValue && c.VehicleTypeId == vehicleTypeId ? 2 : 0))
            .ThenByDescending(c => c.EffectiveFrom)
            .ThenByDescending(c => c.SalaryConfigId)
            .FirstOrDefault();

        if (tempMatch != null)
            return ToResult(tempMatch, "TemporaryOverride");

        var permanent = active.Where(c => !c.IsTemporaryOverride).ToList();

        // 2. Exact Permanent: user_id + vehicle_id + role_id
        if (vehicleId.HasValue)
        {
            var exactVehicle = permanent
                .Where(c => c.UserId == userId
                            && c.VehicleId == vehicleId
                            && c.RoleId == roleId
                            && (!c.ImplementAssetId.HasValue || c.ImplementAssetId == implementAssetId))
                .OrderByDescending(c => c.ImplementAssetId.HasValue ? 1 : 0)
                .ThenByDescending(c => c.EffectiveFrom)
                .ThenByDescending(c => c.SalaryConfigId)
                .FirstOrDefault();

            if (exactVehicle != null)
                return ToResult(exactVehicle, "ExactVehicle");
        }

        // 3. Person + Vehicle Type: user_id + vehicle_type_id + role_id
        if (vehicleTypeId.HasValue)
        {
            var personVehicleType = permanent
                .Where(c => c.UserId == userId
                            && !c.VehicleId.HasValue
                            && c.VehicleTypeId == vehicleTypeId
                            && c.RoleId == roleId
                            && (!c.ImplementAssetId.HasValue || c.ImplementAssetId == implementAssetId))
                .OrderByDescending(c => c.ImplementAssetId.HasValue ? 1 : 0)
                .ThenByDescending(c => c.EffectiveFrom)
                .ThenByDescending(c => c.SalaryConfigId)
                .FirstOrDefault();

            if (personVehicleType != null)
                return ToResult(personVehicleType, "PersonVehicleType");
        }

        // 4. Person Default: user_id + role_id (no vehicle constraint)
        var personDefault = permanent
            .Where(c => c.UserId == userId
                        && !c.VehicleId.HasValue
                        && !c.VehicleTypeId.HasValue
                        && c.RoleId == roleId
                        && (!c.ImplementAssetId.HasValue || c.ImplementAssetId == implementAssetId))
            .OrderByDescending(c => c.ImplementAssetId.HasValue ? 1 : 0)
            .ThenByDescending(c => c.EffectiveFrom)
            .ThenByDescending(c => c.SalaryConfigId)
            .FirstOrDefault();

        if (personDefault != null)
            return ToResult(personDefault, "PersonDefault");

        // 5. Fleet Default: vehicle / vehicle_type / global + role_id (user_id IS NULL)
        var fleetDefault = permanent
            .Where(c => !c.UserId.HasValue
                        && c.RoleId == roleId
                        && (!c.VehicleId.HasValue || c.VehicleId == vehicleId)
                        && (!c.VehicleTypeId.HasValue || c.VehicleTypeId == vehicleTypeId)
                        && (!c.ImplementAssetId.HasValue || c.ImplementAssetId == implementAssetId))
            .OrderByDescending(c => (c.VehicleId.HasValue && c.VehicleId == vehicleId ? 4 : 0)
                                  + (c.VehicleTypeId.HasValue && c.VehicleTypeId == vehicleTypeId ? 2 : 0)
                                  + (c.ImplementAssetId.HasValue && c.ImplementAssetId == implementAssetId ? 1 : 0))
            .ThenByDescending(c => c.EffectiveFrom)
            .ThenByDescending(c => c.SalaryConfigId)
            .FirstOrDefault();

        return fleetDefault != null
            ? ToResult(fleetDefault, "FleetDefault")
            : new ResolveSalaryRuleDto { Matched = false, MatchTier = "None" };
    }

    public static decimal CalculateEarnedAmount(
        SalaryBasisType basis,
        decimal rateApplied,
        decimal workedUnits,
        decimal lineTotalAmount)
    {
        return basis switch
        {
            SalaryBasisType.Monthly_Fixed => 0m,
            SalaryBasisType.Percentage_Of_Job_Amount => Math.Round(lineTotalAmount * (rateApplied / 100m), 2, MidpointRounding.AwayFromZero),
            SalaryBasisType.Fixed_Per_Job => Math.Round(rateApplied * (workedUnits > 0 ? workedUnits : 1m), 2, MidpointRounding.AwayFromZero),
            _ => Math.Round(workedUnits * rateApplied, 2, MidpointRounding.AwayFromZero)
        };
    }

    public static decimal InferWorkedUnitsIfNeeded(
        SalaryBasisType basis,
        decimal requestedWorkedUnits,
        IReadOnlyList<JobBillingItem> billingItems)
    {
        if (requestedWorkedUnits > 0)
            return requestedWorkedUnits;

        UnitsType? targetUnit = basis switch
        {
            SalaryBasisType.Per_Hour => UnitsType.Hours,
            SalaryBasisType.Per_Km => UnitsType.Kilometers,
            SalaryBasisType.Per_Trip => UnitsType.Trip,
            SalaryBasisType.Per_Ton => UnitsType.Ton,
            SalaryBasisType.Per_Bag => UnitsType.Bag,
            SalaryBasisType.Per_Acre => UnitsType.Acre,
            _ => null
        };

        if (targetUnit.HasValue)
        {
            var matchedQty = billingItems.Where(b => b.UnitType == targetUnit.Value).Sum(b => b.Quantity);
            if (matchedQty > 0)
                return matchedQty;
        }

        return 1m;
    }

    private static ResolveSalaryRuleDto ToResult(SalaryConfig config, string tier) => new()
    {
        Matched = true,
        SalaryConfigId = config.SalaryConfigId,
        MatchTier = tier,
        SalaryBasis = config.SalaryBasis,
        RateApplied = config.SalaryAmount,
        DefaultBata = config.DefaultBata ?? 0m,
        IsTemporaryOverride = config.IsTemporaryOverride,
        EffectiveFrom = config.EffectiveFrom,
        EffectiveTo = config.EffectiveTo,
        Notes = config.Notes
    };
}
