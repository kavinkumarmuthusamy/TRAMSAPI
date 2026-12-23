using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Interfaces;

public interface IIdentityRepository
{
    // Tenants
    Task<(IReadOnlyList<TenantMaster> Items, int TotalCount)> GetPagedTenantsAsync(long? scopedTenantId, PaginationFilterDto filter, CancellationToken ct = default);
    Task<TenantMaster?> GetTenantByIdAsync(long tenantId, CancellationToken ct = default);
    Task<bool> TenantCodeExistsAsync(string code, long? excludeTenantId = null, CancellationToken ct = default);
    Task<TenantMaster> AddTenantAsync(TenantMaster tenant, CancellationToken ct = default);
    Task UpdateTenantAsync(TenantMaster tenant, CancellationToken ct = default);

    // Users
    Task<(IReadOnlyList<User> Items, int TotalCount)> GetPagedUsersAsync(long tenantId, UserFilterDto filter, CancellationToken ct = default);
    Task<User?> GetUserByIdAsync(long tenantId, long userId, CancellationToken ct = default);
    Task<bool> UserEmailExistsAsync(string email, long? excludeUserId = null, CancellationToken ct = default);
    Task<User> AddUserAsync(User user, IReadOnlyList<long>? roleIds, long createdBy, bool includeSystemRoles = false, bool includeDeveloperRole = false, CancellationToken ct = default);
    Task UpdateUserAsync(User user, IReadOnlyList<long>? roleIds, long updatedBy, bool includeSystemRoles = false, bool includeDeveloperRole = false, CancellationToken ct = default);
    Task DeleteUserAsync(User user, CancellationToken ct = default);

    // Roles
    Task<(IReadOnlyList<Role> Items, int TotalCount)> GetPagedRolesAsync(long tenantId, PaginationFilterDto filter, bool includeSystemRoles = false, bool includeDeveloperRole = false, CancellationToken ct = default);
    Task<Role?> GetRoleByIdAsync(long tenantId, long roleId, CancellationToken ct = default);
    Task<IReadOnlyList<Role>> GetRolesByIdsAsync(long tenantId, IReadOnlyList<long> roleIds, CancellationToken ct = default);
    Task<bool> UserHasSystemRoleAsync(long userId, CancellationToken ct = default);
    Task<bool> RoleNameExistsAsync(long tenantId, string roleName, long? excludeRoleId = null, CancellationToken ct = default);
    Task<Role> AddRoleAsync(Role role, CancellationToken ct = default);
    Task UpdateRoleAsync(Role role, CancellationToken ct = default);

    // UserRoleMappings
    Task<(IReadOnlyList<UserRoleMapping> Items, int TotalCount)> GetPagedUserRolesAsync(long tenantId, PaginationFilterDto filter, long? userId = null, long? roleId = null, bool includeSystemRoles = false, bool includeDeveloperRole = false, CancellationToken ct = default);
    Task<UserRoleMapping?> GetUserRoleByIdAsync(long tenantId, long userRoleId, CancellationToken ct = default);
    Task<bool> UserRoleExistsAsync(long tenantId, long userId, long roleId, CancellationToken ct = default);
    Task<UserRoleMapping> AddUserRoleAsync(UserRoleMapping mapping, CancellationToken ct = default);
    Task<IReadOnlyList<UserRoleMapping>> AssignUserRolesAsync(long tenantId, long userId, IReadOnlyList<long> roleIds, long actorUserId, CancellationToken ct = default);
    Task<IReadOnlyList<UserRoleMapping>> SyncUserRolesAsync(long tenantId, long userId, IReadOnlyList<long> roleIds, long actorUserId, bool includeSystemRoles = false, bool includeDeveloperRole = false, CancellationToken ct = default);
    Task UpdateUserRoleAsync(UserRoleMapping mapping, CancellationToken ct = default);

    // Drivers
    Task<(IReadOnlyList<DriverOperatorDetail> Items, int TotalCount)> GetPagedDriversAsync(long tenantId, DriverFilterDto filter, CancellationToken ct = default);
    Task<DriverOperatorDetail?> GetDriverByIdAsync(long tenantId, long driverOperatorId, CancellationToken ct = default);
    Task<DriverCreationCheckResult> GetDriverCreationCheckAsync(long tenantId, long userId, CancellationToken ct = default);
    Task<bool> DriverExistsForUserAsync(long tenantId, long userId, long? excludeDriverId = null, CancellationToken ct = default);
    Task<DriverOperatorDetail> AddDriverAsync(DriverOperatorDetail driver, CancellationToken ct = default);
    Task<DriverOperatorDetail> AddDriverWithoutReloadAsync(DriverOperatorDetail driver, CancellationToken ct = default);
    Task UpdateDriverAsync(DriverOperatorDetail driver, CancellationToken ct = default);
}

public sealed record DriverCreationCheckResult(
    bool UserExists,
    string? UserName,
    string? UserEmail,
    string? UserPhoneNo,
    bool DriverAlreadyExists);

public interface ITenantService
{
    Task<ServiceResult<PagedResultDto<TenantDto>>> GetAllAsync(PaginationFilterDto filter, CancellationToken ct = default);
    Task<ServiceResult<TenantDto>> GetByIdAsync(long id, CancellationToken ct = default);
    Task<ServiceResult<TenantDto>> CreateAsync(CreateTenantRequest request, long actorUserId, FileUploadInput? logoFile = null, CancellationToken ct = default);
    Task<ServiceResult<TenantDto>> UpdateAsync(long id, UpdateTenantRequest request, long actorUserId, FileUploadInput? logoFile = null, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteAsync(long id, CancellationToken ct = default);
}

public interface IUserService
{
    Task<ServiceResult<PagedResultDto<UserDto>>> GetAllAsync(long tenantId, UserFilterDto filter, CancellationToken ct = default);
    Task<ServiceResult<UserDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<ServiceResult<UserDto>> CreateAsync(long tenantId, long actorUserId, CreateUserRequest request, FileUploadInput? profileImageFile = null, CancellationToken ct = default);
    Task<ServiceResult<UserDto>> UpdateAsync(long tenantId, long id, long actorUserId, UpdateUserRequest request, FileUploadInput? profileImageFile = null, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default);
}

public interface IRoleService
{
    Task<ServiceResult<PagedResultDto<RoleDto>>> GetAllAsync(long tenantId, PaginationFilterDto filter, CancellationToken ct = default);
    Task<ServiceResult<RoleDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<ServiceResult<RoleDto>> CreateAsync(long tenantId, long actorUserId, CreateRoleRequest request, CancellationToken ct = default);
    Task<ServiceResult<RoleDto>> UpdateAsync(long tenantId, long id, UpdateRoleRequest request, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default);
}

public interface IUserRoleService
{
    Task<ServiceResult<PagedResultDto<UserRoleMappingDto>>> GetAllAsync(long tenantId, PaginationFilterDto filter, long? userId = null, long? roleId = null, CancellationToken ct = default);
    Task<ServiceResult<UserRoleMappingDto>> AssignAsync(long tenantId, long actorUserId, CreateUserRoleMappingRequest request, CancellationToken ct = default);
    Task<ServiceResult<List<UserRoleMappingDto>>> SyncAsync(long tenantId, long actorUserId, SyncUserRolesRequest request, CancellationToken ct = default);
    Task<ServiceResult<UserRoleMappingDto>> UpdateAsync(long tenantId, long id, long actorUserId, UpdateUserRoleMappingRequest request, CancellationToken ct = default);
    Task<ServiceResult<bool>> ToggleStatusAsync(long tenantId, long id, bool isActive, CancellationToken ct = default);
    Task<ServiceResult<bool>> RemoveAsync(long tenantId, long id, CancellationToken ct = default);
}

public interface IDriverService
{
    Task<ServiceResult<PagedResultDto<DriverOperatorDto>>> GetAllAsync(long tenantId, DriverFilterDto filter, CancellationToken ct = default);
    Task<ServiceResult<DriverOperatorDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<ServiceResult<DriverOperatorDto>> CreateAsync(long tenantId, long actorUserId, CreateDriverOperatorRequest request, DriverMediaFiles? files = null, CancellationToken ct = default);
    Task<ServiceResult<DriverOperatorDto>> UpdateAsync(long tenantId, long id, UpdateDriverOperatorRequest request, DriverMediaFiles? files = null, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default);
}
