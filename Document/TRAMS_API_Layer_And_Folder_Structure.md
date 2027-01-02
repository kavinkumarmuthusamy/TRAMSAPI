# TRAMS — API Layers, Folder Structure & Solution Architecture

**Document Version:** 3.0 (Updated `2026-12-28`)  
**Scope:** Complete Clean Architecture layer graph, project dependencies, and verified module folder layout (`<= 20 KB` source convention) across **`TRAMSAPI`** (`.NET 10.0`), **`TRAMSAI`** (`Python FastAPI`), and **`TRAMSUI`** (`React 18 + TypeScript + Vite`).  
**Companion References:**
- [AIDOCUMENT.md](AIDOCUMENT.md) — Complete TRAMS AI System Architecture, Token-Saving Strategy, Gap Audits & Write Safety Guide (`v4.0`)
- [TRAMS_API_Module_Reference.md](TRAMS_API_Module_Reference.md) — Runtime DI wiring, middleware sequence diagram, cross-layer contracts & module file mapping

![TRAMS Total System Architecture](./images/trams-total-system-architecture.jpg)

---

## 1. Architecture Overview & Layer Dependency Graph

`TRAMSAPI` follows **Clean Architecture** split into **4 runtime .NET projects** (plus `TRAMSAPI.OCR` scaffolding), paired with **`TRAMSUI`** and **PostgreSQL (`trams` schema)**. Dependencies strictly point **inward** toward `TRAMSAPI.Domain`.

```mermaid
flowchart TB
    subgraph UI["Frontend Layer — TRAMSUI (React 18 + Vite + TypeScript)"]
        UI_PAGES["13 Feature Modules & CrudPanel\n(src/features/*, src/components/*)"]
        UI_STORES["Zustand Stores\n(authStore, cacheStore, preferencesStore, toastStore)"]
        UI_SVC["API Clients, Translation & Error Logger\n(services/api.ts, modules.service.ts, errorLogger.service.ts)"]
        UI_PROXY["Dev / Preview Proxy (vite.config.ts)"]
    end

    subgraph WEB["Presentation / Host Layer — TRAMSAPI.Web"]
        PROG["Program.cs (Brotli/Gzip, CORS, RateLimiter, JWT, Swagger, /api/health)"]
        MW["Middleware (GlobalExceptionMiddleware, ActiveAccountValidationMiddleware)"]
        HOST["HostedServices (BackgroundAuditHostedService, DatabaseWarmupHostedService)"]
        CTRL_BASE["ApiControllerBase + CurrentUser + OpenedUploadScope"]
        CTRL["36 REST Controllers (Controllers/<Module>/*)"]
    end

    subgraph APP["Application Layer — TRAMSAPI.Application"]
        APP_DI["DependencyInjection.AddApplicationServices()"]
        APP_INT["Interfaces (Interfaces/<Module>/* & Interfaces/Common/Services/*)"]
        APP_DTO["DTOs, ApiResponse<T>, PagedResultDto<T>, ServiceResult<T>, CacheKeys"]
        APP_SVC["41 Service Files (Services/<Module>/*, <= 18 KB each)"]
    end

    subgraph INFRA["Infrastructure Layer — TRAMSAPI.Infrastructure"]
        INFRA_DI["DependencyInjection.AddInfrastructureServices()"]
        DBCTX["ApplicationDbContext (Npgsql DataSource Pool, Soft-Delete + DataAudit)"]
        CFG["36 Entity Configurations + 3 Seeders + 20 Migrations"]
        REPO["30 Repository Files (Repositories/<Module>/*, <= 14.72 KB each)"]
        EXT_SVC["Cloudinary, AccountNumberProtector (AES-GCM), IFSC, JWT, MailKit, Google GTX, BackgroundWriteService (ITramsEventBus)"]
    end

    subgraph DOM["Core Domain Layer — TRAMSAPI.Domain"]
        ENT["36 Domain Entities + ISoftDeletable"]
        ENUM["13 Domain Enums (int-backed)"]
    end

    PG[("PostgreSQL (Neon Pooler)\nSchema: trams (36 tb_trams_* tables)")]
    EXT["External Integrations\nCloudinary | Razorpay IFSC | MailKit SMTP | Google GTX"]

    UI_PAGES --> UI_STORES
    UI_PAGES --> UI_SVC
    UI_SVC --> UI_PROXY
    UI_PROXY -->|HTTP/HTTPS JSON or Multipart + Bearer JWT + X-Tenant-Id| PROG

    PROG --> MW --> CTRL --> CTRL_BASE
    PROG --> HOST
    CTRL --> APP_INT
    CTRL --> APP_DTO

    WEB -->|ProjectReference| APP
    WEB -->|ProjectReference| INFRA
    INFRA -->|ProjectReference| APP
    INFRA -->|ProjectReference| DOM
    APP -->|ProjectReference| DOM

    APP_SVC --> APP_INT
    APP_SVC --> ENT
    INFRA_DI --> REPO
    INFRA_DI --> DBCTX
    REPO --> DBCTX --> PG
    EXT_SVC --> EXT
```

### Project Reference & Package Matrix (`.csproj`)

| Project | Project References | Key NuGet Packages (`net10.0`) |
|---|---|---|
| `TRAMSAPI.Domain` | *(None)* | Pure C# entities, `ISoftDeletable`, 13 enums |
| `TRAMSAPI.Application` | `TRAMSAPI.Domain` | `BCrypt.Net-Next` (`4.2.0`), `Microsoft.Extensions.{Caching.Memory, Configuration.Abstractions, DependencyInjection.Abstractions, Logging.Abstractions}` (`10.0.0`) |
| `TRAMSAPI.Infrastructure` | `TRAMSAPI.Application`, `TRAMSAPI.Domain` | `Npgsql.EntityFrameworkCore.PostgreSQL` (`10.0.0`), `EF Core Design` (`10.0.0`), `CloudinaryDotNet` (`1.29.3`), `MailKit` (`5.0.0`), `BCrypt.Net-Next` (`4.2.0`), `System.IdentityModel.Tokens.Jwt` (`8.0.1`) |
| `TRAMSAPI.Web` | `TRAMSAPI.Application`, `TRAMSAPI.Infrastructure` | `Microsoft.AspNetCore.Authentication.JwtBearer` (`10.0.0`), `Microsoft.AspNetCore.OpenApi` (`8.0.1`), `Swashbuckle.AspNetCore` (`6.4.0`), `EF Core Design` (`10.0.0`), `System.Security.Cryptography.Pkcs` (`9.0.21`) |

> **Architectural Rule:** `TRAMSAPI.Application` never references EF Core or Npgsql; it communicates through `I*Repository`, `ICurrentUser`, `ITramsEventBus`, and storage/external interfaces. All non-generated `.cs` source files are kept strictly **`< 20 KB`** (`Services/` and `Repositories/` mirror the 10 module folders used by `Controllers/`).

---

## 2. Complete Folder Structure

### 2.1 Backend Solution (`TRAMSAPI/`)

```text
TRAMSAPI/
├── TRAMSAPI.sln
├── Document/                                     # Project, API, AI/OCR & schema specifications
│   ├── AIDOCUMENT.md
│   ├── Developerfile.txt
│   ├── FacingIssues.txt
│   ├── tablestructure.txt
│   ├── TRAMS_A_to_Z_Project_Document.md
│   ├── TRAMS_API_Layer_And_Folder_Structure.md
│   ├── TRAMS_API_Module_Reference.md
│   └── TRAMS_Authentication_Password_Recovery_Specification.pdf
│
├── TRAMSAPI.Domain/                              # [Layer 1] Core Entities & Enums (Zero dependencies)
│   ├── Common/ISoftDeletable.cs                  # Soft-delete marker (IsDelete)
│   ├── Entities/                                 # 36 PostgreSQL table entities (all <= 2 KB)
│   │   ├── TenantMaster.cs, User.cs, Role.cs, UserRoleMapping.cs, DriverOperatorDetail.cs
│   │   ├── MenuMaster.cs, ActionMaster.cs, MenuActionMapping.cs, AccessPermissionMapping.cs
│   │   ├── UserLoginHistory.cs, UserOtpVerification.cs
│   │   ├── VehicleCategory.cs, VehicleType.cs, VehicleBrand.cs, FuelType.cs, Vehicle.cs
│   │   ├── ImplementationMaster.cs, ImplementAsset.cs
│   │   ├── MaintenanceType.cs, VehicleMaintenanceRecord.cs
│   │   ├── ExpenseCategory.cs, Expense.cs
│   │   ├── RateCard.cs, RateCardItem.cs, Job.cs, JobVehicleLog.cs, JobBillingItem.cs, JobCrewAssignment.cs
│   │   ├── AdditionalJob.cs, JobPayment.cs
│   │   ├── AccountNumber.cs, AmountTally.cs, SalaryConfig.cs
│   │   └── TableList.cs, DataAudit.cs, ErrorLog.cs
│   └── Enums/                                    # 13 int-backed PostgreSQL enums
│       ├── AuditActionType.cs, ChargeType.cs, EventType.cs, HttpMethodType.cs, JobStatusType.cs
│       ├── OwnerShipType.cs, Purpose.cs, SalaryBasisType.cs, SettlementType.cs
│       └── Status.cs, TransactionType.cs, UnitsType.cs, VehicleMasterStatus.cs
│
├── TRAMSAPI.Application/                         # [Layer 2] Business Services, Contracts, Caching & DTOs
│   ├── DependencyInjection.cs                    # AddApplicationServices()
│   ├── Common/
│   │   ├── Caching/
│   │   │   ├── CacheKeys.cs                      # Standardized cache keys & TTL helpers
│   │   │   └── VersionedCacheHelper.cs           # Versioned cache invalidation + TramsEventBusHooks
│   │   └── Exceptions/AppException.cs            # HTTP-mapped domain exceptions
│   ├── Serialization/DateFormatJsonConverters.cs # dd-MM-yyyy / ISO DateOnly handling
│   ├── DTOs/                                     # Request, Response & Filter DTOs (Operations split into 4 files)
│   │   ├── Common/                               # ApiResponse<T>, PagedResultDto<T>, ServiceResult<T>
│   │   ├── Auth/, TenantRegistration/, Identity/, AccessControl/, Menu/
│   │   ├── VehicleCategories/, VehicleTypes/, VehicleBrands/, FuelTypes/, Vehicles/
│   │   ├── Implements/, MaintenanceTypes/, VehicleMaintenanceRecords/, Expenses/
│   │   ├── Operations/                           # RateCardDtos, JobDtos, AdditionalJobDtos, JobPaymentDtos
│   │   ├── Financials/, System/, Uploads/
│   ├── Interfaces/                               # Repository & Service contracts by module
│   │   ├── Common/Services/                      # ICurrentUser, ICloudinaryService, ITranslationService, ITramsEventBus / IBackgroundWriteQueue
│   │   ├── Auth/, TenantRegistration/, Identity/, AccessControl/, Menu/
│   │   ├── VehicleMaster/, Implements/, Maintenance/, Expenses/, Operations/, Financials/, System/
│   └── Services/                                 # 73 files across 12 module subfolders (namespace TRAMSAPI.Application.Services)
│       ├── Common/                               # BaseService.cs, MediaUploadHelper.cs
│       ├── Auth/                                 # AuthService.cs, AuthService.PasswordRecovery.cs, TenantRegistrationService.cs
│       ├── Identity/                             # TenantService.cs, UserService.cs, RoleVisibilityHelper.cs, RoleService.cs, UserRoleService.cs, DriverService.cs
│       ├── AccessControl/                        # MenuService.cs, ActionService.cs, MenuActionService.cs, PermissionScopeHelper.cs, AccessPermissionService.cs, AccessPermissionService.Writes.cs
│       ├── VehicleMaster/                        # VehicleCategoryService.cs, VehicleTypeService.cs, VehicleBrandService.cs, FuelTypeService.cs, VehicleService.cs
│       ├── Implements/                           # ImplementServices.cs
│       ├── Maintenance/                          # MaintenanceTypeService.cs, VehicleMaintenanceRecordService.cs
│       ├── Expenses/                             # ExpenseCategoryService.cs, ExpenseService.cs
│       ├── Operations/                           # RateCardService.cs, JobService.cs, JobService.Commands.cs, JobService.LogValidation.cs, JobService.LogAssetValidation.cs, JobService.LogItems.cs, AdditionalJobService.cs, JobPaymentService.cs
│       ├── Financials/                           # AccountNumberService.cs, AmountTallyService.cs, SalaryConfigService.cs, SalaryRuleResolver.cs, ReportService.cs
│       ├── System/                               # SystemLogService.cs
│       └── AI/                                   # 32 files: AiChatService*, AiMeterService.cs, AiPermissionChecker.cs, AiSecurityHelper.cs, AiFeedbackUsageService.cs, AiToolRegistry*, AiReadToolExecutor*, AiWritePreviewService*, AiWriteConfirmationService*
│
├── TRAMSAPI.Infrastructure/                      # [Layer 3] EF Core, PostgreSQL, Repositories & External Adapters
│   ├── DependencyInjection.cs                    # AddInfrastructureServices() + NpgsqlDataSource pooling
│   ├── Persistence/
│   │   ├── ApplicationDbContext.cs               # 36 DbSets (19.02 KB), soft-delete + async DataAudit interception
│   │   ├── ExecutionStrategyExtensions.cs        # ExecuteInTransactionAsync (Npgsql retry-safe transaction wrapper)
│   │   ├── PagedQueryHelper.cs                   # Reusable SQL/LINQ pagination helper
│   │   ├── Configurations/                       # 36 IEntityTypeConfiguration<T> classes (tb_trams_*)
│   │   ├── Seeds/                                # TableListSeedData.cs, UserSeedData.cs, MenuSeedData.cs
│   │   └── Migrations/                           # 20 EF Core migrations + ModelSnapshot
│   ├── Repositories/                             # 30 files across 10 module subfolders (< 15 KB each)
│   │   ├── Auth/                                 # AuthRepository.cs, TenantRegistrationRepository.cs
│   │   ├── Identity/                             # IdentityRepository.cs, IdentityRepository.RolesAndDrivers.cs
│   │   ├── AccessControl/                        # MenuRepository.cs, AccessControlRepository.cs, AccessControlRepository.Permissions.cs
│   │   ├── VehicleMaster/                        # FuelTypeRepository, VehicleBrandRepository, VehicleCategoryRepository, VehicleTypeRepository, VehicleRepository
│   │   ├── Implements/                           # ImplementRepository.cs
│   │   ├── Maintenance/                          # MaintenanceTypeRepository.cs, VehicleMaintenanceRecordRepository.cs
│   │   ├── Expenses/                             # ExpenseCategoryRepository.cs, ExpenseRepository.cs
│   │   ├── Operations/                           # OperationsRepository.cs (+ JobQueries, JobLogProjection, JobConflicts, JobCommands, AdditionalAndPayments, CustomerAndCrewLookups, ReferenceLookups)
│   │   ├── Financials/                           # FinancialRepository.cs (+ Salaries, FinancialReports, OperationsReports)
│   │   ├── System/                               # SystemLogRepository.cs
│   │   └── AI/                                   # AiRepository.cs, AiRepository.Concurrency.cs, AiRepository.UnifiedReports*.cs
│   └── Services/                                 # Infrastructure adapters, AI HTTP client & background event bus
│       ├── AccountNumberProtector.cs             # AES-GCM (enc:v1:) encryption + last-4 masking
│       ├── AiEngineClient.cs                     # Authenticated internal HTTP client -> TRAMSAI FastAPI
│       ├── AiKeepAliveMonitorService.cs          # Periodic wakeup telemetry & health tracking
│       ├── BackgroundWriteService.cs             # Bounded Channel (4096) ITramsEventBus / IBackgroundWriteQueue
│       ├── CloudinaryService.cs                  # Public/private folder uploads & 10-min signed URLs
│       ├── DatabaseWarmupService.cs              # DB startup warmup & periodic keep-alive ping
│       ├── EmailNotificationService.cs           # MailKit SMTP OTP sender
│       ├── IfscLookupService.cs                  # Razorpay IFSC lookup + 24h IMemoryCache
│       ├── JwtTokenGenerator.cs                  # JWT signing (user_id, tenant_id, is_system_user, roles)
│       └── TranslationService.cs                 # Google GTX batch translation + 24h IMemoryCache
│
├── TRAMSAPI.Web/                                 # [Layer 4] ASP.NET Core Host, Middleware, HostedServices & Controllers
│   ├── Program.cs                                # DI, compression, CORS, rate limiter, JWT, Swagger, /api/health
│   ├── Common/
│   │   ├── ApiControllerBase.cs                  # TenantId resolution + ServiceResult -> IActionResult
│   │   ├── CurrentUser.cs                        # Implements ICurrentUser from JWT + X-Tenant-Id
│   │   └── OpenedUploadScope.cs                  # Tracks disposable multipart streams cleanly per request
│   ├── HostedServices/
│   │   ├── BackgroundWorkers.cs                  # BackgroundAuditHostedService + DatabaseWarmupHostedService
│   │   ├── AiKeepAliveHostedService.cs           # Periodic 14-min keep-alive ping for TRAMSAI cold-start prevention
│   │   └── AiRetentionHostedService.cs           # Configurable chat & audit retention cleanup
│   ├── Middleware/
│   │   ├── GlobalExceptionMiddleware.cs          # Exception capture -> async ITramsEventBus ErrorLog + ApiResponse.Fail
│   │   └── ActiveAccountValidationMiddleware.cs  # Rejects deactivated/deleted users/tenants (60s cache)
│   ├── Serialization/DateFormatSupport.cs        # DateOnlyModelBinderProvider & DateOnlyModelBinder
│   └── Controllers/                              # 37 REST Controllers grouped into 11 module subfolders
│       ├── AI/                                   # AiController (23 endpoints: chat, confirm/cancel/revise, enrich, OCR, bulk import, open-data, usage, audits)
│       ├── Auth/                                 # AuthController, TenantRegistrationController
│       ├── Identity/                             # TenantsController, UsersController, RolesController, UserRolesController, DriversController
│       ├── AccessControl/                        # MenuController, ActionsController, MenuActionsController, AccessPermissionsController
│       ├── VehicleMaster/                        # VehicleCategoriesController, VehicleTypesController, VehicleBrandsController, FuelTypesController, VehiclesController
│       ├── Implements/                           # ImplementationMastersController, ImplementAssetsController
│       ├── Maintenance/                          # MaintenanceTypesController, VehicleMaintenanceRecordsController
│       ├── Expenses/                             # ExpenseCategoriesController, ExpensesController
│       ├── Operations/                           # RateCardsController, JobsController, AdditionalJobsController, JobPaymentsController
│       ├── Financials/                           # AccountNumbersController, SalaryConfigsController, AmountTalliesController, ReportsController
│       └── System/                               # DataAuditsController, ErrorLogsController, LoginHistoriesController, TablesController, TranslationController, UploadsController
│
└── TRAMSAPI.Tests/                               # xUnit integration & security suite (TramsAiSecurityAndWorkflowTests*, TramsAiEntryAndTrainingTests)
```

### 2.2 Frontend SPA (`TRAMSUI/`) & AI Microservice (`TRAMSAI/`)

```text
TRAMSUI/
├── vercel.json                                   # SPA rewrite rule -> /index.html
├── vite.config.ts                                # Dev/Preview /api proxy + @ alias -> ./src
├── package.json                                  # React 18, Vite 5, Axios, Zustand, Motion, Tailwind CSS
├── docs/                                         # TRAMS_UI_DOCUMENTATION.md + docs/images/*.jpg
└── src/
    ├── main.tsx                                  # Initializes errorLogger.initGlobalHandlers() & mounts <App />
    ├── App.tsx                                   # ErrorBoundary -> MotionConfig -> BrowserRouter -> AppRoutes
    ├── constants/index.ts                        # ROUTES, storage keys, API_BASE_URL, IS_NGROK_API
    ├── types/index.ts                            # TypeScript DTOs & Enums mirroring TRAMSAPI DTOs (+ AI DTOs)
    ├── services/                                 # api.ts, auth.service.ts, crud.service.ts, modules.service.ts, ai.service.ts, translation.service.ts, errorLogger.service.ts
    ├── store/                                    # authStore.ts, cacheStore.ts, preferencesStore.ts, toastStore.ts
    ├── hooks/                                    # useAuth, usePaginatedResource, useTranslation, useVoiceInput, usePermissions, useCreateDraft
    ├── routes/, layouts/                         # AppRoutes, ProtectedRoute, RoleBasedRoute; AuthLayout, DashboardLayout, DriverLayout
    ├── components/                               # ui/, common/ (CrudPanel, DataTable, Navbar, RecordDetailModal, ThemeSelectorPanel, ...), feedback/
    ├── features/                                 # 14 domain modules (ai + auth, dashboard, organizations, vehicles, implements, drivers, jobs, maintenance, expenses, financials, reports, audit-logs, settings)
    ├── i18n/translations.ts                      # Static UI dictionary (en, ta, hi)
    └── utils/                                    # index.ts, translateNode.tsx, draftStorage.ts, exportCsv.ts
```
