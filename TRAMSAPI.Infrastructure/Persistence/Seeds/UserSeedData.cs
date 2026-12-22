using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Infrastructure.Persistence.Seeds;

public static class UserSeedData
{
    public const long DeveloperRoleId = 1L;
    public const long OwnerRoleId = 2L;
    public const long ClientRoleId = 3L;
    public const long DriverRoleId = 4L;
    public const long OperatorRoleId = 5L;
    public const long HelperRoleId = 6L;
    public const long ConductorRoleId = 7L;
    public const long LoaderUnloaderRoleId = 8L;

    // Deterministic salt (29 chars) for password "Admin" so EF Core migration remains deterministic
    private static readonly string AdminPasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin", "$2a$11$e8xr3VpVy9w5RZZaH6N5qu");

    public static void Seed(ModelBuilder modelBuilder)
    {
        var seedDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // 1. Default Tenant
        modelBuilder.Entity<TenantMaster>().HasData(
            new TenantMaster
            {
                TenantId = 1,
                BusinessName = "NavShift System",
                TenantCode = "DEFAULT",
                CompanyEmail = "admin123@gmail.com",
                CompanyPhoneNo = "0000000000",
                IsActive = true,
                CreatedAt = seedDate
            }
        );

        // 2. Global Roles (TenantId = 0)
        modelBuilder.Entity<Role>().HasData(
            new Role
            {
                RoleId = DeveloperRoleId,
                TenantId = 0,
                RoleName = "Developer",
                Description = "Developer with system administrative privileges",
                IsSystemRole = true,
                IsActive = true,
                CreatedAt = seedDate
            },
            new Role
            {
                RoleId = OwnerRoleId,
                TenantId = 0,
                RoleName = "Owner",
                Description = "Primary owner of the registered organization",
                IsSystemRole = false,
                IsActive = true,
                CreatedAt = seedDate
            },
            new Role
            {
                RoleId = ClientRoleId,
                TenantId = 0,
                RoleName = "Client/Customer",
                Description = "Client / Customer with portal access",
                IsSystemRole = false,
                IsActive = true,
                CreatedAt = seedDate
            },
            new Role
            {
                RoleId = DriverRoleId,
                TenantId = 0,
                RoleName = "Driver",
                Description = "Driver / Operator with trip portal access",
                IsSystemRole = false,
                IsActive = true,
                CreatedAt = seedDate
            },
            new Role
            {
                RoleId = OperatorRoleId,
                TenantId = 0,
                RoleName = "Operator",
                Description = "Vehicle / equipment operator crew role",
                IsSystemRole = false,
                IsActive = true,
                CreatedAt = seedDate
            },
            new Role
            {
                RoleId = HelperRoleId,
                TenantId = 0,
                RoleName = "Helper",
                Description = "Job helper / assistant crew role",
                IsSystemRole = false,
                IsActive = true,
                CreatedAt = seedDate
            },
            new Role
            {
                RoleId = ConductorRoleId,
                TenantId = 0,
                RoleName = "Conductor",
                Description = "Trip conductor crew role",
                IsSystemRole = false,
                IsActive = true,
                CreatedAt = seedDate
            },
            new Role
            {
                RoleId = LoaderUnloaderRoleId,
                TenantId = 0,
                RoleName = "Loader/Unloader",
                Description = "Loader / unloader crew role",
                IsSystemRole = false,
                IsActive = true,
                CreatedAt = seedDate
            }
        );

        // 3. First User: Admin (Password: Admin hashed via BCrypt)
        modelBuilder.Entity<User>().HasData(
            new User
            {
                UserId = 1,
                TenantId = 1,
                Name = "Admin",
                Email = "admin123@gmail.com",
                PhoneNo = "0000000000",
                PasswordHash = AdminPasswordHash,
                IsSystemUser = true,    
                IsActive = true,
                CreatedAt = seedDate
            }
        );

        // 4. Assign User to Role
        modelBuilder.Entity<UserRoleMapping>().HasData(
            new UserRoleMapping
            {
                UserRoleId = 1,
                TenantId = 1,
                UserId = 1,
                RoleId = 1,
                IsActive = true,
                CreatedAt = seedDate
            }
        );
    }
}
