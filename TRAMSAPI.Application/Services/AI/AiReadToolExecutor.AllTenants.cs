using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public partial class AiReadToolExecutor
{
    private async Task<IReadOnlyList<(long TenantId, string BusinessName)>> ResolveTargetTenantsAsync(
        AiPermissionSnapshot permissions,
        Dictionary<string, object?> arguments,
        CancellationToken ct)
    {
        // Strict tenant isolation: non-Developers can ONLY access their single authenticated TenantId.
        if (!permissions.IsFullAccess)
        {
            return [(permissions.TenantId, permissions.CompanyName)];
        }

        var argTenantId = AiSecurityHelper.TryGetLong(arguments, "tenantId");
        var aiRepo = _serviceProvider.GetRequiredService<IAiRepository>();
        var activeTenants = await aiRepo.GetActiveTenantListAsync(ct);

        if (argTenantId.HasValue && argTenantId.Value > 0)
        {
            var match = activeTenants.FirstOrDefault(t => t.TenantId == argTenantId.Value);
            return match.TenantId > 0 ? [match] : [];
        }

        var argTenantName = AiSecurityHelper.TryGetString(arguments, "tenantName");
        if (!string.IsNullOrWhiteSpace(argTenantName))
        {
            var needle = argTenantName.Trim();
            return activeTenants
                .Where(t => t.BusinessName.Contains(needle, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (permissions.TenantId > 0)
        {
            return [(permissions.TenantId, permissions.CompanyName)];
        }

        return activeTenants.Take(25).ToList();
    }

    private async Task<(bool Succeeded, string OutputJson)> ExecuteScopedReadAsync<TItem>(
        AiPermissionSnapshot permissions,
        Dictionary<string, object?> arguments,
        Func<long, Task<ServiceResult<PagedResultDto<TItem>>>> fetchPerTenant,
        CancellationToken ct)
    {
        var targets = await ResolveTargetTenantsAsync(permissions, arguments, ct);
        if (targets.Count == 0)
        {
            return (true, JsonSerializer.Serialize(new
            {
                Items = Array.Empty<object>(),
                TotalCount = 0,
                Scope = permissions.IsAllTenantsScope ? "AllOrganizations" : "SingleOrganization"
            }));
        }

        if (targets.Count == 1 && !permissions.IsAllTenantsScope)
        {
            return WrapServiceResult(await fetchPerTenant(targets[0].TenantId));
        }

        var mergedItems = new JsonArray();
        var totalAcrossTenants = 0;

        foreach (var (tid, tName) in targets)
        {
            var res = await fetchPerTenant(tid);
            if (!res.Success || res.Data == null) continue;

            totalAcrossTenants += res.Data.TotalCount;
            foreach (var item in res.Data.Items)
            {
                if (mergedItems.Count >= 25) break;
                if (JsonSerializer.SerializeToNode(item) is JsonObject obj)
                {
                    obj["TenantName"] = tName;
                    mergedItems.Add(obj);
                }
            }
            if (mergedItems.Count >= 25) break;
        }

        var envelope = new JsonObject
        {
            ["Items"] = mergedItems,
            ["TotalCount"] = totalAcrossTenants,
            ["Scope"] = targets.Count > 1 ? "AllOrganizations" : targets[0].BusinessName
        };
        return (true, envelope.ToJsonString());
    }

    private async Task<(bool Succeeded, string OutputJson)> ExecuteFuzzyScopedReadAsync<TItem>(
        AiPermissionSnapshot permissions,
        Dictionary<string, object?> arguments,
        string? query,
        Func<long, string?, int, Task<ServiceResult<PagedResultDto<TItem>>>> fetchPage,
        Func<TItem, IEnumerable<string?>> candidateSelector,
        CancellationToken ct,
        int defaultPageSize = 15,
        int fallbackPageSize = 150)
    {
        var targets = await ResolveTargetTenantsAsync(permissions, arguments, ct);
        if (targets.Count == 0)
        {
            return (true, JsonSerializer.Serialize(new
            {
                Items = Array.Empty<object>(),
                TotalCount = 0,
                Scope = permissions.IsAllTenantsScope ? "AllOrganizations" : "SingleOrganization"
            }));
        }

        var trimmed = string.IsNullOrWhiteSpace(query) ? null : query.Trim();

        async Task<ServiceResult<PagedResultDto<TItem>>> FetchWithFuzzyFallback(long tid)
        {
            var direct = await fetchPage(tid, trimmed, defaultPageSize);
            if (!direct.Success || direct.Data == null || trimmed == null || trimmed.Length < 2 || direct.Data.Items.Count > 0)
                return direct;

            var broad = await fetchPage(tid, null, fallbackPageSize);
            if (!broad.Success || broad.Data == null || broad.Data.Items.Count == 0)
                return direct;

            var matched = AiFuzzyEntityMatcher.FilterAndRank(
                broad.Data.Items,
                trimmed,
                candidateSelector,
                maxResults: defaultPageSize);

            if (matched.Count == 0)
                return direct;

            return ServiceResult<PagedResultDto<TItem>>.Ok(new PagedResultDto<TItem>
            {
                Items = matched,
                TotalCount = matched.Count,
                PageNumber = 1,
                PageSize = defaultPageSize
            });
        }

        if (targets.Count == 1 && !permissions.IsAllTenantsScope)
        {
            return WrapServiceResult(await FetchWithFuzzyFallback(targets[0].TenantId));
        }

        var mergedItems = new JsonArray();
        var totalAcrossTenants = 0;

        foreach (var (tid, tName) in targets)
        {
            var res = await FetchWithFuzzyFallback(tid);
            if (!res.Success || res.Data == null) continue;

            totalAcrossTenants += res.Data.TotalCount;
            foreach (var item in res.Data.Items)
            {
                if (mergedItems.Count >= 25) break;
                if (JsonSerializer.SerializeToNode(item) is JsonObject obj)
                {
                    obj["TenantName"] = tName;
                    mergedItems.Add(obj);
                }
            }
            if (mergedItems.Count >= 25) break;
        }

        var envelope = new JsonObject
        {
            ["Items"] = mergedItems,
            ["TotalCount"] = totalAcrossTenants,
            ["Scope"] = targets.Count > 1 ? "AllOrganizations" : targets[0].BusinessName
        };
        return (true, envelope.ToJsonString());
    }

    private async Task<(bool Succeeded, string OutputJson)> ExecuteScopedListReadAsync<TItem>(
        AiPermissionSnapshot permissions,
        Dictionary<string, object?> arguments,
        Func<long, Task<ServiceResult<IReadOnlyList<TItem>>>> fetchPerTenant,
        CancellationToken ct)
    {
        var targets = await ResolveTargetTenantsAsync(permissions, arguments, ct);
        if (targets.Count == 0)
            return (true, "[]");

        if (targets.Count == 1 && !permissions.IsAllTenantsScope)
            return WrapServiceResult(await fetchPerTenant(targets[0].TenantId));

        var merged = new JsonArray();
        foreach (var (tid, tName) in targets)
        {
            var res = await fetchPerTenant(tid);
            if (!res.Success || res.Data == null) continue;
            foreach (var item in res.Data)
            {
                if (merged.Count >= 25) break;
                if (JsonSerializer.SerializeToNode(item) is JsonObject obj)
                {
                    obj["TenantName"] = tName;
                    merged.Add(obj);
                }
            }
            if (merged.Count >= 25) break;
        }
        return (true, merged.ToJsonString());
    }
}
