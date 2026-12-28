# TRAMS — Transport & Machinery Asset Management System
## A-to-Z Project, Architecture, API/UI Workflows, Database Schema & Roadmap (v2.2)

**Document Version:** 3.0 (Updated `2026-12-28`)  
**Product Name:** TRAMS (*NavShift Enterprise Fleet & Machinery OS*)  
**Target Audience:** Project Managers, Engineering Leads, Product Owners, Backend/Frontend Engineers, QA, DevOps & Stakeholders  
**Repository Modules:** `TRAMSAPI` (`.NET 10.0` Clean Architecture Web API) · `TRAMSAI` (`Python FastAPI` AI Microservice) · `TRAMSUI` (`React 18 + TypeScript + Vite` SPA)  
**Database Engine:** PostgreSQL (`trams` schema — **36+ Domain & AI Tables** `tb_trams_*` / `tb_trans_ai_*`, **13 Integer-Backed Enums**)  
**Companion Architecture & AI Diagrams:** See [AIDOCUMENT.md](AIDOCUMENT.md), [TRAMS_API_Layer_And_Folder_Structure.md](TRAMS_API_Layer_And_Folder_Structure.md), [TRAMS_API_Module_Reference.md](TRAMS_API_Module_Reference.md), and [TRAMS_AI_ENTRY_PLAYBOOK.md](TRAMS_AI_ENTRY_PLAYBOOK.md).

![TRAMS Total System Architecture](./images/trams-total-system-architecture.jpg)

![TRAMSUI Responsive Layout & Global AI Drawer Architecture](./images/trams-ui-responsive-architecture.jpg)

---

## Table of Contents
1. [Executive Summary & Architecture Overview](#1-executive-summary--architecture-overview)
2. [Current Completed Status (Verified Platform Inventory)](#2-current-completed-status-verified-platform-inventory)
3. [System Design & Total Project Workflow](#3-system-design--total-project-workflow)
4. [API Workflow (`TRAMSAPI` Pipeline, Business Rules & Controller Catalog)](#4-api-workflow-tramsapi-pipeline-business-rules--controller-catalog)
5. [UI Workflow (`TRAMSUI` Routing, State, Modals & UX Flows)](#5-ui-workflow-tramsui-routing-state-modals--ux-flows)
6. [Complete Database Table Structure & Enum Reference (v2 — 36 Tables, 13 Enums)](#6-complete-database-table-structure--enum-reference-v2--36-tables-13-enums)
7. [Feature Plans & Future Roadmap](#7-feature-plans--future-roadmap)
8. [Build, Database, Runbook & Secrets Security Commands](#8-build-database-runbook--secrets-security-commands)
9. [Product & Engineering Glossary (A–Z)](#9-product--engineering-glossary-a-z)
10. [Weekly & Sprint Development Logs](#10-weekly--sprint-development-logs)

---

## 1. Executive Summary & Architecture Overview

**TRAMS** (*Transport & Machinery Asset Management System*) is a multi-tenant enterprise SaaS ERP platform designed for transport fleets, earthmoving equipment operators, agricultural/tractor machinery fleets, logistics contractors, and vehicle rental organizations. It unifies organization onboarding, multi-level fleet & implement catalogs, driver/crew management, multi-unit rate cards, multi-vehicle and multi-day job dispatch (`JOB-XXXX`), waiting charges, client billing settlements, preventive maintenance, operational expenses, rule-based crew payroll with date-bounded temporary overrides and monthly proration, encrypted bank account storage with live IFSC lookup, executive analytical reporting, and full row-level audit & error telemetry.

### Technology Stack

| Layer | Technology / Package | Version & Role in TRAMS |
|---|---|---|
| **Backend Runtime** | `.NET` / `ASP.NET Core Web API` | `net10.0` — 4-project Clean Architecture (`Domain`, `Application`, `Infrastructure`, `Web`) |
| **Database** | `PostgreSQL` (Neon Pooler) | Default schema `trams`; **36 domain tables** (`tb_trams_*`) + `tb_trams_ef_migrations_history` |
| **ORM & Data Access** | `Entity Framework Core` + `Npgsql` | `10.0.0` — Pooling (`5–60`, 30s pruning), retry on failure, fluent configurations, `NpgsqlBatch` multi-result queries, soft-delete filters & `DataAudit` interception |
| **Security & Crypto** | `JWT Bearer`, `BCrypt.Net-Next`, `AES-GCM` | JWT auth, BCrypt (`4.2.0`) password/OTP hashes, `AccountNumberProtector` AES-GCM (`enc:v1:`), `LoginLimiter` rate limiting |
| **Media & Cloud Storage** | `CloudinaryDotNet` | `1.29.3` — Authenticated/private folder uploads (`drivers`, `vehicle-documents`, `expenses`, `maintenance`) with 10-min signed URLs & public branding assets (`tenants`, `users`, `vehicles`, `implements`) |
| **Email & External APIs** | `MailKit` (`5.0.0`), `HttpClient` | SMTP OTP delivery, Razorpay IFSC lookup (`ifsc.razorpay.com`), Google Translate GTX batch translation |
| **Event Bus & Caching** | `ITramsEventBus` (`Channel<T>`) + `IMemoryCache` | `BackgroundAuditHostedService` / `BackgroundWriteService` (async `DataAudit`, `UserLoginHistory`, `ErrorLog`, Cloudinary cleanup, coalesced tenant cache warming), `DatabaseWarmupHostedService` (startup + 180s keep-alive), `VersionedCacheHelper` |
| **API Documentation** | `Swashbuckle.AspNetCore` (`6.4.0`) + `OpenAPI` | Swagger UI with Bearer JWT security definition and `dd-MM-yyyy` / ISO `DateOnly` model binding |
| **Frontend SPA** | `React` + `TypeScript` + `Vite` | `React 18.3.1`, `TypeScript ~5.7.2`, `Vite 5.4.11` with `/api` dev/preview proxy & ngrok loopback safety |
| **UI, Animation & Icons** | `Tailwind CSS` (`3.4.17`) + `Motion` + `Lucide React` | **8 themes** (5 Light + 3 Dark), mobile cards + desktop tables, `CarLoader`/`VehicleLoader` |
| **Client State & HTTP** | `Zustand` (`5.0.3`) + `Axios` (`1.7.9`) | `authStore`, `cacheStore`, `preferencesStore`, `toastStore`; Bearer, `X-Tenant-Id`, `Accept-Language` interceptors |

### Solution Structure & Project References

```text
NavShift/
├── TRAMSAPI/
│   ├── TRAMSAPI.sln
│   ├── Document/                          # Technical specs, v2 table structure, AI/OCR spec, layer/module structure docs
│   ├── TRAMSAPI.Domain/                   # 36 Entities, ISoftDeletable, 13 integer-backed Enums (zero dependencies)
│   ├── TRAMSAPI.Application/              # Services/<Module> (41 modular <20 KB files), DTOs, Interfaces, MediaUploadHelper, CacheKeys
│   ├── TRAMSAPI.Infrastructure/           # ApplicationDbContext, Entity Configs, 20 Migrations, Seeds, Repositories/<Module> (30 <15 KB files), CloudinaryService, BackgroundWriteService
│   └── TRAMSAPI.Web/                      # Program.cs, 36 Controllers/<Module>, Middleware, HostedServices, DateOnly support, OpenedUploadScope
└── TRAMSUI/
    ├── vite.config.ts                     # /api proxy to VITE_API_ORIGIN (default http://localhost:5292)
    └── src/                               # 13 Feature Pages, 3 Layouts, Route Guards, Stores, Services, Hooks, i18n
```

---

## 2. Current Completed Status (Verified Platform Inventory)

All items listed below are **implemented and verified in the current codebase** across `TRAMSAPI` and `TRAMSUI` (including the **v2 Multi-Unit Jobs, Multi-Crew & Rule-Based Payroll** upgrade).

### 2.1 Backend (`TRAMSAPI`) — Completed Capabilities

| Area | Status | Verified Implementation Details |
|---|---|---|
| **Multi-Tenancy & Sequential Codes** | Completed | Strict JWT `tenant_id` scoping (`ApiControllerBase`); `X-Tenant-Id` override exclusively for `Developer`; atomic sequential codes (`TNT-0001`, `JOB-0001`, `IMP-0001`) computed via PostgreSQL CTE `pg_advisory_xact_lock` + `COALESCE(MAX(...))`. |
| **Self-Service Onboarding & Auth** | Completed | Company + Owner registration (`POST /api/tenant-registration`), 6-digit BCrypt-hashed OTP (`5 min` expiry, `60s` resend cooldown, `3` attempts), SMTP email delivery (`MailKit`), `LoginLimiter` (`5 req/min/IP`), `login` (pre-populating `ActiveUserStatus` cache), `logout`, `me` (cached per tenant/user/catalogVersion), `forgot-password`, `verify-otp`, `reset-password` (HMAC-SHA256 15-min `ResetToken`), `change-password`. |
| **Real-Time Account Revocation** | Completed | `ActiveAccountValidationMiddleware` checks user/tenant active & soft-delete flags (60s `IMemoryCache` via shared `CachedAccountStatus`, immediately evicted on password change/reset or user update). |
| **Dynamic Hierarchical RBAC** | Completed | **8 global roles** seeded (`Developer`, `Owner`, `Client/Customer`, `Driver`, `Operator`, `Helper`, `Conductor`, `Loader/Unloader`), **36 hierarchical menus** (`MenuSeedData`), **4 actions** (`View`, `Create`, `Edit`, `Delete`), `MenuActionMapping`, `AccessPermissionMapping` matrix sync (`POST /api/access-permissions/sync`), `UserRoles` sync, and versioned menu catalog caching. |
| **Fleet & Implement Masters** | Completed | Full CRUD + `TenantId = 0` shared master support (by `Developer`) for `VehicleCategory`, `VehicleType`, `VehicleBrand`, `FuelType`, `Vehicle`, `ImplementationMaster` (linked to `VehicleTypeId`), and `ImplementAsset` (auto-generated `IMP-XXXX` + `GET next-code` preview). |
| **Drivers & Operators** | Completed | Full CRUD (`DriversController`) linking `User` accounts to `DriverOperatorDetail` (`license_no`, `license_expiry_date`, `experience_years`, `specialization`, plus Cloudinary `license_front_url` and `license_back_url` uploads). |
| **Cloud Media Uploads (`Cloudinary`)** | Completed | `UploadsController` (`api/uploads`), `CloudinaryService` (10-min signed URLs on private compliance folders), and parallel `MediaUploadHelper` batches across Tenants (`logoUrl`), Users (`profileImageUrl`), Drivers (DL front/back), Vehicles (image + RC book, insurance, fitness, permit), Implements (`imageUrl`), Maintenance (`invoiceUrl`, nullable `vehicleId`, optional `implementAssetId`), and Expenses (`billImageUrl`), with non-blocking stale-asset cleanup via `ITramsEventBus`. |
| **v2 Multi-Unit Rate Cards** | Completed | `RateCard` header (scoped to `VehicleTypeId`, `VehicleId`, `ImplementMasterId`, or `ImplementAssetId`, optional `CustomerId` contract & `WaitingChargePerHour`) + child `RateCardItem` lines across `6` `ChargeType`s and `10` `UnitsType`s (`Hours`, `Kilometers`, `Days`, `Feet`, `Bag`, `Acre`, `Ton`, `Trip`, `Load`, `Fixed`). |
| **v2 Multi-Vehicle / Multi-Day Jobs** | Completed | `Job` header (`JOB-XXXX`) -> `JobVehicleLog` (per vehicle/date, implement compatibility validation, odometer readings & timestamps, automatic `Vehicle.CurrentKilometers` batch update) -> `JobBillingItem` lines + `JobCrewAssignment` (multi-role crew linked to `RoleId`), loaded in 1 round-trip via `NpgsqlBatch` with pre-batched conflict & compatibility checks. |
| **Waiting Charges & Client Payments** | Completed | `AdditionalJob` (optionally linked to `JobVehicleLogId`) triggers `RecalculateJobTotalsAsync`; `JobPayment` supports single & batch client collections (`POST /api/job-payments/client-batch`), `CollectedAmount`, `Discount`, `PaymentType`, and `SettlementType` (`Fully_Paid`, `Partially_Paid`). |
| **v2 Rule-Based Payroll, Proration & Settlement** | Completed | `SalaryConfig` with 10 `SalaryBasisType`s, `RoleId` FK (`tb_trams_role`), vehicle/type/implement scoping, `EffectiveFrom`/`EffectiveTo`, and `IsTemporaryOverride`; **5-tier `SalaryRuleResolver`** (`TemporaryOverride` -> `ExactVehicle` -> `PersonVehicleType` -> `PersonDefault` -> `FleetDefault`); `GET /api/salary-configs/monthly-proration` (deducting `Daily_Wage` days from `Monthly_Fixed` pay); `AmountTally` linked to `JobCrewAssignment` (`IsSettled` auto-toggle & duplicate settlement conflict guard). |
| **Bank Accounts & IFSC Lookup** | Completed | `AccountNumberProtector` encrypts `account_no` at rest using **AES-GCM (`enc:v1:...`)** while storing last-4 digits in `nonencrypted` for masked `********1234` display; `GET /api/accounts/ifsc/{ifsc}` queries Razorpay IFSC API with 24h `IMemoryCache`. |
| **Maintenance & Expenses** | Completed | `MaintenanceType` & `VehicleMaintenanceRecord` (supports either `VehicleId` or `ImplementAssetId`, service dates, readings, next service reading, `invoice_url`); `ExpenseCategory`, `Expense` (vehicle-linked, maintenance-linked, `implement_asset_id`-linked, or general + `bill_image_url`), and `GET /api/expenses/summary`. |
| **Analytical Reports** | Completed | `GET /api/reports/dashboard` (single raw SQL aggregate query), `/financial` (`NpgsqlBatch` + scalar projection), `/vehicle-utilization`, and `/driver-payroll`, all cached per tenant with automatic write invalidation. |
| **Auditing, Event Bus & Localization** | Completed | Automatic soft-delete + `DataAudit` diff capture (redacting `PasswordHash`, `OtpHash`, `AccountNo`); `BackgroundWriteService` / `ITramsEventBus` bounded channel (`4096` capacity, batch `64`) for async audits, login history, error logs, Cloudinary cleanup, and coalesced tenant dashboard pre-warming; `DatabaseWarmupHostedService` startup + periodic keep-alive (`SELECT 1`); `GlobalExceptionMiddleware` -> `tb_trams_error_log`; `POST /api/system/error-logs/client`; `POST /api/system/translate` (Google GTX + 24h cache). |

### 2.2 Frontend (`TRAMSUI`) — Completed Capabilities

| Module / Feature | Route / Location | Status | Verified Capabilities |
|---|---|---|---|
| **Authentication & Onboarding** | `/login`, `/register`, `/forgot-password` | Completed | `SmokeLogin` split hero, 2-step tenant registration + OTP verification + `TenantCode` copy banner, 3-step password recovery with `ResetToken`. |
| **Executive Dashboard** | `/` (`DashboardPage`) | Completed | KPI `StatCard`s (Fleet, Jobs Revenue, Collected %, Operating Balance), Receivable & Margin progress bars, `ExpenseDonutChart`, recent Jobs/Expenses/Fleet/Maintenance feeds. |
| **Organizations** | `/organizations` (`OrganizationsPage`) | Completed | Tenant CRUD (create/delete restricted to `Developer`, edit scoped to own org for `Owner`/`Admin`), `GeneratedCodeBanner` for `TNT-XXXX`. |
| **Vehicles & Fleet Masters** | `/vehicles` (`VehiclesPage`) | Completed | 5 permission-gated tabs (`Vehicles`, `Categories`, `Types`, `Brands`, `Fuel Types`), inline Select2 `onCreateOption` quick-add, Indian vehicle number formatting/validation, global `TenantId = 0` master toggle for `Developer`. |
| **Implements** | `/implements` (`ImplementsPage`) | Completed | 2 tabs (`Implement Assets` with auto `IMP-XXXX` + `next-code` preview, `Implementation Masters` linked to `VehicleTypeId`), inline quick-create (`QuickCreateVehicleTypeModal`). |
| **Drivers** | `/drivers` (`DriversPage`) | Completed | Driver profile CRUD linked to users with license validation, expiry date, experience years, specialization. |
| **Jobs, Rate Cards, Waiting & Payments** | `/jobs` & `/driver` (`JobsPage`) | Completed | 4 tabs (`Jobs`, `Waiting Charges`, `Rate Cards`, `Job Payments`), dedicated `JobFormModal` & `RateCardFormModal`, `/jobs/vehicle-setup` auto-fill, live `/salary-configs/resolve` crew wage preview, `GeneratedCodeBanner` (`JOB-XXXX`), dedicated simplified `DriverLayout` (`/driver`). |
| **Maintenance** | `/maintenance` (`MaintenancePage`) | Completed | 2 tabs (`Service Records`, `Maintenance Types`), inline type quick-add, `nextServiceReading` validation. |
| **Expenses** | `/expenses` (`ExpensesPage`) | Completed | 2 tabs (`Expenses`, `Expense Categories`), category summary KPI cards, `isForVehicle` toggle dynamically loading active vehicles & vehicle-specific maintenance records (plus implement asset selector in non-vehicle mode), create drafts. |
| **Financials & Payroll** | `/financials` (`FinancialsPage`) | Completed | 3 tabs (`Amount Tallies` with Unsettled Crew one-click settlement pre-fill, `Salary Configs` with role/basis/override filters & **Monthly Pro-ration Calculator Modal**, `Bank Accounts` with live IFSC auto-fill & masked account numbers). |
| **Reports** | `/reports` (`ReportsPage`) | Completed | 3 tabs (`Financial Statement` with `FromDate`/`ToDate` filtering, `Vehicle Utilization`, `Driver Payroll`), `FilterToolbarCard` + UTF-8 BOM CSV export (`exportRowsToCsv`). |
| **System Logs & Error Cache** | `/audit-logs` (`AuditLogsPage`) | Completed | 5 tabs (`Data Audits` strictly active system `Developer` only with JSON diff viewer, `Error Logs` with stack trace modal, `UI Error Cache` for `localStorage` sync/clear, `Login History`, `Table Catalog` of all 36 tables). |
| **Users, Roles & RBAC Settings** | `/settings` (`SettingsPage`) | Completed | 7 tabs (`Users`, `Roles`, `User Roles`, `Role Permissions` interactive menu × action checkbox matrix, plus system-only `Menus`, `Actions`, `Menu Actions`). |
| **Cross-Cutting UX** | Global Components & Hooks | Completed | `CrudPanel` + `DataTable` + `FilterToolbarCard` + `ModuleHeaderBar` + `WorkspaceFrame` + `DetailProfileLayout` + `exportRowsToCsv` (`exportCsv.ts`), `useCreateDraft` (`localStorage` draft recovery + `DraftNoticeBanner`), **8 UI Themes**, **3 Languages** (`en`, `ta`, `hi`) + dynamic node translation, **Web Speech Voice Input** (`en-IN`, `ta-IN`, `hi-IN`), `PreferenceControls` (Tenant Switcher + Change Password modal), `ErrorBoundary`. |

### 2.3 Observed Baseline Gaps (Verified Against Source)
- **Automated Test Suites:** No unit or integration test projects (`*Test*`) currently exist in `TRAMSAPI` or `TRAMSUI`; verification relies on compilation (`dotnet build` / `tsc --noEmit` + `vite build`) and live API endpoint benchmarking.
- **Customer Portal Route:** `Client/Customer` role (`RoleId = 3`) is seeded in `UserSeedData` and used for customer selection in `Jobs` and `RateCard`, but `AppRoutes.tsx` does not yet provide a dedicated Customer Portal page/layout.
- **Phone OTP Channel:** `Purpose.VERIFY_PHONE = 3` exists in `TRAMSAPI.Domain.Enums.Purpose`, while only SMTP email delivery (`EmailNotificationService`) is implemented today.
- **Configuration & Secrets Externalization:** `TRAMSAPI.Web/appsettings.json` currently contains local/shared credentials (`ConnectionStrings:DefaultConnection`, `JwtSettings:Secret`, `SmtpSettings:SenderPassword`, `CloudinarySettings:ApiSecret`), and `.gitignore` only excludes `.env`. Production and team environments must externalize these into `dotnet user-secrets` (locally) and environment variables / secret vaults (in deployment) and rotate exposed credentials (including the seeded `Developer` password). *(See Section 8.3 for step-by-step hardening.)*

---

## 3. System Design & Total Project Workflow

### 3.1 Cross-Layer System Architecture

```mermaid
flowchart TB
    USR["Actors: System Developer, Tenant Owner, Admin, Manager, Dispatcher, Driver/Crew"]

    subgraph UI["TRAMSUI (React 18 + TypeScript + Vite SPA)"]
        PAGES["13 Feature Pages + JobFormModal + RateCardFormModal + CrudPanel"]
        STATE["Zustand Stores (authStore, cacheStore, preferencesStore, toastStore)"]
        AX["Axios Client + Interceptors (Bearer JWT, X-Tenant-Id, Accept-Language, Error Queue)"]
    end

    subgraph WEB["TRAMSAPI.Web (.NET 10 Web API)"]
        PIPE["Pipeline: CORS -> Brotli/Gzip -> GlobalExceptionMiddleware -> RateLimiter -> JWT Auth -> ActiveAccountValidationMiddleware"]
        CTRL["36 Controllers + ApiControllerBase + CurrentUser + /api/health"]
    end

    subgraph APP["TRAMSAPI.Application"]
        SVC["21 Service Modules + BaseService + SalaryRuleResolver + VersionedCacheHelper + MediaUploadHelper"]
    end

    subgraph INFRA["TRAMSAPI.Infrastructure"]
        REPO["Repositories + NpgsqlBatch + ApplicationDbContext (Soft-Delete + DataAudit Capture)"]
        BG["ITramsEventBus / BackgroundWriteService + DatabaseWarmupHostedService (Warmup + KeepAlive)"]
        EXTAD["AccountNumberProtector (AES-GCM), JwtTokenGenerator, CloudinaryService, MailKit, IfscLookup, Translation"]
    end

    DB[("PostgreSQL (Schema: trams)\n36 tb_trams_* Tables + Migrations History")]
    EXT["External Integrations\nCloudinary CDN | SMTP Server | Razorpay IFSC API | Google Translate GTX"]

    USR --> PAGES
    PAGES --> STATE
    PAGES --> AX
    AX -->|"REST JSON over HTTP/HTTPS (Vite /api Proxy)"| PIPE
    PIPE --> CTRL --> SVC --> REPO --> DB
    REPO -.->|"Bounded Channel Event Bus (async)"| BG --> DB
    BG -.->|"Async Media Cleanup & Dashboard Warmup"| EXTAD
    SVC --> EXTAD --> EXT
```

### 3.2 Core System Design Pillars

| Design Area | Implementation Strategy & Components |
|---|---|
| **Clean Architecture Boundaries** | 4 inward-pointing `.NET 10` projects (`Domain` has zero dependencies; `Application` holds services, DTOs, and `I*Repository`/`ICurrentUser` contracts; `Infrastructure` implements EF Core/`Npgsql`, background event bus, and external adapters; `Web` owns HTTP middleware, Swagger, and 36 REST controllers) paired with `TRAMSUI` (`React 18 + Vite` SPA). |
| **Multi-Tenant Isolation & RBAC** | JWT claims (`user_id`, `tenant_id`, `is_system_user`, `ClaimTypes.Role`) feed `CurrentUser` and `ApiControllerBase`. Non-`Developer` callers are strictly bound to their token `tenant_id` (`403` on cross-tenant requests); active system `Developer` accounts can write `TenantId = 0` shared masters and inspect tenants via `X-Tenant-Id`. UI navigation and tabs derive dynamically from `AllowedMenus` (`MenuSeedData` + `RoleBasedRoute` + `MenuRouteGuard` + `usePermittedTabs`). |
| **Performance, Pooling, NpgsqlBatch & Caching** | `NpgsqlDataSource` pooling (`MinPoolSize = 5`, `MaxPoolSize = 60`, `30s` pruning, retry on failure), Brotli/Gzip response compression (`Fastest`), composite filtered PostgreSQL indexes (`AddPerformanceIndexes`), single-round-trip `NpgsqlBatch` multi-result loading (`OperationsRepository` & `FinancialRepository`), `DatabaseWarmupHostedService` startup cache warming + 180s keep-alive pings (`SELECT 1`), `VersionedCacheHelper` (`5m` default TTL, `4m` `SignedReadTtl` for Cloudinary signed URLs, `30s` search TTL, `20s` system-log TTL), pre-populated `ActiveUserStatus` on login, and SQL-projected `PagedQueryHelper` queries without redundant `.Include()`s or post-save reloads. |
| **In-Process Event Bus (`ITramsEventBus`)** | `BackgroundAuditHostedService` runs `BackgroundWriteService` (bounded lock-free `Channel<object>`, capacity `4096`, batch size `64`, shutdown flush) to handle: (1) async `DataAudit`, `UserLoginHistory`, and `ErrorLog` DB batches; (2) parallel background Cloudinary asset cleanup (`MediaCleanupEvent`); and (3) coalesced per-tenant post-mutation cache pre-warming (`TenantCacheWarmupEvent` -> Dashboard, Expenses Summary, Unsettled Crew). |
| **Security & Cryptography** | `BCrypt.Net-Next` password/OTP hashing (`5 min` OTP TTL, `3` max attempts), `LoginLimiter` (`5 req/min/IP`), HMAC-SHA256 `ResetToken` (`15 min`), `AccountNumberProtector` AES-GCM encryption (`enc:v1:...` + last-4 `Nonencrypted` masking), automatic `DataAudit` redaction (`PasswordHash`, `OtpHash`, `AccountNo`), short-lived `10-min` Cloudinary private signed URLs, and dual API (`GlobalExceptionMiddleware`) + UI (`errorLogger.service.ts` offline queue) telemetry into `tb_trams_error_log`. |
| **Atomic Code & Payroll Engines** | SQL CTEs with `pg_advisory_xact_lock` + `COALESCE(MAX(...))` serialize sequential codes (`TNT-XXXX`, `JOB-XXXX`, `IMP-XXXX`) in a single query without full-table scans. `SalaryRuleResolver` evaluates active date-bounded `SalaryConfig` rules across 5 priority tiers (`TemporaryOverride` > `ExactVehicle` > `PersonVehicleType` > `PersonDefault` > `FleetDefault`) and supports monthly fixed-pay proration against daily-wage override days. |

### 3.3 End-to-End Business Execution Flow (A to Z)

```mermaid
flowchart LR
    S1["1. Tenant Onboarding\nRegister Org -> 6-Digit Email OTP\nTenant TNT-XXXX Activated"]
    S2["2. Identity & RBAC\nUsers, Roles, UserRoles\nMenu-Action Permission Matrix"]
    S3["3. Fleet & Masters\nCategories, Types, Brands, Fuel\nVehicles + Implements IMP-XXXX"]
    S4["4. People, Bank & Payroll\nDrivers + AES-GCM Bank (IFSC)\nSalary Rules + Temp Overrides"]
    S5["5. Multi-Unit Rate Cards\nVehicleType / Vehicle / Implement\nMulti-Line Unit Rates"]
    S6["6. Multi-Vehicle Job Dispatch\nJob JOB-XXXX -> Vehicle Logs\nBilling Items + Crew Wage Auto-Resolve"]
    S7["7. Execution & Settlement\nWaiting Charges -> Recalc Totals\nJob Payments + Crew Tally Settlement"]
    S8["8. Care, Finance & Governance\nMaintenance + Expenses + Reports\nMonthly Proration + Audits & Error Logs"]

    S1 --> S2 --> S3 --> S4 --> S5 --> S6 --> S7 --> S8
```

### 3.4 Core End-to-End Lifecycle Walkthrough
1. **Organization Provisioning & Access Setup:**
   - A new organization signs up via `/register` -> `POST /api/tenant-registration`, allocating an atomic sequential `TNT-XXXX` code, creating the Owner user (`IsActive = false`), assigning the global `Owner` role (`TenantId = 0`), seeding default non-system menu permissions, and sending a 6-digit email OTP.
   - Upon OTP verification (`POST /api/tenant-registration/verify-email`), both tenant and owner activate. The Owner logs in, creates staff/customers/drivers under `/settings`, assigns roles, and configures role permissions via the interactive **Role Permissions Matrix**.
2. **Fleet, Implements & Master Catalog Setup:**
   - System `Developer` accounts can pre-populate shared global masters (`TenantId = 0`) across `VehicleCategory`, `VehicleType`, `VehicleBrand`, `FuelType`, `ImplementationMaster`, `MaintenanceType`, and `ExpenseCategory`, while tenants add tenant-specific records inline from any `Select` dropdown (`onCreateOption`).
   - Fleet assets (`tb_trams_vehicle`) and physical implements (`tb_trams_implement_asset` with auto-generated `IMP-XXXX`) track ownership (`Own`, `Rental`, `Lease`) and availability (`Active`, `Available`, `Assigned`, `Maintenance`, `Inactive`).
3. **Driver Compliance, Bank Accounts & Rule-Based Salary Setup:**
   - Staff acting as drivers/operators get compliance profiles (`tb_trams_driver_operator_detail`) and optional encrypted bank details (`tb_trams_account_number`) auto-filled via `/api/accounts/ifsc/{ifsc}`.
   - Managers configure `SalaryConfig` rules supporting 5 crew roles (`Driver`, `Operator`, `Helper`, `Conductor`, `Loader_Unloader`), 10 salary bases (`Monthly_Fixed`, `Daily_Wage`, `Per_Hour`, `Per_Km`, `Per_Trip`, `Per_Ton`, `Per_Bag`, `Per_Acre`, `Percentage_Of_Job_Amount`, `Fixed_Per_Job`), default bata allowance, vehicle/type/implement scopes, and date-bounded `IsTemporaryOverride` rules.
4. **Rate Card Configuration & Job Dispatch:**
   - `RateCard` headers combine multiple `RateCardItem` unit lines (e.g., `Base_Vehicle_Charge` per `Kilometers` + `Extra_Unit_Charge` per `Ton` + `Crew_Manpower_Charge`).
   - Creating a Job (`JobFormModal`) queries `GET /api/jobs/vehicle-setup` to load compatible implements, last job `EndReading`, and matching rate cards; supports multiple vehicles and multiple work dates under one `JOB-XXXX` key; calculates `JobBillingItem` totals; resolves each crew member's `EarnedAmount` and `BataAllowance` via `SalaryRuleResolver`; and updates `Vehicle.CurrentKilometers` when kilometer readings increase.
5. **Post-Dispatch Execution, Collections & Payroll Settlement:**
   - Delays/waiting periods are logged via `AdditionalJob` (recalculating `Job.AdditionalAmount` and `Job.TotalAmount`).
   - Client collections and discounts are tracked in `JobPayment` (`Fully_Paid` / `Partially_Paid`).
   - Unsettled crew assignments surface in `GET /api/amount-tallies/unsettled-crew` so payroll staff can settle job wages in one click (`AmountTally` sets `JobCrewAssignment.IsSettled = true`), while `GET /api/salary-configs/monthly-proration` prevents double-paying monthly salaried staff for days worked on temporary `Daily_Wage` overrides.
6. **Maintenance, Expenses, Reporting & Governance:**
   - Preventive servicing (`VehicleMaintenanceRecord`) links optionally to `Expense` entries; category breakdowns feed the Dashboard donut chart; `/api/reports/*` computes financial statements, vehicle net profit, and driver payroll; and `DataAudit` / `ErrorLog` / `UserLoginHistory` provide full compliance visibility.

---

## 4. API Workflow (`TRAMSAPI` Pipeline, Business Rules & Controller Catalog)

### 4.1 HTTP Request Lifecycle & Middleware Pipeline

```mermaid
sequenceDiagram
    autonumber
    participant Client as TRAMSUI / API Consumer
    participant Pipe as ASP.NET Core Middleware Pipeline
    participant AuthMW as ActiveAccountValidationMiddleware
    participant Ctrl as ApiControllerBase + Controller
    participant Svc as Application Service (BaseService)
    participant Repo as EF Core Repository
    participant DB as ApplicationDbContext -> PostgreSQL
    participant BG as BackgroundWriteService

    Client->>Pipe: HTTP Request + Bearer JWT + X-Tenant-Id + Accept-Language
    Note over Pipe: 1. UseCors("AllowAll") -> 2. UseResponseCompression (Brotli/Gzip)\n3. GlobalExceptionMiddleware -> 4. UseStatusCodePages -> 5. UseSwagger\n6. UseRateLimiter (LoginLimiter: 5/min/IP) -> 7. UseAuthentication
    Pipe->>AuthMW: Validate active user & tenant (60s IMemoryCache)
    AuthMW->>Ctrl: Forward valid principal (401 JSON if inactive/deleted)
    Ctrl->>Ctrl: TryResolveTenantId / TryResolveMasterWriteContext via CurrentUser
    Ctrl->>Svc: ExecuteAsync(...) with standardized exception & SQL error mapping
    Svc->>Repo: Business validation & query/mutation
    Repo->>DB: SaveChangesAsync() -> ApplySoftDeleteRules() + CapturePendingAuditEntries()
    DB-->>BG: Enqueue DataAudit (for INSERT) / UserLoginHistory to bounded Channel
    DB-->>Repo: Persisted Entity / Projection
    Repo-->>Svc: Result / Paged Tuple
    Svc-->>Ctrl: ServiceResult<T>
    Ctrl-->>Client: HTTP Status + ApiResponse<T> JSON (with TraceId)
```

### 4.2 Key API Workflows

1. **Authentication, OTP & Password Recovery Flow:**
   - **Self-Service Registration:** `POST /api/tenant-registration` -> creates inactive `TenantMaster` (`TNT-XXXX`) + inactive `User` + `Owner` role mapping + default `AccessPermissionMapping` rows + `Purpose.VERIFY_EMAIL` OTP (BCrypt hash, 5-min TTL, 3 max attempts, 60s resend cooldown) -> caches OTP context in `IMemoryCache` -> sends MailKit HTML email -> `POST /api/tenant-registration/verify-email` activates tenant, owner, and OTP inside a DB transaction.
   - **Login & Session:** `POST /api/auth/login` is guarded by `LoginLimiter` (fixed window: 5 requests/minute/IP, returns `429`). Verifies BCrypt password hash, checks user and tenant `IsActive`, resolves active roles and `AllowedMenus` (cached 5 min with catalog version check), issues JWT (`user_id`, `tenant_id`, `is_system_user`, `phone_no`, `email`, `ClaimTypes.Role`), and enqueues `EventType.LOGIN` (or `FAILED_LOGIN`) to `BackgroundWriteService`.
   - **Forgot & Reset Password:** `POST /api/auth/forgot-password` (120s cooldown) -> sends `Purpose.RESET_PASSWORD` 6-digit OTP -> `POST /api/auth/verify-otp` validates OTP and returns an HMAC-SHA256 signed `ResetToken` (15-min validity) -> `POST /api/auth/reset-password` validates token signature + OTP state, updates BCrypt hash, invalidates `ActiveUserStatus` cache.
   - **Authenticated Password Change:** `POST /api/auth/change-password` validates current password via BCrypt, prevents reusing the same password, updates hash, and evicts `ActiveUserStatus` cache.

2. **Tenant Context & Security Isolation (`ApiControllerBase` & `CurrentUser`):**
   - `TryResolveTenantId`: Reads JWT `tenant_id` and optional `requestedTenantId` (query/body) or `X-Tenant-Id` header. Non-`Developer` callers receive `403 Forbidden` if requesting any tenant other than their token `tenant_id`.
   - `TryResolveMasterWriteContext`: Used by master endpoints (`VehicleCategory`, `VehicleType`, `VehicleBrand`, `FuelType`, `ImplementationMaster`, `MaintenanceType`, `ExpenseCategory`); allows `Developer` callers to write shared global records (`TenantId = 0`) or target tenant records, while non-Developers always write strictly to their token `tenant_id`.
   - `DataAuditsController`: Enforces `CurrentUser.IsSystemUser && CurrentUser.IsInRole("Developer")` (`403 Forbidden` otherwise).

3. **v2 Operations & Salary Resolution API Workflow:**
   - **Pre-Dispatch Setup (`GET /api/jobs/vehicle-setup`):** Given `vehicleId` (plus optional `implementAssetId` and `customerId`), checks `Vehicle.IsImplement`, returns compatible active `ImplementAsset` options (filtered by `ImplementationMaster.VehicleTypeId`), returns prioritized `RateCard`s (Customer-specific > Implement-specific > Vehicle-specific > VehicleType template), and returns `LastEndReading` + `CurrentKilometers`.
   - **Atomic Job Upsert (`POST /api/jobs`, `PUT /api/jobs/{id}`):** Validates date bounds, customer active role (`Customer`/`Client`), vehicle/implement status (`!= Inactive/Maintenance`), implement compatibility, odometer/timestamp monotonicity, and billing lines (`Quantity * RatePerUnit`). Resolves each crew member's wage via `SalaryRuleResolver` (unless manually overridden) and updates `Vehicle.CurrentKilometers` for kilometer-billed logs.
   - **5-Tier `SalaryRuleResolver` Priority Order** (filtered to `IsActive`, `!IsDelete`, and `EffectiveFrom <= workDate <= EffectiveTo`):
     1. `TemporaryOverride`: `IsTemporaryOverride == true` & matching `UserId` + `RoleId` (preferring matching `VehicleId` > `VehicleTypeId`)
     2. `ExactVehicle`: Permanent rule matching `UserId` + `VehicleId` + `RoleId` (preferring matching `ImplementAssetId`)
     3. `PersonVehicleType`: Permanent rule matching `UserId` + `VehicleTypeId` + `RoleId` (no `VehicleId`)
     4. `PersonDefault`: Permanent rule matching `UserId` + `RoleId` (no `VehicleId` or `VehicleTypeId`)
     5. `FleetDefault`: Permanent rule with `UserId == null` matching `RoleId` (preferring matching `VehicleId` > `VehicleTypeId` > `ImplementAssetId`)
   - **Monthly Payroll Proration (`GET /api/salary-configs/monthly-proration`):** Loads the active `Monthly_Fixed` rule for the user/month, counts distinct `WorkDate`s in that month covered by `Daily_Wage` crew assignments (`dailyWageOverrideDays`), prorates monthly base pay over `(daysInMonth - dailyWageOverrideDays) / daysInMonth`, adds `DailyWageEarned + OtherJobWagesEarned + BataTotal`, and subtracts `PaidSoFar` from `AmountTally`.

4. **Uniform Error, Exception & Background Write Pipeline:**
   - `BaseService.ExecuteAsync` catches `AppException`, `DbUpdateConcurrencyException`, `DbUpdateException` (PostgreSQL SQLSTATE `23505` unique -> `409`, `23503` FK -> `400`, `23502` not-null -> `400`, `22001` length -> `400`), transient DB failures (`503`), and maps them to `ServiceResult<T>`.
   - Unhandled exceptions hit `GlobalExceptionMiddleware`, persist into `trams.tb_trams_error_log`, and return `ApiResponse.Fail(...)` with `TraceId`.
   - `ApplicationDbContext` intercepts `SaveChanges`/`SaveChangesAsync` to convert physical deletes on `ISoftDeletable` entities into soft-deletes (while blocking soft-delete on `Role.IsSystemRole` and `User.IsSystemUser`) and capture `DataAudit` diffs (persisted inline for updates/deletes, or queued via `BackgroundWriteService` for newly inserted records whose PKs are generated on save).

### 4.3 Complete Backend API Controller Catalog (36 Controllers + Health Endpoint)

All endpoints (except `[AllowAnonymous]` routes) require `Authorization: Bearer <token>`. Responses use uniform `ApiResponse<T>` envelopes (`success`, `statusCode`, `message`, `data`, `errors`, `traceId`, `timestamp`) and `PagedResultDto<T>` (`items`, `totalCount`, `pageNumber`, `pageSize`, `totalPages`). Media-enabled endpoints (`Tenants`, `Users`, `Drivers`, `Vehicles`, `ImplementAssets`, `VehicleMaintenanceRecords`, `Expenses`) accept both `application/json` and `multipart/form-data`.

| Module | Controller | Base Route | Supported HTTP Endpoints |
|---|---|---|---|
| **Health** | Minimal API (`Program.cs`) | `/api/health` | `GET` *(Database check, cached table count, seeded admin check; `AllowAnonymous`)* |
| **Auth** | `AuthController` | `api/auth` | `POST login` *(AllowAnonymous, LoginLimiter)*, `POST logout`, `GET me`, `POST forgot-password` *(AllowAnonymous)*, `POST verify-otp` *(AllowAnonymous)*, `POST reset-password` *(AllowAnonymous)*, `POST change-password` |
| **Onboarding** | `TenantRegistrationController` | `api/tenant-registration` | `POST /`, `POST verify-email`, `POST resend-otp` *(All `AllowAnonymous`)* |
| **Identity** | `TenantsController` | `api/tenants` | `GET`, `GET {id}`, `POST` *(Developer, JSON/multipart)*, `PUT {id}` *(JSON/multipart)*, `DELETE {id}` *(Developer)* |
| **Identity** | `UsersController` | `api/users` | `GET`, `GET {id}`, `POST` *(JSON/multipart)*, `PUT {id}` *(JSON/multipart)*, `DELETE {id}` |
| **Identity** | `DriversController` | `api/drivers` | `GET`, `GET {id}`, `POST` *(JSON/multipart)*, `PUT {id}` *(JSON/multipart)*, `DELETE {id}` |
| **RBAC** | `RolesController` | `api/roles` | `GET`, `GET {id}`, `POST`, `PUT {id}`, `DELETE {id}` |
| **RBAC** | `UserRolesController` | `api/user-roles` | `GET`, `POST`, `POST sync`, `PUT {id}`, `PATCH {id}/status`, `DELETE {id}` |
| **RBAC** | `MenuController` | `api/menus` | `GET`, `GET {id}`, `POST`, `PUT {id}`, `PATCH {id}/status`, `DELETE {id}` |
| **RBAC** | `ActionsController` | `api/actions` | `GET`, `GET {id}`, `POST`, `PUT {id}`, `DELETE {id}` |
| **RBAC** | `MenuActionsController` | `api/menu-actions` | `GET`, `POST`, `POST sync`, `PUT {id}`, `PATCH {id}/status`, `DELETE {id}` |
| **RBAC** | `AccessPermissionsController` | `api/access-permissions` | `GET`, `GET matrix`, `POST`, `POST sync`, `PATCH {id}/status`, `DELETE {id}` |
| **Vehicle Master** | `VehicleCategoriesController` | `api/vehicle-master/vehicle-categories` | `GET`, `GET {id}`, `POST`, `PUT {id}`, `DELETE {id}` |
| **Vehicle Master** | `VehicleTypesController` | `api/vehicle-master/vehicle-types` | `GET`, `GET {id}`, `POST`, `PUT {id}`, `DELETE {id}` |
| **Vehicle Master** | `VehicleBrandsController` | `api/vehicle-master/vehicle-brands` | `GET`, `GET {id}`, `POST`, `PUT {id}`, `DELETE {id}` |
| **Vehicle Master** | `FuelTypesController` | `api/vehicle-master/fuel-types` | `GET`, `GET {id}`, `POST`, `PUT {id}`, `DELETE {id}` |
| **Fleet** | `VehiclesController` | `api/vehicle-master/vehicles` | `GET`, `GET {id}`, `POST` *(JSON/multipart)*, `PUT {id}` *(JSON/multipart)*, `DELETE {id}` |
| **Implements** | `ImplementationMastersController` | `api/implementation-masters` | `GET`, `GET {id}`, `POST`, `PUT {id}`, `DELETE {id}` |
| **Implements** | `ImplementAssetsController` | `api/implement-assets` | `GET`, `GET next-code`, `GET {id}`, `POST` *(JSON/multipart)*, `PUT {id}` *(JSON/multipart)*, `DELETE {id}` |
| **Maintenance** | `MaintenanceTypesController` | `api/maintenance-types` | `GET`, `GET {id}`, `POST`, `PUT {id}`, `DELETE {id}` |
| **Maintenance** | `VehicleMaintenanceRecordsController` | `api/vehicle-maintenance-records` | `GET`, `GET {id}`, `POST` *(JSON/multipart)*, `PUT {id}` *(JSON/multipart)*, `DELETE {id}` |
| **Expenses** | `ExpenseCategoriesController` | `api/expense-categories` | `GET`, `GET {id}`, `POST`, `PUT {id}`, `DELETE {id}` |
| **Expenses** | `ExpensesController` | `api/expenses` | `GET`, `GET summary`, `GET {id}`, `POST` *(JSON/multipart)*, `PUT {id}` *(JSON/multipart)*, `DELETE {id}` |
| **Operations** | `RateCardsController` | `api/rate-cards` | `GET`, `GET {id}`, `POST`, `PUT {id}`, `DELETE {id}` |
| **Operations** | `JobsController` | `api/jobs` | `GET`, `GET {id}`, `GET vehicle-setup`, `GET customers`, `GET crew-candidates`, `POST`, `PUT {id}`, `DELETE {id}` |
| **Operations** | `AdditionalJobsController` | `api/additional-jobs` | `GET`, `GET {id}`, `POST`, `PUT {id}`, `DELETE {id}` |
| **Operations** | `JobPaymentsController` | `api/job-payments` | `GET`, `GET {id}`, `POST`, `POST client-batch`, `PUT {id}`, `DELETE {id}` |
| **Financials** | `AccountNumbersController` | `api/accounts` | `GET ifsc/{ifsc}`, `GET`, `GET {id}`, `POST`, `PUT {id}`, `DELETE {id}` |
| **Financials** | `SalaryConfigsController` | `api/salary-configs` | `GET`, `GET {id}`, `GET resolve`, `GET monthly-proration`, `POST`, `PUT {id}`, `DELETE {id}` |
| **Financials** | `AmountTalliesController` | `api/amount-tallies` | `GET`, `GET unsettled-crew`, `GET {id}`, `POST`, `PUT {id}`, `DELETE {id}` |
| **Reports** | `ReportsController` | `api/reports` | `GET dashboard`, `GET financial`, `GET vehicle-utilization`, `GET driver-payroll` |
| **System Logs** | `DataAuditsController` | `api/system/data-audits` | `GET`, `GET {id}` *(Strictly active `IsSystemUser && Developer` only)* |
| **System Logs** | `ErrorLogsController` | `api/system/error-logs` | `GET`, `GET {id}`, `POST client` *(AllowAnonymous)* |
| **System Logs** | `LoginHistoriesController` | `api/system/login-histories` | `GET` |
| **System Catalog** | `TablesController` | `api/system/tables` | `GET` |
| **Localization** | `TranslationController` | `api/system/translate` | `POST` *(AllowAnonymous batch translation)* |
| **Media Uploads** | `UploadsController` | `api/uploads` | `POST`, `DELETE` *(Cloudinary file upload & asset removal)* |

---

## 5. UI Workflow (`TRAMSUI` Routing, State, Modals & UX Flows)

### 5.1 Route Map, Layouts & RBAC Guards (`AppRoutes.tsx`)

```mermaid
flowchart TD
    START["App Mount (main.tsx -> App.tsx)"] --> PUB{"Public vs Protected?"}
    PUB -->|Public| AUTHL["AuthLayout\n/login, /register, /forgot-password"]
    PUB -->|ProtectedRoute| ROLECHK{"RoleBasedRoute"}
    ROLECHK -->|"Driver-only & no workspace menus"| DRV["DriverLayout (/driver -> JobsPage)"]
    ROLECHK -->|"Management Roles or Permitted Menu"| DASHL["DashboardLayout\nCollapsible Sidebar + PreferenceControls"]
    DASHL --> MGUARD["MenuRouteGuard (per-route menuKeys)\n+ usePermittedTabs (per-tab menuKey & systemOnly)"]
```

| Route Path | Feature Page | Layout & Access Guard | Tabs / Sub-Views |
|---|---|---|---|
| `/login` | `LoginPage` | `AuthLayout` (Public) | Split `SmokeLogin`, JWT session hydration, smart role landing (`getLandingRouteForUser`) |
| `/register` | `RegisterPage` | `AuthLayout` (Public) | Step 1: Org + Owner form -> Step 2: 6-digit OTP verify/resend -> Verified `TNT-XXXX` copy card |
| `/forgot-password` | `ForgotPasswordPage` | `AuthLayout` (Public) | Step 1: Email -> Step 2: 6-digit OTP -> Step 3: Reset Password using `ResetToken` |
| `/` | `DashboardPage` | `DashboardLayout` (`dashboard`) | KPI `StatCard`s, Margin health bars, `ExpenseDonutChart`, Recent Jobs/Expenses/Fleet/Maintenance |
| `/organizations` | `OrganizationsPage` | `DashboardLayout` (`organizations`) | Tenant CRUD, `TNT-XXXX` copy banner |
| `/vehicles` | `VehiclesPage` | `DashboardLayout` (`vehicles` + 4 master keys) | 5 Tabs: `Vehicles`, `Categories`, `Types`, `Brands`, `Fuel Types` |
| `/implements` | `ImplementsPage` | `DashboardLayout` (`implements`, `implementation_masters`) | 2 Tabs: `Implement Assets` (`IMP-XXXX`), `Implementation Masters` |
| `/drivers` | `DriversPage` | `DashboardLayout` (`drivers`) | Driver compliance CRUD (`licenseNo`, `licenseExpiryDate`, `experienceYears`, `specialization`) |
| `/jobs` | `JobsPage` | `DashboardLayout` (`jobs`, `waiting_charges`, `rate_cards`, `job_payments`) | 4 Tabs: `Jobs` (`JobFormModal`), `Waiting Charges`, `Rate Cards` (`RateCardFormModal`), `Job Payments` |
| `/maintenance` | `MaintenancePage` | `DashboardLayout` (`maintenance`, `maintenance_types`) | 2 Tabs: `Service Records`, `Maintenance Types` |
| `/expenses` | `ExpensesPage` | `DashboardLayout` (`expenses`, `expense_categories`) | 2 Tabs: `Expenses` (with summary KPIs & vehicle/maintenance/implement links), `Expense Categories` |
| `/financials` | `FinancialsPage` | `DashboardLayout` (`financials`, `salary_configs`, `bank_accounts`) | 3 Tabs: `Amount Tallies`, `Salary Configs` (+ Pro-ration modal), `Bank Accounts` (IFSC lookup) |
| `/reports` | `ReportsPage` | `DashboardLayout` (`reports`, `vehicle_utilization_report`, `driver_payroll_report`) | 3 Tabs: `Financial Statement`, `Vehicle Utilization`, `Driver Payroll` |
| `/audit-logs` | `AuditLogsPage` | `DashboardLayout` (`audit_logs` + 4 sub-keys) | 5 Tabs: `Data Audits` (`systemOnly`), `Error Logs`, `UI Error Cache`, `Login History`, `Table Catalog` |
| `/settings` | `SettingsPage` | `DashboardLayout` (`settings` + 6 sub-keys) | 7 Tabs: `Users`, `Roles`, `User Roles`, `Role Permissions` (Matrix), `Menus`/`Actions`/`Menu Actions` (`systemOnly`) |
| `/driver` | `JobsPage` | `DriverLayout` (`Driver` + management roles) | Clean header-only layout focused on job execution |

### 5.2 Core UI Infrastructure & State Flows
- **Axios Request & Response Pipeline (`src/services/api.ts` + `constants/index.ts`):**
  - Automatically falls back to `/api` (Vite dev/preview proxy) if a loopback API origin (`localhost` / `127.0.0.1`) is opened from a non-loopback origin (e.g., `ngrok`), preventing Chromium Private Network Access blocks.
  - Request interceptor attaches `Authorization: Bearer <token>`, `X-Tenant-Id` (for active system Developer switcher; bypassed on `/tenants` when scope is `0`), and `Accept-Language`.
  - Response interceptor clears auth storage and redirects to `/login` on `401`, and captures `>= 500`, `408`, or network failures into `errorLogger.service.ts` (`localStorage` queue of up to `50` entries synced to `POST /api/system/error-logs/client`).
- **Zustand Stores (`src/store/`):**
  - `authStore.ts`: Persists JWT/user profile, manages `activeTenantId` (strictly for active system `Developer`), invalidates `cacheStore` on tenant switch or session change, and hydrates profile via `GET /api/auth/me`.
  - `cacheStore.ts`: Lookup memoization (`getOrFetch` / prefix `invalidate`) avoiding redundant dropdown calls across tabs.
  - `preferencesStore.ts`: Persists `language` (`en`/`ta`/`hi`), `theme`, and `voiceLang` (`auto`/`en-IN`/`ta-IN`/`hi-IN`) into `localStorage` and updates `<html data-theme="..." class="dark">`.
  - `toastStore.ts`: Global non-blocking toast notifications (`ToastContainer`).
- **Schema-Driven CRUD, Draft Auto-Save & Inline Master Creation (`CrudPanel` + `DataTable` + `useCreateDraft`):**
  - `DataTable`: Renders mobile card layout (`< 768px`) and sticky-header table (`>= 768px`), debounced (`320ms`) voice-enabled search, page sizes (`10/20/50/100`), and recursive node translation (`translateReactNode`).
  - `useCreateDraft`: Automatically persists unsaved Create-modal inputs in `localStorage` keyed by `scope + userId + activeTenantId` (excluding sensitive fields), restoring them on reopen with `DraftNoticeBanner` and one-click Discard.
  - `Select`: Portal floating dropdown with keyboard navigation, voice search, translated labels preserving numeric IDs, and `onCreateOption` inline creation.

### 5.3 Complex Multi-Step UI Workflows
1. **Multi-Unit Rate Card Workflow (`RateCardFormModal`):**
   - Switch **Applies To Scope** (`Vehicle Type` | `Vehicle` | `Implement`), optionally bind to a `Customer`, set `WaitingChargePerHour`, and add one or more unit lines (`ChargeType` × `UnitsType` × `UnitRate` × `MinUnits` × `IsMandatory`).
2. **Multi-Vehicle / Multi-Day Job Dispatch Workflow (`JobFormModal`):**
   - Select Customer, start/end dates, location, and `JobStatus`, then add one or more **Vehicle Work Logs**.
   - Selecting a vehicle calls `GET /api/jobs/vehicle-setup` to load compatible implements, pre-fill `StartReading` from `LastEndReading` (or `CurrentKilometers`), auto-select the highest-priority `RateCard`, and populate `BillingItems` lines.
   - Changing `EndReading` can sync `(EndReading - StartReading)` directly into the primary billing quantity.
   - Adding crew rows auto-infers `SuggestedRoleId` from `crewCandidates` and calls `GET /api/salary-configs/resolve` to preview `MatchTier`, `SalaryBasis`, `EarnedAmount`, and `DefaultBata`.
   - Submitting displays `GeneratedCodeBanner` with one-click copy for the generated `JOB-XXXX` key.
3. **Financials & Payroll UI Workflows (`FinancialsPage`):**
   - **Amount Tallies:** Selecting an entry from the **Settle Unsettled Crew Wage** dropdown auto-populates `userId`, `amount = totalPayable`, and `transactionType = Salary`.
   - **Salary Configs:** Supports filtering by Crew Role, Pay Basis, and Permanent vs. Temporary Override mode, plus the **Monthly Pro-ration Calculator Modal** calling `GET /api/salary-configs/monthly-proration`.
   - **Bank Accounts:** Entering a valid 11-character IFSC triggers `onAsyncEffect` (`GET /api/accounts/ifsc/{code}`, with direct Razorpay fallback) to auto-fill `Bank Name` and `Branch Name`, while `accountNo` uses maskable input and masked display (`********1234`).
4. **Multilingual, Theme & Voice UX (`PreferenceControls` & `useVoiceInput`):**
   - **8 Selectable UI Themes:** *Light* (`Neon Lime Light` [default], `Corporate Slate`, `Ocean Teal`, `Warm Amber`, `Royal Violet`) & *Dark* (`Charcoal Dark`, `Midnight Indigo`, `Dark Obsidian`).
   - **3 Languages:** `English`, `தமிழ்` (Tamil), `हिन्दी` (Hindi) combining instant static dictionary lookup (`translations.ts`) with queued backend batch translation (`POST /api/system/translate`).
   - **Voice Input:** Microphone button on `Input`, `Textarea`, `Select` search, and `DataTable` search using Web Speech API in `en-IN`, `ta-IN`, or `hi-IN`.

---

## 6. Complete Database Table Structure & Enum Reference (v2 — 36 Tables, 13 Enums)

- **Schema:** `trams`
- **Table Prefix:** `tb_trams_`
- **Naming Convention:** Lowercase `snake_case` for all tables and columns
- **Enums:** Stored as PostgreSQL `INTEGER` (`int4`) via `.HasConversion<int>()`
- **Soft Delete:** Entities implementing `ISoftDeletable` carry `is_delete BOOLEAN NOT NULL DEFAULT false` and global EF Core query filters (`!e.IsDelete`)
- **v2 Schema Summary:** **36 Tables** + **13 Enums** *(Migration #20 retired `CrewRoleType` enum in favor of foreign keys to `tb_trams_role`)* + **20 EF Core Migrations** (`trams.tb_trams_ef_migrations_history`)

### 6.1 Domain Entity Relationship Overview

```mermaid
erDiagram
    tb_trams_tenant_master ||--o{ tb_trams_user : "tenant_id"
    tb_trams_user ||--o{ tb_trams_user_role_mapping : "user_id"
    tb_trams_role ||--o{ tb_trams_user_role_mapping : "role_id"
    tb_trams_user ||--o| tb_trams_driver_operator_detail : "user_id"
    tb_trams_menu_master ||--o{ tb_trams_menu_action_mapping : "menu_id"
    tb_trams_action_master ||--o{ tb_trams_menu_action_mapping : "action_id"
    tb_trams_role ||--o{ tb_trams_access_permission_mapping : "role_id"

    tb_trams_vehicle_category ||--o{ tb_trams_vehicle_type : "vehicle_category_id"
    tb_trams_vehicle_type ||--o{ tb_trams_vehicle : "vehicle_type_id"
    tb_trams_vehicle_brand ||--o{ tb_trams_vehicle : "vehicle_brand_id"
    tb_trams_fuel_type ||--o{ tb_trams_vehicle : "fuel_type_id"
    tb_trams_vehicle ||--o{ tb_trams_vehicle_maintenance_record : "vehicle_id"
    tb_trams_maintenance_type ||--o{ tb_trams_vehicle_maintenance_record : "maintenance_type_id"
    tb_trams_expense_category ||--o{ tb_trams_expense : "expense_category_id"
    tb_trams_vehicle ||--o{ tb_trams_expense : "vehicle_id"

    tb_trams_rate_card ||--|{ tb_trams_rate_card_item : "rate_card_id"
    tb_trams_job ||--|{ tb_trams_job_vehicle_log : "job_id"
    tb_trams_job_vehicle_log ||--|{ tb_trams_job_billing_item : "job_vehicle_log_id"
    tb_trams_job_vehicle_log ||--o{ tb_trams_job_crew_assignment : "job_vehicle_log_id"
    tb_trams_salary_config ||--o{ tb_trams_job_crew_assignment : "salary_config_id"
    tb_trams_job ||--o{ tb_trams_additional_job : "job_id"
    tb_trams_job ||--o{ tb_trams_job_payment : "job_id"
    tb_trams_job_crew_assignment ||--o{ tb_trams_amount_tally : "job_crew_id"
    tb_trams_user ||--o{ tb_trams_account_number : "user_id"
```

### 6.2 Enum Reference (`TRAMSAPI.Domain.Enums` — 13 Enums)

| # | Enum Name | Values (`int = Name`) | Used By |
|---|---|---|---|
| 1 | `UnitsType` | `1=Hours`, `2=Kilometers`, `3=Days`, `4=Feet`, `5=Bag`, `6=Acre`, `7=Ton`, `8=Trip`, `9=Load`, `10=Fixed` | `tb_trams_rate_card_item.unit_type`, `tb_trams_job_billing_item.unit_type` |
| 2 | `ChargeType` | `1=Base_Vehicle_Charge`, `2=Extra_Unit_Charge`, `3=Implement_Charge`, `4=Crew_Manpower_Charge`, `5=Waiting_Charge`, `6=Bata_Toll_Other` | `tb_trams_rate_card_item.charge_type`, `tb_trams_job_billing_item.charge_type` |
| 3 | `SalaryBasisType` | `1=Monthly_Fixed`, `2=Daily_Wage`, `3=Per_Hour`, `4=Per_Km`, `5=Per_Trip`, `6=Per_Ton`, `7=Per_Bag`, `8=Per_Acre`, `9=Percentage_Of_Job_Amount`, `10=Fixed_Per_Job` | `tb_trams_salary_config.salary_basis` |
| 4 | `JobStatusType` | `1=Scheduled`, `2=In_Progress`, `3=Completed`, `4=Cancelled` | `tb_trams_job.job_status` |
| 5 | `SettlementType` | `1=Fully_Paid`, `2=Partially_Paid` | `tb_trams_job_payment.settlement_status` |
| 6 | `TransactionType` | `1=Salary`, `2=Bonus`, `3=Investment`, `4=Withdrawal`, `5=Fine`, `6=Other` | `tb_trams_amount_tally.transaction_type` |
| 7 | `OwnerShipType` | `1=Own`, `2=Rental`, `3=Lease` | `tb_trams_vehicle.ownership_type`, `tb_trams_implement_asset.ownership_type` |
| 8 | `Status` | `1=Active`, `2=Inactive`, `3=Maintenance`, `4=Available`, `5=Assigned` | `tb_trams_vehicle.vehicle_status`, `tb_trams_implement_asset.status` |
| 9 | `VehicleMasterStatus` | `0=Inactive`, `1=Active`, `2=Deleted` | `vehicle_category.status`, `vehicle_type.status`, `vehicle_brand.status`, `fuel_type.status` |
| 10 | `AuditActionType` | `1=INSERT` *(Insert)*, `2=UPDATE` *(Update)*, `3=DELETE` *(Delete)* | `tb_trams_data_audit.action` |
| 11 | `EventType` | `1=LOGIN`, `2=LOGOUT`, `3=FAILED_LOGIN` | `tb_trams_user_login_history.event_type` |
| 12 | `HttpMethodType` | `1=GET`, `2=POST`, `3=PUT`, `4=DELETE`, `5=PATCH`, `6=HEAD`, `7=OPTIONS` | `tb_trams_error_log.http_method` |
| 13 | `Purpose` | `1=RESET_PASSWORD`, `2=VERIFY_EMAIL`, `3=VERIFY_PHONE` | `tb_trams_user_otp_verification.purpose` |

*(Note: The legacy `CrewRoleType` enum was removed in Migration #20 and replaced by normalized `role_id` foreign keys to `tb_trams_role`, where global roles `4=Driver`, `5=Operator`, `6=Helper`, `7=Conductor`, `8=Loader/Unloader` are seeded.)*

### 6.3 Complete Table & Column Definitions (36 Tables + Migrations History)

#### Domain 1: Multi-Tenancy, Identity & RBAC (11 Tables)

1. **`tb_trams_tenant_master` (`TenantMaster`)** — Registered company/organization tenants.
   - Columns: `tenant_id` (`BIGINT PK IDENTITY`), `business_name` (`VARCHAR(150) NOT NULL`), `tenant_code` (`VARCHAR(50) NOT NULL`), `company_email` (`VARCHAR(150) NULL`), `company_phone_no` (`VARCHAR(20) NULL`), `logo_url` (`VARCHAR(500) NULL`), `is_active` (`BOOLEAN NOT NULL DEFAULT true`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `updated_at` (`TIMESTAMPTZ NULL`), `updated_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
   - Indexes: `PK_tb_trams_tenant_master`, `IX_tb_trams_tenant_master_tenant_code` `UNIQUE (tenant_code) WHERE is_delete = false`

2. **`tb_trams_user` (`User`)** — User accounts (admins, staff, drivers, operators, helpers, conductors, loaders, customers).
   - Columns: `user_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL FK -> tb_trams_tenant_master`), `name` (`VARCHAR(150) NOT NULL`), `email` (`VARCHAR(150) NULL`), `phone_no` (`VARCHAR(20) NOT NULL`), `alternate_phone_no` (`VARCHAR(20) NULL`), `address` (`VARCHAR(255) NULL`), `profile_image_url` (`VARCHAR(500) NULL`), `password_hash` (`VARCHAR(255) NOT NULL`), `is_system_user` (`BOOLEAN NOT NULL DEFAULT false`), `is_active` (`BOOLEAN NOT NULL DEFAULT true`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `updated_at` (`TIMESTAMPTZ NULL`), `updated_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
   - Indexes: `PK_tb_trams_user`, `IX_tb_trams_user_tenant_id`, `ix_tb_trams_user_lower_email_active` `(LOWER(email)) WHERE is_delete = false`, `ix_tb_trams_user_tenant_created` `(tenant_id, created_at DESC) WHERE is_delete = false`

3. **`tb_trams_role` (`Role`)** — RBAC role definitions (`tenant_id = 0` for global roles `Developer`, `Owner`, `Client/Customer`, `Driver`, `Operator`, `Helper`, `Conductor`, `Loader/Unloader`).
   - Columns: `role_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `role_name` (`VARCHAR(50) NOT NULL`), `description` (`VARCHAR(255) NULL`), `is_system_role` (`BOOLEAN NOT NULL DEFAULT false`), `is_active` (`BOOLEAN NOT NULL DEFAULT true`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
   - Indexes: `PK_tb_trams_role`, `IX_tb_trams_role_tenant_id_role_name` `UNIQUE (tenant_id, role_name) WHERE is_delete = false`, `ix_tb_trams_role_tenant_sys_active` `(tenant_id, is_system_role, is_active) WHERE is_delete = false`

4. **`tb_trams_user_role_mapping` (`UserRoleMapping`)** — Maps users to assigned roles within a tenant.
   - Columns: `user_role_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL FK`), `user_id` (`BIGINT NOT NULL FK`), `role_id` (`BIGINT NOT NULL FK`), `is_active` (`BOOLEAN NOT NULL DEFAULT true`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
   - Indexes: `PK`, FKs (`tenant_id`, `user_id`, `role_id`), `ix_tb_trams_user_role_mapping_tenant_user_active` `(tenant_id, user_id, is_active) WHERE is_delete = false`

5. **`tb_trams_driver_operator_detail` (`DriverOperatorDetail`)** — 1:1 license and specialization metadata for drivers/operators.
   - Columns: `driver_operator_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL FK`), `user_id` (`BIGINT NOT NULL UNIQUE FK`), `license_no` (`VARCHAR(50) NULL`), `license_expiry_date` (`DATE NULL`), `experience_years` (`INTEGER NULL`), `specialization` (`VARCHAR(100) NULL`), `license_front_url` (`VARCHAR(500) NULL`), `license_back_url` (`VARCHAR(500) NULL`), `is_active` (`BOOLEAN NOT NULL DEFAULT true`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NOT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
   - Indexes: `PK`, `UNIQUE (user_id)`, `UNIQUE (tenant_id, user_id) WHERE is_delete = false`

6. **`tb_trams_menu_master` (`MenuMaster`)** — Self-referencing hierarchical navigation menus (`36` seeded).
   - Columns: `menu_id` (`BIGINT PK IDENTITY`), `menu_name` (`VARCHAR(100) NOT NULL`), `menu_key` (`VARCHAR(100) NOT NULL`), `parent_menu_id` (`BIGINT NULL FK -> menu_master`), `is_system_menu` (`BOOLEAN NOT NULL DEFAULT false`), `display_order` (`INTEGER NOT NULL DEFAULT 0`), `is_active` (`BOOLEAN NOT NULL DEFAULT true`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
   - Indexes: `PK`, `UNIQUE (menu_key) WHERE is_delete = false`, `IX_tb_trams_menu_master_parent_menu_id`

7. **`tb_trams_action_master` (`ActionMaster`)** — System permission actions (`View`, `Create`, `Edit`, `Delete`).
   - Columns: `action_id` (`BIGINT PK IDENTITY`), `action_name` (`VARCHAR(100) NOT NULL`), `description` (`VARCHAR(255) NULL`), `is_active` (`BOOLEAN NOT NULL DEFAULT true`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)

8. **`tb_trams_menu_action_mapping` (`MenuActionMapping`)** — Available actions per menu node.
   - Columns: `menu_action_mapping_id` (`BIGINT PK IDENTITY`), `menu_id` (`BIGINT NOT NULL FK`), `action_id` (`BIGINT NOT NULL FK`), `is_active` (`BOOLEAN NOT NULL DEFAULT true`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)

9. **`tb_trams_access_permission_mapping` (`AccessPermissionMapping`)** — Role or user permissions granted per menu action per tenant.
   - Columns: `access_permission_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL FK`), `role_id` (`BIGINT NULL FK`), `user_id` (`BIGINT NULL FK`), `menu_id` (`BIGINT NULL FK`), `action_id` (`BIGINT NOT NULL FK`), `is_active` (`BOOLEAN NOT NULL DEFAULT true`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
   - Indexes: `PK`, FKs, `ix_tb_trams_access_perm_tenant_role_active` `(tenant_id, role_id, is_active) WHERE is_delete = false`, `ix_tb_trams_access_perm_tenant_user_active` `(tenant_id, user_id, is_active) WHERE is_delete = false`

10. **`tb_trams_user_login_history` (`UserLoginHistory`)** — Auth event log (no soft delete).
    - Columns: `login_history_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NULL FK`), `user_id` (`BIGINT NULL FK`), `event_type` (`INTEGER NOT NULL`, Enum `EventType`), `event_time` (`TIMESTAMPTZ NOT NULL`), `ip_address` (`VARCHAR(50) NULL`), `device_info` (`VARCHAR(255) NULL`)
    - Indexes: `PK`, `ix_tb_trams_user_login_history_tenant_event` `(tenant_id, event_time DESC)`

11. **`tb_trams_user_otp_verification` (`UserOtpVerification`)** — Hashed OTP verification state (no soft delete).
    - Columns: `otp_id` (`BIGINT PK IDENTITY`), `user_id` (`BIGINT NOT NULL FK`), `otp_hash` (`VARCHAR(255) NOT NULL`), `purpose` (`INTEGER NOT NULL`, Enum `Purpose`), `is_verified` (`BOOLEAN NOT NULL DEFAULT false`), `attempt_count` (`INTEGER NOT NULL DEFAULT 0`), `created_at` (`TIMESTAMPTZ NOT NULL`)

#### Domain 2: Vehicle & Implement Asset Masters (7 Tables)

12. **`tb_trams_vehicle_category` (`VehicleCategory`)** — Top-level vehicle categories.
    - Columns: `vehicle_category_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `category_name` (`VARCHAR(100) NOT NULL`), `description` (`VARCHAR(255) NULL`), `status` (`INTEGER NOT NULL DEFAULT 1`, Enum `VehicleMasterStatus`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NOT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)

13. **`tb_trams_vehicle_type` (`VehicleType`)** — Specific vehicle/machinery types used by vehicles, rate cards, implements & salary rules.
    - Columns: `vehicle_type_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `vehicle_category_id` (`BIGINT NOT NULL FK`), `type_name` (`VARCHAR(100) NOT NULL`), `description` (`VARCHAR(255) NULL`), `status` (`INTEGER NOT NULL DEFAULT 1`, Enum `VehicleMasterStatus`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NOT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)

14. **`tb_trams_vehicle_brand` (`VehicleBrand`)** — Manufacturers/brands.
    - Columns: `vehicle_brand_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `brand_name` (`VARCHAR(100) NOT NULL`), `description` (`VARCHAR(255) NULL`), `status` (`INTEGER NOT NULL DEFAULT 1`, Enum `VehicleMasterStatus`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NOT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)

15. **`tb_trams_fuel_type` (`FuelType`)** — Fuel types (Diesel, Petrol, Electric, etc.).
    - Columns: `fuel_type_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `fuel_name` (`VARCHAR(50) NOT NULL`), `status` (`INTEGER NOT NULL DEFAULT 1`, Enum `VehicleMasterStatus`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NOT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)

16. **`tb_trams_vehicle` (`Vehicle`)** — Core fleet vehicles/machinery.
    - Columns: `vehicle_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `vehicle_type_id` (`BIGINT NOT NULL FK`), `vehicle_brand_id` (`BIGINT NOT NULL FK`), `fuel_type_id` (`BIGINT NOT NULL FK`), `vehicle_number` (`VARCHAR(50) NOT NULL`), `model_name` (`VARCHAR(100) NULL`), `manufacturing_year` (`INTEGER NULL`), `purchase_date` (`DATE NULL`), `purchase_price` (`NUMERIC(18,2) NULL`), `current_kilometers` (`NUMERIC(18,2) NULL`), `top_speed` (`NUMERIC(18,2) NULL`), `is_implement` (`BOOLEAN NOT NULL DEFAULT false`), `ownership_type` (`INTEGER NOT NULL`, Enum `OwnerShipType`), `vehicle_status` (`INTEGER NOT NULL`, Enum `Status`), `image_url` (`VARCHAR(500) NULL`), `rc_book_url` (`VARCHAR(500) NULL`), `insurance_url` (`VARCHAR(500) NULL`), `fitness_cert_url` (`VARCHAR(500) NULL`), `permit_url` (`VARCHAR(500) NULL`), `description` (`VARCHAR(500) NULL`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NOT NULL`), `updated_at` (`TIMESTAMPTZ NULL`), `updated_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
    - Indexes: `PK`, FKs, `ix_tb_trams_vehicle_tenant_created`, `ix_tb_trams_vehicle_tenant_status`, `ix_tb_trams_vehicle_tenant_number`

17. **`tb_trams_implementation_master` (`ImplementationMaster`)** — Implement definitions optionally scoped to `vehicle_type_id`.
    - Columns: `implementation_master_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `vehicle_type_id` (`BIGINT NULL`), `implementation_name` (`VARCHAR(150) NOT NULL`), `description` (`VARCHAR(255) NULL`), `is_active` (`BOOLEAN NOT NULL DEFAULT true`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NOT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)

18. **`tb_trams_implement_asset` (`ImplementAsset`)** — Physical implement attachments (`IMP-XXXX`).
    - Columns: `implement_asset_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `implement_master_id` (`BIGINT NULL`), `implement_code` (`VARCHAR(50) NOT NULL`), `name` (`VARCHAR(150) NULL`), `ownership_type` (`INTEGER NOT NULL`, Enum `OwnerShipType`), `status` (`INTEGER NOT NULL`, Enum `Status`), `image_url` (`VARCHAR(500) NULL`), `description` (`VARCHAR(500) NULL`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NOT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
    - Indexes: `PK`, `ix_tb_trams_implement_asset_tenant_created` `(tenant_id, created_at DESC) WHERE is_delete = false`

#### Domain 3: Maintenance & Expenses (4 Tables)

19. **`tb_trams_maintenance_type` (`MaintenanceType`)** — Maintenance/service types.
    - Columns: `maintenance_type_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `maintenance_name` (`VARCHAR(100) NOT NULL`), `description` (`VARCHAR(255) NULL`), `is_active` (`BOOLEAN NOT NULL DEFAULT true`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NOT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)

20. **`tb_trams_vehicle_maintenance_record` (`VehicleMaintenanceRecord`)** — Servicing logs per vehicle or implement asset.
    - Columns: `vehicle_maintenance_record_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `vehicle_id` (`BIGINT NULL FK`), `implement_asset_id` (`BIGINT NULL FK -> tb_trams_implement_asset`), `maintenance_type_id` (`BIGINT NOT NULL FK`), `service_date` (`DATE NOT NULL`), `service_reading` (`NUMERIC(18,2) NULL`), `service_performed_by` (`VARCHAR(150) NULL`), `service_provider_name` (`VARCHAR(150) NULL`), `description` (`VARCHAR(500) NULL`), `next_service_reading` (`NUMERIC(18,2) NULL`), `invoice_url` (`VARCHAR(500) NULL`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NOT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
    - Indexes: `PK`, FKs, `IX_tb_trams_vehicle_maintenance_record_implement_asset_id`, `ix_tb_trams_maint_rec_tenant_service_date` `(tenant_id, service_date DESC) WHERE is_delete = false`

21. **`tb_trams_expense_category` (`ExpenseCategory`)** — Expense categories.
    - Columns: `expense_category_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `category_name` (`VARCHAR(100) NOT NULL`), `description` (`VARCHAR(255) NULL`), `is_active` (`BOOLEAN NOT NULL DEFAULT true`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NOT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)

22. **`tb_trams_expense` (`Expense`)** — Operational and vehicle/implement/maintenance-linked expenditures.
    - Columns: `expense_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `expense_category_id` (`BIGINT NOT NULL FK`), `is_for_vehicle` (`BOOLEAN NOT NULL DEFAULT true`), `vehicle_id` (`BIGINT NULL FK`), `implement_asset_id` (`BIGINT NULL FK -> tb_trams_implement_asset`), `vehicle_maintenance_record_id` (`BIGINT NULL FK`), `expense_date` (`DATE NOT NULL`), `title` (`VARCHAR(150) NOT NULL`), `amount` (`NUMERIC(18,2) NOT NULL`), `payment_mode` (`VARCHAR(50) NOT NULL`), `vendor_name` (`VARCHAR(150) NULL`), `bill_number` (`VARCHAR(100) NULL`), `bill_image_url` (`VARCHAR(500) NULL`), `description` (`VARCHAR(500) NULL`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NOT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
    - Indexes: `PK`, FKs, `IX_tb_trams_expense_implement_asset_id`, `ix_tb_trams_expense_tenant_date` `(tenant_id, expense_date DESC) WHERE is_delete = false`, `ix_tb_trams_expense_tenant_vehicle` `(tenant_id, vehicle_id) WHERE is_delete = false`

#### Domain 4: Operations, Billing & Financials (11 Tables — Upgraded in v2)

23. **`tb_trams_rate_card` (`RateCard`)** `[UPDATED IN v2]` — Multi-unit rate card header scoped to `vehicle_type_id`, `vehicle_id`, `implement_master_id`, or `implement_asset_id`, with optional `customer_id` and `waiting_charge_per_hour`.
    - Columns: `rate_card_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `rate_card_name` (`VARCHAR(150) NOT NULL`), `vehicle_type_id` (`BIGINT NULL FK`), `vehicle_id` (`BIGINT NULL FK`), `implement_master_id` (`BIGINT NULL FK -> tb_trams_implementation_master`), `implement_asset_id` (`BIGINT NULL FK`), `customer_id` (`BIGINT NULL`), `waiting_charge_per_hour` (`NUMERIC(18,2) NULL`), `is_active` (`BOOLEAN NOT NULL DEFAULT true`), `description` (`VARCHAR(500) NULL`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `updated_at` (`TIMESTAMPTZ NULL`), `updated_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
    - Indexes: `PK`, FKs, `IX_tb_trams_rate_card_implement_master_id`, `ix_tb_trams_rate_card_tenant_vtype_veh` `(tenant_id, vehicle_type_id, vehicle_id) WHERE is_delete = false`

24. **`tb_trams_rate_card_item` (`RateCardItem`)** `[NEW IN v2]` — Unlimited multi-unit pricing lines per rate card.
    - Columns: `rate_card_item_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `rate_card_id` (`BIGINT NOT NULL FK -> tb_trams_rate_card`), `charge_type` (`INTEGER NOT NULL`, Enum `ChargeType`), `unit_type` (`INTEGER NOT NULL`, Enum `UnitsType`), `unit_rate` (`NUMERIC(18,2) NOT NULL`), `min_units` (`NUMERIC(18,2) NULL DEFAULT 0`), `is_mandatory` (`BOOLEAN NOT NULL DEFAULT true`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
    - Indexes: `PK`, `ix_tb_trams_rate_card_item_card` `(tenant_id, rate_card_id) WHERE is_delete = false`

25. **`tb_trams_job` (`Job`)** `[UPDATED IN v2]` — Multi-vehicle & multi-day Job Order header with sequential `job_key` (`JOB-XXXX`).
    - Columns: `job_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `job_key` (`VARCHAR(100) NOT NULL`), `customer_id` (`BIGINT NOT NULL`), `job_start_date` (`DATE NOT NULL`), `job_end_date` (`DATE NULL`), `work_location` (`VARCHAR(255) NULL`), `job_status` (`INTEGER NOT NULL DEFAULT 1`, Enum `JobStatusType`), `subtotal_amount` (`NUMERIC(18,2) NOT NULL DEFAULT 0`), `additional_amount` (`NUMERIC(18,2) NOT NULL DEFAULT 0`), `total_amount` (`NUMERIC(18,2) NOT NULL DEFAULT 0`), `notes` (`VARCHAR(500) NULL`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `updated_at` (`TIMESTAMPTZ NULL`), `updated_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
    - Indexes: `PK`, `UX_tb_trams_job_tenant_job_key` `UNIQUE (tenant_id, job_key) WHERE is_delete = false`, `ix_tb_trams_job_tenant_created` `(tenant_id, created_at DESC) WHERE is_delete = false`

26. **`tb_trams_job_vehicle_log` (`JobVehicleLog`)** `[NEW IN v2]` — Per-vehicle, per-day execution log under a job.
    - Columns: `job_vehicle_log_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `job_id` (`BIGINT NOT NULL FK -> tb_trams_job`), `work_date` (`DATE NOT NULL`), `vehicle_id` (`BIGINT NOT NULL FK -> tb_trams_vehicle`), `implement_asset_id` (`BIGINT NULL FK -> tb_trams_implement_asset`), `rate_card_id` (`BIGINT NULL FK -> tb_trams_rate_card`), `start_reading` (`NUMERIC(18,2) NULL`), `end_reading` (`NUMERIC(18,2) NULL`), `start_time` (`TIMESTAMPTZ NULL`), `end_time` (`TIMESTAMPTZ NULL`), `line_total_amount` (`NUMERIC(18,2) NOT NULL DEFAULT 0`), `remarks` (`VARCHAR(500) NULL`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
    - Indexes: `PK`, `ix_tb_trams_jvl_tenant_job` `(tenant_id, job_id) WHERE is_delete = false`, `ix_tb_trams_jvl_tenant_vehicle_date` `(tenant_id, vehicle_id, work_date DESC) WHERE is_delete = false`

27. **`tb_trams_job_billing_item` (`JobBillingItem`)** `[NEW IN v2]` — Multiple billable unit rows per `JobVehicleLog`.
    - Columns: `job_billing_item_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `job_vehicle_log_id` (`BIGINT NOT NULL FK -> tb_trams_job_vehicle_log`), `charge_type` (`INTEGER NOT NULL`, Enum `ChargeType`), `unit_type` (`INTEGER NOT NULL`, Enum `UnitsType`), `quantity` (`NUMERIC(18,2) NOT NULL`), `rate_per_unit` (`NUMERIC(18,2) NOT NULL`), `amount` (`NUMERIC(18,2) NOT NULL`), `description` (`VARCHAR(255) NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
    - Indexes: `PK`, `ix_tb_trams_jbi_tenant_log` `(tenant_id, job_vehicle_log_id) WHERE is_delete = false`

28. **`tb_trams_job_crew_assignment` (`JobCrewAssignment`)** `[NEW IN v2]` — Multi-crew assignment per `JobVehicleLog` with matched role, salary rule, earned wage, bata, and settlement status.
    - Columns: `job_crew_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `job_vehicle_log_id` (`BIGINT NOT NULL FK -> tb_trams_job_vehicle_log`), `user_id` (`BIGINT NOT NULL FK -> tb_trams_user`), `role_id` (`BIGINT NOT NULL FK -> tb_trams_role`), `salary_config_id` (`BIGINT NULL FK -> tb_trams_salary_config`), `earned_amount` (`NUMERIC(18,2) NOT NULL DEFAULT 0`), `bata_allowance` (`NUMERIC(18,2) NULL DEFAULT 0`), `is_settled` (`BOOLEAN NOT NULL DEFAULT false`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
    - Indexes: `PK`, `IX_tb_trams_job_crew_assignment_role_id`, `ix_tb_trams_job_crew_log` `(tenant_id, job_vehicle_log_id) WHERE is_delete = false`, `ix_tb_trams_job_crew_user_settled` `(tenant_id, user_id, is_settled) WHERE is_delete = false`

29. **`tb_trams_additional_job` (`AdditionalJob`)** `[UPDATED IN v2]` — Waiting charges / extra work linked to `job_id` and optionally `job_vehicle_log_id`.
    - Columns: `waiting_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `job_id` (`BIGINT NOT NULL FK`), `job_vehicle_log_id` (`BIGINT NULL FK`), `waiting_start_time` (`TIMESTAMPTZ NOT NULL`), `waiting_end_time` (`TIMESTAMPTZ NOT NULL`), `amount` (`NUMERIC(18,2) NOT NULL`), `reason` (`VARCHAR(255) NULL`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
    - Indexes: `PK`, `ix_tb_trams_additional_job_tenant_job` `(tenant_id, job_id) WHERE is_delete = false`

30. **`tb_trams_job_payment` (`JobPayment`)** `[UPDATED IN v2]` — Client collections and settlement tracking with referential `job_id` FK.
    - Columns: `job_payment_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `job_id` (`BIGINT NOT NULL FK -> tb_trams_job`), `job_key` (`VARCHAR(100) NOT NULL`), `collected_amount` (`NUMERIC(18,2) NOT NULL`), `discount` (`NUMERIC(18,2) NULL`), `settlement_status` (`INTEGER NULL`, Enum `SettlementType`), `payment_type` (`VARCHAR(50) NULL`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `updated_at` (`TIMESTAMPTZ NULL`), `updated_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
    - Indexes: `PK`, `ix_tb_trams_job_payment_tenant_job`, `ix_tb_trams_job_payment_tenant_job_key`, `ix_tb_trams_job_payment_tenant_status`

31. **`tb_trams_account_number` (`AccountNumber`)** — AES-GCM encrypted bank account records (`enc:v1:...` + last 4 digits in `nonencrypted`).
    - Columns: `account_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `user_id` (`BIGINT NOT NULL FK`), `account_no` (`VARCHAR(256) NOT NULL`), `nonencrypted` (`INTEGER NOT NULL`), `bank_name` (`VARCHAR(100) NOT NULL`), `ifsc` (`VARCHAR(20) NOT NULL`), `branch_name` (`VARCHAR(100) NOT NULL`), `mobile_number` (`VARCHAR(20) NOT NULL`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
    - Indexes: `PK`, `ix_tb_trams_account_number_tenant_user` `(tenant_id, user_id) WHERE is_delete = false`

32. **`tb_trams_amount_tally` (`AmountTally`)** `[UPDATED IN v2]` — Staff payroll payouts, incentives, bonuses, fines, and crew wage settlements (`job_crew_id`).
    - Columns: `amount_tally_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `user_id` (`BIGINT NOT NULL FK`), `job_crew_id` (`BIGINT NULL FK -> tb_trams_job_crew_assignment`), `amount` (`NUMERIC(18,2) NOT NULL`), `transaction_type` (`INTEGER NOT NULL`, Enum `TransactionType`), `incentive` (`NUMERIC(18,2) NULL`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
    - Indexes: `PK`, `ix_tb_trams_amount_tally_tenant_created` `(tenant_id, created_at DESC) WHERE is_delete = false`

33. **`tb_trams_salary_config` (`SalaryConfig`)** `[UPDATED IN v2]` — Hierarchical payroll rules (person-specific, fleet default, role/vehicle/type/implement scoped, date-bounded temporary overrides).
    - Columns: `salary_config_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NOT NULL`), `user_id` (`BIGINT NULL FK`), `role_id` (`BIGINT NOT NULL FK -> tb_trams_role`), `vehicle_type_id` (`BIGINT NULL FK`), `vehicle_id` (`BIGINT NULL FK`), `implement_asset_id` (`BIGINT NULL FK`), `salary_basis` (`INTEGER NOT NULL`, Enum `SalaryBasisType`), `salary_amount` (`NUMERIC(18,2) NOT NULL`), `default_bata` (`NUMERIC(18,2) NULL DEFAULT 0`), `effective_from` (`DATE NOT NULL`), `effective_to` (`DATE NULL`), `is_temporary_override` (`BOOLEAN NOT NULL DEFAULT false`), `notes` (`VARCHAR(255) NULL`), `is_active` (`BOOLEAN NOT NULL DEFAULT true`), `created_at` (`TIMESTAMPTZ NOT NULL`), `created_by` (`BIGINT NULL`), `is_delete` (`BOOLEAN NOT NULL DEFAULT false`)
    - Indexes: `PK`, `IX_tb_trams_salary_config_role_id`, `ix_tb_trams_salary_config_lookup` `(tenant_id, user_id, role_id, is_active) WHERE is_delete = false`

#### Domain 5: System Catalog, Auditing & Error Telemetry (3 Tables + EF History)

34. **`tb_trams_table_list` (`TableList`)** — Master directory of all 36 `tb_trams_*` tables (no soft delete).
    - Columns: `table_list_id` (`BIGINT PK IDENTITY`), `table_name` (`VARCHAR(150) NOT NULL`), `created_at` (`TIMESTAMPTZ NOT NULL`)

35. **`tb_trams_data_audit` (`DataAudit`)** — Automated row-level JSON diff history (no soft delete).
    - Columns: `data_audit_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NULL`), `table_name` (`VARCHAR(150) NOT NULL`), `record_id` (`VARCHAR(100) NOT NULL`), `action` (`INTEGER NOT NULL`, Enum `AuditActionType`), `old_values` (`TEXT NULL`), `new_values` (`TEXT NULL`), `changed_columns` (`VARCHAR(500) NULL`), `user_id` (`BIGINT NULL`), `timestamp` (`TIMESTAMPTZ NOT NULL`)
    - Indexes: `PK`, `ix_tb_trams_data_audit_tenant_timestamp` `(tenant_id, timestamp DESC)`

36. **`tb_trams_error_log` (`ErrorLog`)** — Unified API & UI client exception telemetry (no soft delete).
    - Columns: `error_log_id` (`BIGINT PK IDENTITY`), `tenant_id` (`BIGINT NULL`), `user_id` (`BIGINT NULL`), `request_path` (`VARCHAR(500) NULL`), `http_method` (`INTEGER NULL`, Enum `HttpMethodType`), `status_code` (`INTEGER NULL`), `error_message` (`TEXT NULL`), `exception_type` (`VARCHAR(255) NULL`), `stack_trace` (`TEXT NULL`), `source` (`VARCHAR(255) NULL`), `created_at` (`TIMESTAMPTZ NOT NULL`)
    - Indexes: `PK`, `ix_tb_trams_error_log_created_at` `(created_at DESC)`, `ix_tb_trams_error_log_tenant_created_at` `(tenant_id, created_at DESC)`

- **EF Core Migration Tracking Table:** `trams.tb_trams_ef_migrations_history` (`MigrationId VARCHAR(150) PK`, `ProductVersion VARCHAR(32) NOT NULL`).

### 6.4 EF Core Migration History (20 Migrations)

| # | Migration ID | Summary |
|---|---|---|
| 1 | `20261130092340_InitialCreate` | Initial `trams` schema and base tables/seeds |
| 2 | `20261130105002_VehicleMasterStatus` | Added `VehicleMasterStatus` enum column on vehicle master tables |
| 3 | `20261130115150_AddSoftDeleteAndSystemRole` | Added `is_delete`, `IsSystemRole`, and `IsSystemUser` guards |
| 4 | `20261203084504_RenameUserProfileImageColumn` | Aligned `tb_trams_user` profile image schema |
| 5 | `20261208100000_ChangeImplementationMasterCategoryToVehicleType` | Switched `ImplementationMaster` scope from category to `vehicle_type_id` |
| 6 | `20261208110000_SeedGlobalRolesAndConsolidateOwnerRole` | Seeded shared global roles (`TenantId = 0`: `Developer`, `Owner`, `Client/Customer`, `Driver`) |
| 7 | `20261209120000_MakeRateCardVehicleIdNullable` | Enabled Rate Cards without a mandatory vehicle ID |
| 8 | `20261211093418_AddMenuIdToAccessPermissionMapping` | Added granular `menu_id` mapping on `tb_trams_access_permission_mapping` |
| 9 | `20261211105938_UpdateAccountNoRateCardAndJobSchema` | Updated AccountNumber, RateCard, and Job schema constraints |
| 10 | `20261211123504_AddMenuHierarchyAndSeedMenus` | Added self-referencing menu hierarchy & seeded 36 menus + default Owner permissions |
| 11 | `20261214131059_AddPerformanceIndexes` | Added composite filtered PostgreSQL indexes on hot tenant/date/status paths |
| 12 | `20261215053008_UpgradeToV2MultiUnitJobsAndPayroll` | Added 4 v2 tables (`rate_card_item`, `job_vehicle_log`, `job_billing_item`, `job_crew_assignment`), updated 6 tables |
| 13 | `20261215111030_RemoveCrewOverrideSnapshotColumns` | Normalized crew assignment override columns in favor of live `SalaryConfig` linkage |
| 14 | `20261216120948_BackfillAndDropLegacyJobDriverId` | Backfilled legacy `tb_trams_job.driver_id` into `tb_trams_job_crew_assignment` and dropped `driver_id` |
| 15 | `20261218111529_AddImplementAssetIdToExpense` | Added nullable `implement_asset_id` FK & index on `tb_trams_expense` |
| 16 | `20261219045307_AddImplementMasterIdToRateCard` | Added nullable `implement_master_id` FK & index on `tb_trams_rate_card` |
| 17 | `20261219102327_RestrictSystemLogMenusToDeveloper` | Restricted system log menu visibility to active system `Developer` accounts |
| 18 | `20261221072726_AddImplementAssetIdToVehicleMaintenanceRecord` | Made `vehicle_id` nullable and added `implement_asset_id` FK on `tb_trams_vehicle_maintenance_record` |
| 19 | `20261221100000_AddCloudinaryImageUrlColumns` | Switched `User.profile_image` to `profile_image_url`; added Cloudinary URL columns on Tenant, Driver, Vehicle, Expense & Maintenance |
| 20 | `20261221103716_ReplaceCrewRoleTypeWithRoleTable` | Seeded global crew roles 5–8 (`Operator`, `Helper`, `Conductor`, `Loader/Unloader`) and migrated `SalaryConfig`/`JobCrewAssignment` from `CrewRoleType` enum to `role_id` FK |

---

## 7. Feature Plans & Future Roadmap

The following roadmap organizes planned enhancements based on current system scaffolding and operational fleet ERP priorities. *(Items below are **planned/recommended enhancements** and are not yet implemented unless noted otherwise.)*

### Phase 1 — Production Hardening, Automated Testing & Data Parity (Short-Term)
1. **Automated Test Suites (`TRAMSAPI.Tests` + `TRAMSUI` E2E/Unit Tests):**
   - Backend xUnit tests covering `SalaryRuleResolver`, `MonthlyProration`, `JobService` multi-vehicle calculations, tenant isolation (`403` enforcement), and OTP/Auth flows.
   - Frontend Vitest + Playwright smoke tests covering login, `JobFormModal`, `RateCardFormModal`, `FinancialsPage`, and RBAC route guards.
2. **Production Secrets & Security Hardening:**
   - Remove real secrets from `TRAMSAPI.Web/appsettings.json` (leave placeholders), populate local credentials with `dotnet user-secrets` (using `<UserSecretsId>` in `TRAMSAPI.Web.csproj`), inject production keys via host environment variables, add `EncryptionSettings:AccountKey` and `JwtSettings:ResetTokenSecret` explicitly, restrict `Cors:AllowedOrigins` to explicit production origins, and rotate exposed keys and the seeded `Admin` password.
3. **AI/OCR Document Extraction & Conversational ERP Assistant (`AIDOCUMENT.md`):**
   - Integrate OCR extraction for expense bills, odometer readings, and driving licenses into shared class libraries cleanly paired with the TRAMS AI query/command layer.

### Phase 2 — Customer Portal, Invoicing & Multi-Channel Alerts (Medium-Term)
5. **Dedicated Client / Customer Self-Service Portal (`/client`):**
   - Activate the already-seeded `Client/Customer` global role (`RoleId = 3`) with a dedicated `ClientLayout` allowing clients to view assigned jobs (`JOB-XXXX`), work logs, waiting charges, payment receipts, and outstanding balances.
6. **PDF Invoice, Trip Sheet & Payslip Generation + Native Excel Export:**
   - Generate printable/downloadable GST-ready client invoices per `Job` (`JOB-XXXX`), monthly crew payroll slips from `MonthlyPayrollSummaryDto`, and multi-sheet `.xlsx` exports (extending the UTF-8 BOM CSV exports already implemented in `exportCsv.ts`).
7. **SMS / WhatsApp OTP & Operational Notifications:**
   - Implement an SMS/WhatsApp provider behind `IOtpNotificationService` to fulfill `Purpose.VERIFY_PHONE = 3`, plus automated dispatch alerts to drivers and invoice/payment reminders to customers.
8. **Asset Availability Locking & Auto-Status Transitions:**
   - Prevent overlapping job scheduling conflicts on `Vehicle` and `ImplementAsset` across date/time windows and automatically transition asset `Status` between `Available` and `Assigned`.

### Phase 3 — Compliance Reminders, Fuel/GPS Telematics & Mobile Field UX (Long-Term)
9. **Proactive Compliance & Maintenance Alerts:**
   - Background scheduled checks (`HostedService`) alerting managers of upcoming `license_expiry_date`, vehicle insurance/permit renewals, and `next_service_reading` thresholds (`VehicleMaintenanceRecord`).
10. **Fuel Efficiency & Telemetry Analytics:**
    - Track fuel fill quantity/liters alongside odometer readings to compute KM/L or L/Hr efficiency and detect fuel anomalies per vehicle/operator.
11. **Driver Mobile / Offline PWA Mode:**
    - Enhance `/driver` with mobile trip start/stop timestamps, photo proof of work/delivery, offline-queued updates, and digital customer sign-off.

---

## 8. Build, Database, Runbook & Secrets Security Commands

### 8.1 Backend (`TRAMSAPI`)
```powershell
# Build Release configuration
dotnet build "D:\workspace\NavShift\TRAMSAPI\TRAMSAPI.sln" -c Release

# Run Web API (http://localhost:5292 | https://localhost:7088 | /swagger | /api/health)
dotnet run --project "D:\workspace\NavShift\TRAMSAPI\TRAMSAPI.Web\TRAMSAPI.Web.csproj"

# Create a new EF Core migration (run from D:\workspace\NavShift\TRAMSAPI)
dotnet ef migrations add <MigrationName> --project TRAMSAPI.Infrastructure --startup-project TRAMSAPI.Web --output-dir Persistence/Migrations

# Apply pending migrations to PostgreSQL
dotnet ef database update --project TRAMSAPI.Infrastructure --startup-project TRAMSAPI.Web
```

### 8.2 Frontend (`TRAMSUI`)
```powershell
# Install dependencies (run from D:\workspace\NavShift\TRAMSUI)
npm install

# Run Vite dev server (default port 3000 with /api proxy to VITE_API_ORIGIN)
npm run dev

# Type-check & build production bundle
npm run build
```

### 8.3 Securing `appsettings.json` & Secrets (Local + Production)
Never store live database passwords, JWT signing keys, SMTP passwords, or Cloudinary API secrets inside `appsettings.json` when committing to Git:

1. **Sanitize Committed `appsettings.json`:** Replace secret values with empty strings (`""`) or safe placeholders and add dedicated `JwtSettings:ResetTokenSecret` + `EncryptionSettings:AccountKey` keys so fallback literals are never relied on in production. Add `appsettings.*.json` (except a template) to `.gitignore` if using file-based overrides.
2. **Local Development (`dotnet user-secrets`):** `TRAMSAPI.Web.csproj` already defines `<UserSecretsId>`, storing secrets outside the repository in the OS user profile:
   ```powershell
   cd D:\workspace\NavShift\TRAMSAPI\TRAMSAPI.Web
   dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<neon-postgres-connection-string>"
   dotnet user-secrets set "JwtSettings:Secret" "<min-32-char-random-secret>"
   dotnet user-secrets set "JwtSettings:ResetTokenSecret" "<separate-32-char-random-secret>"
   dotnet user-secrets set "EncryptionSettings:AccountKey" "<separate-32-char-aes-key>"
   dotnet user-secrets set "SmtpSettings:SenderEmail" "<smtp-email>"
   dotnet user-secrets set "SmtpSettings:SenderPassword" "<smtp-app-password>"
   dotnet user-secrets set "CloudinarySettings:CloudName" "<cloud-name>"
   dotnet user-secrets set "CloudinarySettings:ApiKey" "<api-key>"
   dotnet user-secrets set "CloudinarySettings:ApiSecret" "<api-secret>"
   ```
3. **Staging / Production Environment Variables (`__` Hierarchy Separator):** Configure secrets in your host environment (Docker, Render, Azure App Service, IIS, systemd) using double underscores (`__`):
   - `ConnectionStrings__DefaultConnection`
   - `JwtSettings__Secret` and `JwtSettings__ResetTokenSecret`
   - `EncryptionSettings__AccountKey`
   - `SmtpSettings__SenderEmail` and `SmtpSettings__SenderPassword`
   - `CloudinarySettings__CloudName`, `CloudinarySettings__ApiKey`, and `CloudinarySettings__ApiSecret`
4. **Rotate Previously Committed Credentials:** Because real values previously lived in `appsettings.json`, rotate the Neon DB password, Gmail App Password, Cloudinary API Secret, and JWT/AES secrets after moving them out of the repo (re-encrypt existing `AccountNumber` rows before changing `EncryptionSettings:AccountKey`).

---

## 9. Product & Engineering Glossary (A–Z)

| Letter | Term | Description in TRAMS |
|---|---|---|
| **A** | **AES-GCM & Audit Trail (`DataAudit`)** | `AccountNumberProtector` encrypts bank account numbers (`enc:v1:...`), while `ApplicationDbContext` captures row-level JSON change diffs into `tb_trams_data_audit` (strictly for active system `Developer` accounts). |
| **B** | **BackgroundWriteService & BCrypt** | `Channel<T>` hosted worker batching async `DataAudit` and `UserLoginHistory` writes; `BCrypt.Net-Next` hashes passwords and 6-digit OTPs. |
| **C** | **ChargeType & Clean Architecture** | 6 billing line categories (`Base_Vehicle_Charge` .. `Bata_Toll_Other`) + 4-project backend split (`Domain`, `Application`, `Infrastructure`, `Web`). |
| **D** | **Draft Auto-Save (`useCreateDraft`) & Driver Portal** | Live `localStorage` draft persistence across Create modals (`DraftNoticeBanner`) + dedicated `/driver` portal (`DriverLayout`). |
| **E** | **Error Telemetry (`ErrorLog`)** | Dual backend (`GlobalExceptionMiddleware`) and UI (`errorLogger.service.ts` + `localStorage` queue) error capture stored in `tb_trams_error_log`. |
| **F** | **Financials & Amount Tally** | Encrypted bank accounts, rule-based `SalaryConfig`s, and `AmountTally` payouts linked directly to `JobCrewAssignment` (`IsSettled`). |
| **G** | **Global Master (`TenantId = 0`)** | System-wide shared masters (vehicle taxonomy, implementation masters, maintenance/expense categories) curated by `Developer` and readable across tenants. |
| **H** | **Health & Warmup (`DatabaseWarmupService`)** | `/api/health` diagnostics + startup background warmup of EF Core model, pooled PostgreSQL connections, and menu/table caches. |
| **I** | **IFSC Lookup & Implements (`IMP-XXXX`)** | Live Razorpay IFSC bank auto-fill (`/api/accounts/ifsc/{ifsc}` with 24h cache) + `ImplementationMaster` and `ImplementAsset` (`IMP-0001`, ...) compatible by `VehicleTypeId`. |
| **J** | **Job Order (`JOB-XXXX`) & Vehicle Logs** | Multi-vehicle, multi-day `Job` header (`JOB-0001`, ...) containing `JobVehicleLog`, `JobBillingItem`, and `JobCrewAssignment` records. |
| **K** | **KPI Dashboard** | Executive view displaying fleet/driver counts, revenue, collection %, pending receivables, operating balance, and `ExpenseDonutChart`. |
| **L** | **Login History & `LoginLimiter`** | `LOGIN`, `LOGOUT`, and `FAILED_LOGIN` telemetry paired with a `5 req/min/IP` brute-force rate limiter. |
| **M** | **Monthly Proration & Multilingual UX** | `/api/salary-configs/monthly-proration` deducts `Daily_Wage` override days from `Monthly_Fixed` pay; `en`/`ta`/`hi` static + dynamic GTX translation. |
| **N** | **Neon PostgreSQL (`trams` schema)** | Cloud-hosted PostgreSQL database housing all 36 `tb_trams_*` tables and `tb_trams_ef_migrations_history`. |
| **O** | **OTP Onboarding & Password Recovery** | 6-digit email OTP verification for tenant activation and HMAC-SHA256 `ResetToken` password reset. |
| **P** | **Paged Results & Permission Matrix** | Standardized `PagedResultDto<T>` pagination and interactive `Menu × Action` RBAC synchronization (`POST /api/access-permissions/sync`). |
| **Q** | **Query Tenant Scoping** | Global EF soft-delete query filters plus controller-level JWT `tenant_id` isolation (`403` on cross-tenant access by non-Developers). |
| **R** | **Rate Cards v2 (`RateCardItem`)** | Multi-unit rate cards supporting `Hours`, `Kilometers`, `Days`, `Feet`, `Bag`, `Acre`, `Ton`, `Trip`, `Load`, and `Fixed` rates. |
| **S** | **SalaryRuleResolver (5-Tier)** | Deterministic payroll rule resolution (`TemporaryOverride` > `ExactVehicle` > `PersonVehicleType` > `PersonDefault` > `FleetDefault`). |
| **T** | **Themes (8 Palettes) & Tenant Switcher** | 5 Light + 3 Dark CSS-variable themes + header `X-Tenant-Id` switcher for active system `Developer` accounts. |
| **U** | **Unsettled Crew & UtcNow Auditing** | `/api/amount-tallies/unsettled-crew` surface pending crew wages for one-click payroll settlement; UTC timestamps everywhere. |
| **V** | **Vehicle Setup (`/jobs/vehicle-setup`) & Voice Input** | Pre-fills compatible implements, last `EndReading`, and matched rate cards; Web Speech API voice input in `en-IN`, `ta-IN`, and `hi-IN`. |
| **W** | **Waiting Charges (`AdditionalJob`)** | Tracks waiting time linked to `Job` / `JobVehicleLog` and automatically recalculates `Job.AdditionalAmount` and `Job.TotalAmount`. |
| **X** | **`X-Tenant-Id` Header** | Request header sent by active system `Developer` sessions to inspect `0` (All Tenants) or any specific tenant workspace. |
| **Y** | **Years of Experience & Compliance** | Driver compliance fields (`license_no`, `license_expiry_date`, `experience_years`, `specialization`) in `tb_trams_driver_operator_detail`. |
| **Z** | **Zustand Stores** | Lightweight reactive stores (`authStore`, `cacheStore`, `preferencesStore`, `toastStore`) coordinating session, lookup caching, theme/language, and toasts. |

---

## 10. Weekly & Sprint Development Logs

### Sprint 2 (`19/12/2026 – 23/12/2026`): Cloudinary Media, Schema Normalization, Event Bus & Latency Optimization
1. **Relational Normalization (`Migrations #16–#20`):** Added `implement_master_id` on `RateCard`, nullable `vehicle_id` + `implement_asset_id` on `VehicleMaintenanceRecord`, Cloudinary URL columns across `TenantMaster`, `User`, `DriverOperatorDetail`, `Vehicle`, `Expense`, and `VehicleMaintenanceRecord`, and migrated `SalaryConfig` & `JobCrewAssignment` from the retired `CrewRoleType` enum to normalized `role_id` foreign keys on `tb_trams_role` (global crew roles 5–8).
2. **Cloudinary Integration & Parallel Uploads (`2026-12-21 – 23`):** Added `UploadsController` (`api/uploads`), `CloudinaryService` (10-min signed URLs on private compliance folders), `OpenedUploadScope`, multipart/JSON dual endpoints on media controllers, and parallel `MediaUploadHelper.ResolveCreateUrlsBatchAsync` / `ResolveUpdateUrlsBatchAsync` (`Task.WhenAll`).
3. **End-to-End Caching & Event Bus (`ITramsEventBus`):** Restored/completed versioned `IMemoryCache` across Auth, Identity, AccessControl, VehicleMaster, Implements, Maintenance, Expenses, Financials, Operations (`RateCardService`, `JobService`, `AdditionalJobService`, `JobPaymentService`), Reports, Menus (`GetAllMenusAsync` + `GetMenuByIdAsync`), and SystemLogs (`20s`–`5m` TTLs, `4m` `SignedReadTtl` for Cloudinary URLs), and promoted `BackgroundWriteService` into `ITramsEventBus` handling async audits/login/error writes, non-blocking Cloudinary cleanup, and coalesced per-tenant dashboard cache warming.
4. **`NpgsqlBatch`, CTE Sequencing & N+1 Elimination:** Rewrote `FinancialRepository.GetFinancialReportAsync` (3-command batch) and `OperationsRepository.LoadVehicleLogDtosByJobIdsAsync` (4-command batch) to eliminate EF Core `MultipleCollectionIncludeWarning (20504)`; replaced full-table code scans in `ApplicationDbContext` with single-query `pg_advisory_xact_lock` CTEs; batched job conflict/compatibility/rate-card checks; raised pool settings (`5–60`) and enabled periodic `180s` `SELECT 1` keep-alive pings.
5. **Verified Live Endpoint Benchmark (`2026-12-23`):** Built with `0` warnings / `0` errors and verified all `28` read endpoints + `/api/health` + `POST /api/auth/login` returning `HTTP 200` with `1ms–8ms` warm repeat latencies and zero EF Core warnings in server logs.

### Sprint 1 (`12/12/2026 – 18/12/2026`): v2 Multi-Unit Jobs, Payroll & Workspace UI

5-point summary of completed engineering work during the **12/12/2026 – 18/12/2026** sprint:

1. **Performance Indexing, Caching & Async Audit Pipeline (Dec 14–15):**
   Added PostgreSQL composite filtered indexes (`20261214131059_AddPerformanceIndexes`), `BackgroundWriteService` (`Channel<T>` async audit & login-history writer), `DatabaseWarmupService` startup cache warmup, `VersionedCacheHelper`, `PagedQueryHelper`, and `ActiveAccountValidationMiddleware` status caching.
2. **v2 Multi-Unit Jobs, Multi-Crew & Rule-Based Payroll Schema Upgrade (Dec 15):**
   Migrated the schema to **36 tables** and **14 enums** (`20261215053008_UpgradeToV2MultiUnitJobsAndPayroll` and `20261215111030_RemoveCrewOverrideSnapshotColumns`), synced `tablestructure.txt`, and implemented the 5-tier `SalaryRuleResolver`, `/api/salary-configs/monthly-proration`, and `/api/amount-tallies/unsettled-crew` settlement APIs.
3. **IFSC Bank Lookup, Operations Refinements & Legacy `driver_id` Migration (Dec 14 & Dec 18):**
   Added live Razorpay IFSC lookup (`GET /api/accounts/ifsc/{ifsc}` with 24h cache), duplicate crew-settlement conflict guard in `AmountTallyService`, `GET /api/implement-assets/next-code`, customer-scoped `GET /api/jobs/vehicle-setup`, and migration `20261216120948_BackfillAndDropLegacyJobDriverId` (backfilling legacy job drivers into `tb_trams_job_crew_assignment` and dropping `driver_id`).
4. **TRAMSUI Workspace Redesign, Quick-Create Modals & CSV Export (Dec 18):**
   Standardized headers, filter toolbars, and workspace layouts (`FilterToolbarCard`, `ModuleHeaderBar`, `WorkspaceFrame`, `DetailProfileLayout`, `QuickCreateVehicleTypeModal`) and added UTF-8 BOM CSV export (`exportRowsToCsv` in `exportCsv.ts`) across Reports, Jobs, Expenses, Audit Logs, and `CrudPanel`.
5. **A-to-Z Architecture, System Design & Table Documentation Sync (Dec 16–18):**
   Updated `TRAMS_A_to_Z_Project_Document.md` with complete API/UI/project workflows, system design architecture, current completed inventory, full 36-table/14-enum structure, 14-migration history, 3-phase feature roadmap, and this weekly development log.
