# TRAMS — Runtime Wiring, Cross-Layer Contracts & Module Reference

**Document Version:** 3.0 (Updated `2026-12-28`)  
**Parent Architecture Doc:** [TRAMS_API_Layer_And_Folder_Structure.md](TRAMS_API_Layer_And_Folder_Structure.md)  
**AI System & Training Docs:** [AIDOCUMENT.md](AIDOCUMENT.md) & [TRAMS_AI_ENTRY_PLAYBOOK.md](TRAMS_AI_ENTRY_PLAYBOOK.md)

---

## 1. Runtime Dependency Injection & Background Workers

When `TRAMSAPI.Web` boots (`Program.cs`), the 4 layers wire together cleanly:

1. `builder.Services.AddApplicationServices()` (`TRAMSAPI.Application/DependencyInjection.cs`):
   - Binds all `31` `I*Service` interfaces to concrete scoped services in `TRAMSAPI.Application.Services` (organized across `Services/<Module>/` subfolders; namespace remains `TRAMSAPI.Application.Services` so DI and controllers stay decoupled from physical file splits).
2. `builder.Services.AddInfrastructureServices(builder.Configuration)` (`TRAMSAPI.Infrastructure/DependencyInjection.cs`):
   - Builds a pooled `NpgsqlDataSource` (`MinPoolSize = 5`, `MaxPoolSize = 60`, `ConnectionIdleLifetime = 300`, `ConnectionPruningInterval = 30`, `KeepAlive = 30`, `NoResetOnClose = true`).
   - Registers `IMemoryCache`, singleton `BackgroundWriteService` (`IBackgroundWriteQueue` / `ITramsEventBus`), and singleton `DatabaseWarmupService`.
   - Configures `ApplicationDbContext` (`MigrationsHistoryTable("tb_trams_ef_migrations_history", "trams")`, `EnableRetryOnFailure(3, 5s)`).
   - Registers all `18` logical repository interfaces (`Repositories/<Module>/` across `TRAMSAPI.Infrastructure.Repositories` and `TRAMSAPI.Infrastructure.Repositories.VehicleMaster`).
   - Registers infrastructure adapters: `IAccountNumberProtector`, `IIfscLookupService`, `IJwtTokenGenerator`, `IOtpNotificationService`, `ITranslationService`, and `ICloudinaryService`.
3. `TRAMSAPI.Web` registers `IHttpContextAccessor`, scoped `ICurrentUser` (`CurrentUser`), `BackgroundAuditHostedService`, and `DatabaseWarmupHostedService`.

---

## 2. Full Request Lifecycle (UI → API → Database → Event Bus)

```mermaid
sequenceDiagram
    autonumber
    participant UI as TRAMSUI (Page / CrudPanel)
    participant AX as Axios (services/api.ts)
    participant MW as ASP.NET Pipeline (Program.cs)
    participant CTRL as Controller (ApiControllerBase)
    participant SVC as Service (<Module>Service : BaseService)
    participant REPO as Repository (<Module>Repository)
    participant DB as ApplicationDbContext -> PostgreSQL
    participant BUS as BackgroundWriteService (ITramsEventBus)

    UI->>AX: crudService.create/getAll or multipart form upload
    AX->>MW: Authorization Bearer + X-Tenant-Id + Accept-Language

    Note over MW: 1. UseCors("AllowAll") & UseResponseCompression()<br/>2. GlobalExceptionMiddleware & UseStatusCodePages<br/>3. UseSwagger() & UseRateLimiter("LoginLimiter")<br/>4. UseAuthentication() (JWT)<br/>5. ActiveAccountValidationMiddleware (60s IMemoryCache)<br/>6. UseAuthorization()

    MW->>CTRL: Dispatch to [HttpGet/Post/Put/Patch/Delete] action
    CTRL->>CTRL: TryResolveTenantId / TryResolveMasterWriteContext / OpenedUploadScope
    CTRL->>SVC: Call domain service (ExecuteAsync + VersionedCacheHelper)
    SVC->>REPO: Run batched LINQ / NpgsqlBatch queries & validations
    REPO->>DB: SaveChangesAsync() inside ExecuteInTransactionAsync
    Note over DB: ApplySoftDeleteRules() sets IsDelete = true<br/>CapturePendingAuditEntries() diffs non-sensitive fields
    DB-->>REPO: Persisted entities / NpgsqlDataReader rows
    DB-->>BUS: PublishDataAudits / PublishMediaCleanup / PublishTenantCacheWarmup
    SVC-->>CTRL: ServiceResult<T> (StatusCode + ApiResponse<T>)
    CTRL-->>AX: Brotli/Gzip compressed JSON
    AX-->>UI: 2xx updates state/cache | 401 signs out | >=500 logs to /api/system/error-logs/client
```

---

## 3. Core Cross-Layer Contracts

1. **Tenant & User Context (`CurrentUser` ↔ `ICurrentUser` ↔ `ApiControllerBase`):**
   - `JwtTokenGenerator` embeds `sub`, `NameIdentifier`, `Name`, `user_id`, `tenant_id`, `is_system_user`, `phone_no`, optional `email`, and `ClaimTypes.Role`.
   - `ApiControllerBase` locks non-system users strictly to their JWT `tenant_id` (`403 Forbidden` on mismatch). Verified active `Developer` users (`is_system_user = true`) can inspect any tenant or edit global masters (`X-Tenant-Id: 0`).
2. **Uniform Result & Exception Pipeline (`BaseService` + `ServiceResult<T>` + `GlobalExceptionMiddleware`):**
   - Services execute inside `BaseService.ExecuteAsync(...)`, translating EF/PostgreSQL errors (`23505`, `23503`, `23502`, `22001`) cleanly into `ServiceResult<T>` HTTP codes (`200`, `201`, `400`, `401`, `403`, `404`, `408`, `409`, `500`, `503`).
   - Unhandled exceptions hit `GlobalExceptionMiddleware`, which publishes an `ErrorLog` to `ITramsEventBus` (non-blocking) and returns `ApiResponse.Fail(...)`.
3. **Automatic Soft-Delete, Redacted Auditing & Async Event Bus (`ApplicationDbContext` + `BackgroundWriteService`):**
   - All 36 entity configurations apply query filters (`!e.IsDelete`). `ApplicationDbContext` converts `EntityState.Deleted` on `ISoftDeletable` entities into soft deletes and generates `DataAudit` diffs with sensitive columns (`PasswordHash`, `OtpHash`, `AccountNo`) redacted.
   - `BackgroundWriteService` drains a bounded `Channel<object>` (capacity `4096`, batches up to `64`) in the background for `DataAudit`, `UserLoginHistory`, `ErrorLog`, stale Cloudinary deletions, and coalesced tenant dashboard cache warming.
4. **Cloud Media & Encryption:**
   - `OpenedUploadScope` safely tracks multipart file streams in controllers; `MediaUploadHelper` + `CloudinaryService` upload files in parallel and generate 10-minute signed URLs for private folders (`drivers`, `vehicle-documents`, `expenses`, `maintenance`).
   - `AccountNumberProtector` encrypts bank account numbers (`enc:v1:...`) with AES-GCM while masking `nonencrypted` (`********1234`).

---

## 4. Module-by-Module Cross-Layer File Map

Every domain module aligns cleanly across Domain, Application, Infrastructure, Web, and Frontend folders (every `.cs` source file `< 20 KB`):

![TRAMS AI — Parallel Hybrid OCR, Validations & Write Safety Pipeline](./images/trams-write-safety-meter-ocr.jpg)

| Domain Module | Domain (`Entities`) | Application (`DTOs`, `Interfaces`, `Services/<Module>`) | Infrastructure (`Repositories/<Module>`, `Services`, `Seeds`) | Web (`Controllers/<Module>`) | Frontend (`TRAMSUI`) |
|---|---|---|---|---|---|
| **Auth & Onboarding** | `TenantMaster`, `User`, `UserOtpVerification`, `UserLoginHistory` | `DTOs/Auth/*`, `DTOs/TenantRegistration/*`, `Interfaces/Auth/*`, `Interfaces/TenantRegistration/*`, `Services/Auth/AuthService*.cs`, `TenantRegistrationService.cs` | `Repositories/Auth/AuthRepository.cs`, `TenantRegistrationRepository.cs`, `JwtTokenGenerator`, `EmailNotificationService` | `Controllers/Auth/AuthController.cs`, `TenantRegistrationController.cs` | `auth.service.ts`, `authStore.ts`, `LoginPage`, `RegisterPage`, `ForgotPasswordPage` |
| **Tenants, Users, Roles & Drivers** | `TenantMaster`, `User`, `Role`, `UserRoleMapping`, `DriverOperatorDetail` | `DTOs/Identity/*`, `Interfaces/Identity/IIdentityModule.cs`, `Services/Identity/{Tenant,User,Role,UserRole,Driver}Service.cs`, `RoleVisibilityHelper.cs` | `Repositories/Identity/IdentityRepository.cs`, `IdentityRepository.RolesAndDrivers.cs`, `UserSeedData` (8 global roles) | `Controllers/Identity/{Tenants,Users,Roles,UserRoles,Drivers}Controller.cs` | `tenantsService`, `usersService`, `rolesService`, `userRolesService`, `driversService`, `OrganizationsPage`, `DriversPage` |
| **RBAC & Menus** | `MenuMaster`, `ActionMaster`, `MenuActionMapping`, `AccessPermissionMapping` | `DTOs/Menu/*`, `DTOs/AccessControl/*`, `Interfaces/Menu/*`, `Interfaces/AccessControl/*`, `Services/AccessControl/{Menu,Action,MenuAction,AccessPermission}Service*.cs`, `PermissionScopeHelper.cs` | `Repositories/AccessControl/MenuRepository.cs`, `AccessControlRepository.cs`, `AccessControlRepository.Permissions.cs`, `MenuSeedData` | `Controllers/AccessControl/{Menu,Actions,MenuActions,AccessPermissions}Controller.cs` | `menusService`, `actionsService`, `menuActionsService`, `accessPermissionsService`, `SettingsPage` |
| **Vehicle Master & Fleet** | `VehicleCategory`, `VehicleType`, `VehicleBrand`, `FuelType`, `Vehicle` | `DTOs/{VehicleCategories,VehicleTypes,VehicleBrands,FuelTypes,Vehicles}/*`, `Interfaces/VehicleMaster/*`, `Services/VehicleMaster/*Service.cs` | `Repositories/VehicleMaster/{VehicleCategory,VehicleType,VehicleBrand,FuelType,Vehicle}Repository.cs` | `Controllers/VehicleMaster/{VehicleCategories,VehicleTypes,VehicleBrands,FuelTypes,Vehicles}Controller.cs` | `vehicle*Service`, `vehiclesService`, `VehiclesPage` |
| **Implements** | `ImplementationMaster`, `ImplementAsset` | `DTOs/Implements/*`, `Interfaces/Implements/IImplementModule.cs`, `Services/Implements/ImplementServices.cs` | `Repositories/Implements/ImplementRepository.cs` | `Controllers/Implements/{ImplementationMasters,ImplementAssets}Controller.cs` | `implementationMastersService`, `implementAssetsService`, `ImplementsPage` |
| **Maintenance** | `MaintenanceType`, `VehicleMaintenanceRecord` | `DTOs/MaintenanceTypes/*`, `DTOs/VehicleMaintenanceRecords/*`, `Interfaces/Maintenance/*`, `Services/Maintenance/{MaintenanceType,VehicleMaintenanceRecord}Service.cs` | `Repositories/Maintenance/{MaintenanceType,VehicleMaintenanceRecord}Repository.cs` | `Controllers/Maintenance/{MaintenanceTypes,VehicleMaintenanceRecords}Controller.cs` | `maintenanceTypesService`, `maintenanceRecordsService`, `MaintenancePage` |
| **Expenses** | `ExpenseCategory`, `Expense` | `DTOs/Expenses/*`, `Interfaces/Expenses/*`, `Services/Expenses/{ExpenseCategory,Expense}Service.cs` | `Repositories/Expenses/{ExpenseCategory,Expense}Repository.cs` | `Controllers/Expenses/{ExpenseCategories,Expenses}Controller.cs` | `expenseCategoriesService`, `expensesService`, `ExpensesPage` |
| **Operations & Billing** | `RateCard`, `RateCardItem`, `Job`, `JobVehicleLog`, `JobBillingItem`, `JobCrewAssignment`, `AdditionalJob`, `JobPayment` | `DTOs/Operations/{RateCard,Job,AdditionalJob,JobPayment}Dtos.cs`, `Interfaces/Operations/IOperationsModule.cs`, `Services/Operations/{RateCard,AdditionalJob,JobPayment}Service.cs`, `JobService*.cs` | `Repositories/Operations/OperationsRepository*.cs` (8 partials w/ `NpgsqlBatch` projections & conflict/command splits) | `Controllers/Operations/{RateCards,Jobs,AdditionalJobs,JobPayments}Controller.cs` | `rateCardsService`, `jobsService`, `additionalJobsService`, `jobPaymentsService`, `JobsPage` |
| **Financials & Reports** | `AccountNumber`, `SalaryConfig`, `AmountTally` | `DTOs/Financials/*`, `Interfaces/Financials/IFinancialModule.cs`, `Services/Financials/{AccountNumber,AmountTally,SalaryConfig,Report}Service.cs`, `SalaryRuleResolver.cs` | `Repositories/Financials/FinancialRepository*.cs` (4 partials), `AccountNumberProtector`, `IfscLookupService` | `Controllers/Financials/{AccountNumbers,SalaryConfigs,AmountTallies,Reports}Controller.cs` | `accountNumbersService`, `salaryConfigsService`, `amountTalliesService`, `reportsService`, `FinancialsPage`, `ReportsPage`, `DashboardPage` |
| **System, Audits, Media & i18n** | `TableList`, `DataAudit`, `ErrorLog` | `DTOs/System/*`, `DTOs/Uploads/*`, `Interfaces/System/*`, `Interfaces/Common/Services/*`, `Services/System/SystemLogService.cs` | `Repositories/System/SystemLogRepository.cs`, `CloudinaryService`, `TranslationService`, `BackgroundWriteService`, `TableListSeedData` | `Controllers/System/{DataAudits,ErrorLogs,LoginHistories,Tables,Translation,Uploads}Controller.cs` | `systemLogsService`, `errorLogger.service.ts`, `translation.service.ts`, `AuditLogsPage` |
| **TRAMS AI Assistant & OCR** | `AiConversation`, `AiMessage`, `AiActionProposal`, `AiFeedback`, `AiUsageLog`, `AiAuditLog`, `AiMediaAsset` | `DTOs/AI/*`, `Interfaces/AI/*`, `Services/AI/*` (`AiChatService*`, `AiToolRegistry*`, `AiReadToolExecutor*`, `AiWritePreviewService*`, `AiWriteConfirmationService*`, `AiMeterService`, `AiFeedbackUsageService`) | `Repositories/AI/AiRepository*.cs`, `AiEngineClient.cs` -> `TRAMSAI` FastAPI | `Controllers/AI/AiController.cs` (`19` endpoints), `AiKeepAliveHostedService`, `AiRetentionHostedService` | `ai.service.ts`, `AiQuickDrawer`, `AiAssistantPage`, `AiProposalCard`, `AiMeterPhotoModal`, `AiVoiceOverlay`, `AiUsageAndGovernanceTab` |

---

## 5. Recipe: How to Add a New Module Across All Layers

Follow this bottom-up workflow and keep every new source file **`< 20 KB`** inside its matching `<Module>` folder:

1. **Domain (`TRAMSAPI.Domain`):** Add `Entities/<Entity>.cs` (implement `ISoftDeletable` when soft delete and `DataAudit` are required).
2. **Infrastructure Persistence (`TRAMSAPI.Infrastructure`):** Add `Persistence/Configurations/<Entity>Configuration.cs`, add `DbSet<Entity>` in `ApplicationDbContext.cs`, update `TableListSeedData.cs` if audited, and generate/apply an EF migration.
3. **Application Contracts & Service (`TRAMSAPI.Application`):** Add DTOs in `DTOs/<Module>/`, repository/service interfaces in `Interfaces/<Module>/`, implement `<Module>Service : BaseService` under `Services/<Module>/` (splitting into `partial class` or helper files if approaching `20 KB`), and register in `Application/DependencyInjection.cs`.
4. **Infrastructure Repository (`TRAMSAPI.Infrastructure`):** Implement `I<Module>Repository` under `Repositories/<Module>/` (splitting into `partial class` files if needed) and register in `Infrastructure/DependencyInjection.cs`.
5. **Web Controller (`TRAMSAPI.Web`):** Add `Controllers/<Module>/<Module>Controller : ApiControllerBase` using `TryResolveTenantId` / `OpenedUploadScope` and returning `FromServiceResult(...)`.
6. **Frontend (`TRAMSUI/src`):** Add TypeScript types in `types/index.ts`, service wrapper in `services/modules.service.ts`, page under `features/<module>/`, and routes in `constants/index.ts` and `routes/AppRoutes.tsx`.
