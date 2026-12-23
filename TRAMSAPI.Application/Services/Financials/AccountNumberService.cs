using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public class AccountNumberService : BaseService, IAccountNumberService
{
    private static readonly Regex AccountDigitsRegex = new(@"^\d{6,20}$", RegexOptions.Compiled);
    private readonly IFinancialRepository _repo;
    private readonly IAccountNumberProtector _protector;
    private readonly IMemoryCache _memoryCache;

    public AccountNumberService(
        IFinancialRepository repo,
        IAccountNumberProtector protector,
        IMemoryCache memoryCache,
        ILogger<AccountNumberService> logger) : base(logger)
    {
        _repo = repo;
        _protector = protector;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<AccountNumberDto>>> GetAllAsync(long tenantId, long? userId, PaginationFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var suffix = $"u{userId}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Accounts,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedAccountsAsync(tenantId, userId, filter, ct);
                    return PagedResultDto<AccountNumberDto>.Create(items.Select(MapAccount).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);

            return ServiceResult<PagedResultDto<AccountNumberDto>>.Ok(paged);
        }, "retrieving bank accounts", ct);

    public Task<ServiceResult<AccountNumberDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.Accounts,
                tenantId,
                async () =>
                {
                    var entity = await _repo.GetAccountByIdAsync(tenantId, id, ct);
                    if (entity == null)
                        return null;

                    var userName = await _repo.GetUserNameByIdAsync(tenantId, entity.UserId, ct);
                    return MapAccount(entity, userName);
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<AccountNumberDto>.NotFound($"Bank account {id} not found.")
                : ServiceResult<AccountNumberDto>.Ok(dto);
        }, $"retrieving bank account {id}", ct);

    public Task<ServiceResult<AccountNumberDto>> CreateAsync(long tenantId, long actorUserId, CreateAccountNumberRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var userName = await _repo.GetUserNameByIdAsync(tenantId, request.UserId, ct);
            if (userName == null)
                return ServiceResult<AccountNumberDto>.NotFound($"User {request.UserId} not found.");

            var digits = request.AccountNo.Trim();
            if (!AccountDigitsRegex.IsMatch(digits))
                return ServiceResult<AccountNumberDto>.BadRequest("Enter a valid account number (6-20 digits).");

            var last4 = int.Parse(digits[^4..]);

            var entity = new AccountNumber
            {
                TenantId = tenantId,
                UserId = request.UserId,
                AccountNo = _protector.Encrypt(digits),
                Nonencrypted = last4,
                BankName = request.BankName.Trim(),
                IFSC = request.IFSC.Trim().ToUpperInvariant(),
                BranchName = request.BranchName.Trim(),
                MobileNumber = request.MobileNumber.Trim(),
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId
            };

            var created = await _repo.AddAccountAsync(entity, ct);
            TramsCacheInvalidator.OnAccountChanged(_memoryCache, tenantId);
            return ServiceResult<AccountNumberDto>.Created(MapAccount(created, userName), "Bank account added successfully.");
        }, "creating bank account", ct);

    public Task<ServiceResult<AccountNumberDto>> UpdateAsync(long tenantId, long id, UpdateAccountNumberRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetAccountByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<AccountNumberDto>.NotFound($"Bank account {id} not found.");

            if (!string.IsNullOrWhiteSpace(request.AccountNo))
            {
                var digits = request.AccountNo.Trim();
                if (!AccountDigitsRegex.IsMatch(digits))
                    return ServiceResult<AccountNumberDto>.BadRequest("Enter a valid account number (6-20 digits).");

                entity.AccountNo = _protector.Encrypt(digits);
                entity.Nonencrypted = int.Parse(digits[^4..]);
            }

            entity.BankName = request.BankName.Trim();
            entity.IFSC = request.IFSC.Trim().ToUpperInvariant();
            entity.BranchName = request.BranchName.Trim();
            entity.MobileNumber = request.MobileNumber.Trim();

            await _repo.UpdateAccountAsync(entity, ct);
            TramsCacheInvalidator.OnAccountChanged(_memoryCache, tenantId);
            var userName = await _repo.GetUserNameByIdAsync(tenantId, entity.UserId, ct);
            return ServiceResult<AccountNumberDto>.Ok(MapAccount(entity, userName), "Bank account updated successfully.");
        }, $"updating bank account {id}", ct);

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetAccountByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Bank account {id} not found.");

            entity.IsDelete = true;
            await _repo.UpdateAccountAsync(entity, ct);
            TramsCacheInvalidator.OnAccountChanged(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Bank account deleted successfully.");
        }, $"deleting bank account {id}", ct);

    private AccountNumberDto MapAccount(AccountNumber a) => MapAccount(a, null);

    private AccountNumberDto MapAccount(AccountNumber a, string? userName) => new()
    {
        AccountId = a.AccountId,
        TenantId = a.TenantId,
        UserId = a.UserId,
        UserName = a.User?.Name ?? userName,
        AccountNo = _protector.Mask(a),
        Nonencrypted = a.Nonencrypted,
        BankName = a.BankName,
        IFSC = a.IFSC,
        BranchName = a.BranchName,
        MobileNumber = a.MobileNumber,
        CreatedAt = a.CreatedAt
    };
}
