# TRAMS — AI, OCR Image-to-Field Auto-Fill & Multi-LLM Assistant Architecture (`AIDOCUMENT`)

**Document Version:** 1.0  
**Last Updated:** 2026-12-21  
**Target System:** **TRAMS** (*Transport & Machinery Asset Management System*)  
**Codebase Scope:** `TRAMSAPI` (`.NET 10.0` Clean Architecture Web API) + `TRAMSUI` (`React 18 + TypeScript + Vite` SPA) + PostgreSQL (`trams` schema — 36 domain tables `tb_trams_*`, 14 integer enums, 18 EF Core migrations)

---

## Table of Contents
1. [Executive Summary & Core AI Objectives](#1-executive-summary--core-ai-objectives)
2. [End-to-End AI System Architecture (SPA + .NET API + Multi-LLM Gateway)](#2-end-to-end-ai-system-architecture-spa--net-api--multi-llm-gateway)
3. [Part 1 — Image-to-Input-Field Auto-Fill (OCR + Vision AI Integration)](#3-part-1--image-to-input-field-auto-fill-ocr--vision-ai-integration)
   - [3.1 Which OCR / AI Model Strategy to Use (Pure OCR vs. Vision LLM vs. Hybrid)](#31-which-ocr--ai-model-strategy-to-use-pure-ocr-vs-vision-llm-vs-hybrid)
   - [3.2 Use Case 1: Expense Bill / Fuel Receipt / Service Invoice -> `ExpensesPage`](#32-use-case-1-expense-bill--fuel-receipt--service-invoice---expensespage)
   - [3.3 Use Case 2: Odometer / Hour Meter Reading -> `JobFormModal`, `MaintenancePage` & `VehiclesPage`](#33-use-case-2-odometer--hour-meter-reading---jobformmodal-maintenancepage--vehiclespage)
   - [3.4 Use Case 3: Driver Licence ID (+ Vehicle RC Plate) -> `DriversPage` & `VehiclesPage`](#34-use-case-3-driver-licence-id--vehicle-rc-plate---driverspage--vehiclespage)
   - [3.5 TRAMSUI Image Upload, Compression & Field-Fill UX](#35-tramsui-image-upload-compression--field-fill-ux)
4. [Part 2 — Multi-Provider AI Integration (ChatGPT, Claude, DeepSeek, Gemini, Ollama)](#4-part-2--multi-provider-ai-integration-chatgpt-claude-deepseek-gemini-ollama)
   - [4.1 Provider Capability & Protocol Comparison](#41-provider-capability--protocol-comparison)
   - [4.2 Unified Provider Adapter Pattern (`IAiProviderAdapter` & `IAiModelGateway`)](#42-unified-provider-adapter-pattern-iaiprovideradapter--iaimodelgateway)
5. [Part 3 — Linking TRAMS Tables + Prompts ("Check / Get Data" & "Add / Update Data")](#5-part-3--linking-trams-tables--prompts-check--get-data--add--update-data)
   - [5.1 Security Rule: Why AI Never Runs Raw SQL Writes](#51-security-rule-why-ai-never-runs-raw-sql-writes)
   - [5.2 How Tables, Enums & Prompts Connect (`Schema Grounding Catalog`)](#52-how-tables-enums--prompts-connect-schema-grounding-catalog)
   - [5.3 Read Flow ("Check / Get Data"): Report Tools + Guarded Read-Only SQL](#53-read-flow-check--get-data-report-tools--guarded-read-only-sql)
   - [5.4 Write Flow ("Add / Update Data"): Tool Calling + User Confirmation Card](#54-write-flow-add--update-data-tool-calling--user-confirmation-card)
6. [TRAMSAPI & TRAMSUI Implementation Blueprint](#6-tramsapi--tramsui-implementation-blueprint)
   - [6.1 Proposed Database Additions (`tb_trams_ai_*` + Catalog & RBAC Seeds)](#61-proposed-database-additions-tb_trams_ai_-catalog--rbac-seeds)
   - [6.2 Proposed `TRAMSAPI` Files & API Endpoints (`/api/ai/*`)](#62-proposed-tramsapi-files--api-endpoints-apiai)
   - [6.3 Proposed `TRAMSUI` Components, Services & Existing Page Hook Points](#63-proposed-tramsui-components-services--existing-page-hook-points)
7. [API Payloads & Ready-to-Use Prompt Templates](#7-api-payloads--ready-to-use-prompt-templates)
   - [7.1 `POST /api/ai/ocr/extract` Contract](#71-post-apiaiocextract-contract)
   - [7.2 System Prompts & OCR JSON Prompts](#72-system-prompts--ocr-json-prompts)
   - [7.3 Tool Definitions for Write Actions (`ChatGPT` / `Claude` / `DeepSeek` / `Gemini`)](#73-tool-definitions-for-write-actions-chatgpt--claude--deepseek--gemini)
8. [Voice-to-Text (`en` / `ta` / `hi`), Privacy, Cost & Verification Checklist](#8-voice-to-text-en--ta--hi-privacy-cost--verification-checklist)
9. [Phased Rollout Plan](#9-phased-rollout-plan)

---

## 1. Executive Summary & Core AI Objectives

This specification defines how to upgrade **TRAMS** (`TRAMSAPI` + `TRAMSUI`) from manual form entry and static filtering into an **AI-assisted Fleet & Machinery ERP** while preserving 100% of existing multi-tenant security, RBAC permissions, sequential code generation (`JOB-XXXX`, `IMP-XXXX`, `TNT-XXXX`), AES-GCM encryption, and `DataAudit` diff logging.

The architecture solves **two major requirements**:

1. **Image-to-Input-Field Auto-Fill (OCR + Vision AI):**
   - Upload or snap a photo directly inside existing TRAMS modals and auto-populate structured inputs:
     - **Expense Bills / Fuel Slips / Garage Invoices** -> `ExpensesPage.tsx` (`tb_trams_expense`)
     - **Odometer / Hour Meter Readings** -> `JobFormModal.tsx` (`tb_trams_job_vehicle_log`), `MaintenancePage.tsx` (`tb_trams_vehicle_maintenance_record`), and `VehiclesPage.tsx` (`tb_trams_vehicle`)
     - **Driver Licence IDs (& Vehicle RC Plates)** -> `DriversPage.tsx` (`tb_trams_driver_operator_detail` + `tb_trams_user`) and `VehiclesPage.tsx` (`tb_trams_vehicle`)
2. **Multi-Model AI Assistant Linked to TRAMS Tables & Prompts (SPA <-> API <-> DB):**
   - Connect **ChatGPT (OpenAI)**, **Claude (Anthropic)**, **DeepSeek**, **Gemini (Google)**, or local **Ollama** through a single backend **AI Gateway** in `TRAMSAPI`.
   - Ground the AI model with TRAMS's **36-table PostgreSQL schema**, **14 integer enums**, **lookup endpoints**, and **typed action tools** so users can type or speak (via existing `useVoiceInput.ts` in English, Tamil, or Hindi) to:
     - **Check / Get Data** (e.g., overdue licenses, unsettled crew wages, diesel expenses by vehicle, revenue reports).
     - **Add / Update Data** (e.g., create an expense from a prompt or bill image, log a meter reading, update driver profile) via a mandatory **Review & Confirm Card** in `TRAMSUI`.

---

## 2. End-to-End AI System Architecture (SPA + .NET API + Multi-LLM Gateway)

### Architecture Rule #1: API Keys & AI Orchestration Stay in `TRAMSAPI`
Because `TRAMSUI` is a browser Single Page Application (`Vite` + `React`), placing OpenAI, Gemini, Claude, or DeepSeek API keys inside `VITE_*` variables would expose paid keys to anyone inspecting network traffic or bundled JS. All AI requests flow through `TRAMSUI` -> `TRAMSAPI` -> External LLM Provider -> `TRAMSAPI` Validation/Services -> PostgreSQL.

```mermaid
flowchart TB
    subgraph UI["TRAMSUI SPA (React 18 + Vite + TypeScript)"]
        FORM["Existing Modals\n(ExpensesPage, JobFormModal, DriversPage, MaintenancePage, VehiclesPage)"]
        OCR_BTN["OcrScanButton + OcrScanModal\n(Camera/Upload + Compression + Confidence Review)"]
        CHAT["AiAssistantDrawer / Command Bar\n(Voice Mic via useVoiceInput + Provider Picker + Confirm Card)"]
        AI_SVC["src/services/ai.service.ts\n(Axios JWT + X-Tenant-Id + Accept-Language)"]
    end

    subgraph API["TRAMSAPI (.NET 10.0 Web API)"]
        CTRL["AiController (/api/ai/*)\nApiControllerBase + RBAC + RateLimiter"]
        OCR_ORCH["OcrExtractionService\n(Prompt Builder + Fuzzy Lookup Matcher + Validator)"]
        CHAT_ORCH["AiAssistantService\n(Schema Catalog + Tool Router + Confirm Execution)"]
        SQL_GUARD["ReadOnlySqlGuard\n(SELECT-only AST Check + Mandatory tenant_id & is_delete Filter)"]
        GW["AiModelGateway (IAiProviderAdapter Registry)"]
    end

    subgraph PROVIDERS["Pluggable AI Models (Configured in Server / Tenant Config)"]
        GEM["Google Gemini (Vision + Tools + JSON Schema)"]
        OAI["OpenAI ChatGPT (GPT-4o / GPT-4.1 Vision + Tools)"]
        CLD["Anthropic Claude (Claude Sonnet Vision + Tool Use)"]
        DSK["DeepSeek (DeepSeek-V3 / Reasoner Tools & SQL)"]
        OLL["Ollama / Local VLM (Qwen2.5-VL / Llama - Air-gapped Option)"]
    end

    subgraph TRAMS_CORE["Existing TRAMS Application & Persistence"]
        APP_SVC["Existing Application Services\n(ExpenseService, JobService, DriverService, VehicleService, MaintenanceService, ReportService)"]
        DB[("PostgreSQL (trams schema)\n36 tb_trams_* Tables + DataAudit + ErrorLog")]
    end

    FORM --> OCR_BTN --> AI_SVC
    CHAT --> AI_SVC
    AI_SVC -->|"HTTPS + Bearer JWT + X-Tenant-Id"| CTRL
    CTRL --> OCR_ORCH
    CTRL --> CHAT_ORCH
    OCR_ORCH --> GW
    CHAT_ORCH --> GW
    GW --> GEM & OAI & CLD & DSK & OLL
    OCR_ORCH -->|"Fuzzy Match Vehicles / Categories / Drivers"| APP_SVC
    CHAT_ORCH -->|"Verified Writes & Reports (After User Confirm)"| APP_SVC
    CHAT_ORCH -->|"Ad-Hoc Read Queries Only"| SQL_GUARD -->|"Read-Only Role + LIMIT 100"| DB
    APP_SVC -->|"EF Core + Soft Delete + DataAudit"| DB
```

---

## 3. Part 1 — Image-to-Input-Field Auto-Fill (OCR + Vision AI Integration)

### 3.1 Which OCR / AI Model Strategy to Use (Pure OCR vs. Vision LLM vs. Hybrid)

In fleet and machinery operations, images are rarely clean office scans: petrol bunk bills are faded thermal strips, hour meters have glass glare and oil smudges, and Indian driving licences vary by state RTO layout.

| Approach | How It Works | Accuracy on Indian Fleet Docs | Field Mapping Effort | Recommendation for TRAMS |
|---|---|---|---|---|
| **1. Pure Local OCR** (`Tesseract.js` / `PaddleOCR`) | Extracts raw plain text lines from pixels | Low–Medium on thermal slips, curved meter digits & glare | High — brittle Regex breaks when vendor changes layout | Use only for **offline pre-check** or quick fallback text extraction |
| **2. Cloud Document OCR + LLM** (`Google Cloud Vision` / `Azure Document AI` -> LLM JSON) | Step 1 extracts OCR text + bounding boxes; Step 2 LLM maps text into JSON | High on multi-page printed invoices/PDFs | Low | Best if scanning large **PDF tax invoices** or archival batches |
| **3. Direct Multimodal Vision AI** (`Gemini 2.5 Flash`, `GPT-4o` / `GPT-4.1-mini`, `Claude Sonnet`, `Qwen2.5-VL`) | Sends compressed image + TRAMS JSON schema prompt directly to a Vision LLM; gets typed JSON + confidence score back | **Very High** — understands receipt layout, distinguishes Odometer vs. Trip Meter, reads regional Tamil/Hindi/English bills & RTO DL cards | **Lowest** — outputs exact TRAMS DTO field names directly | **Primary Recommended Architecture for TRAMS** |

> **Recommended Provider Split for OCR:**
> - **Default Vision OCR Model:** `Gemini 2.5 Flash` or `GPT-4o-mini` / `GPT-4o` (fast, low cost per image, strong structured JSON output).
> - **Important Note on DeepSeek:** Standard `deepseek-chat` / `deepseek-reasoner` APIs are **text-first models** (no general receipt/meter image input in the main chat API). If DeepSeek is selected as the main chat model, the `AiModelGateway` automatically routes `ocr_extraction` tasks to the tenant's configured **Vision-capable adapter** (Gemini / OpenAI / Claude / Qwen-VL) or converts image -> raw OCR text first before sending to DeepSeek.

---

### 3.2 Use Case 1: Expense Bill / Fuel Receipt / Service Invoice -> `ExpensesPage`

**Target Frontend File:** `TRAMSUI/src/features/expenses/ExpensesPage.tsx` (`ExpenseFormState`)  
**Target API & Entity:** `POST /api/expenses` (`CreateExpenseRequestDto` -> `TRAMSAPI.Domain.Entities.Expense` -> `trams.tb_trams_expense`)

#### Exact Image-to-Field Mapping
| Extracted Bill / Receipt Data | `ExpensesPage` Form Key (`ExpenseFormState`) | API DTO / DB Column (`tb_trams_expense`) | Transformation & Smart TRAMS Lookup Rule |
|---|---|---|---|
| Bill summary (e.g. `"Diesel 52.4L - HP Pump"`) | `title` | `Title` (`title`, `VARCHAR(150)`) | Auto-compose concise title (`Fuel / Repair / Toll + quantity/item`) if receipt lacks one |
| Detected category keyword (`Fuel`, `Toll`, `Spare Parts`, `Lubricant`) | `expenseCategoryId` | `ExpenseCategoryId` (`expense_category_id`) | Fuzzy match against cached tenant/global `ExpenseCategory` list; show unmatched suggestion banner |
| Invoice/bill date (`19/12/2026` or `19-Dec-26`) | `expenseDate` | `ExpenseDate` (`expense_date`, `DATE`) | Normalize into `YYYY-MM-DD` for UI `DatePicker`, converted via `toApiDateOnly` (`dd-MM-yyyy`) on submit |
| Grand Total (`₹4,850.00`) | `amount` | `Amount` (`amount`, `NUMERIC(18,2)`) | Extract final payable total (not subtotal before GST unless specified); store `2` decimal places |
| Paid via (`UPI`, `Cash`, `Card`, `Bank Transfer`, `Credit`) | `paymentMode` | `PaymentMode` (`payment_mode`, `VARCHAR(50)`) | Normalize into `PAYMENT_MODE_OPTIONS` (`Cash`, `UPI`, `Bank Transfer`, `Card`, `Credit`) |
| Vehicle Reg No printed on bill (e.g. `TN01AB1234`) or Implement Code (`IMP-0004`) | `linkToAsset`, `assetType`, `vehicleId` / `implementAssetId` | `IsForVehicle`, `VehicleId`, `ImplementAssetId` | Normalize via uppercase strip (`TN01AB1234`) and match active `Vehicle.VehicleNumber` or `ImplementAsset.ImplementCode` |
| Service bill linked to maintenance | `vehicleMaintenanceRecordId` | `VehicleMaintenanceRecordId` | Optional match suggestion if `vehicleId` matched and maintenance records exist on/near `expenseDate` |
| Pump / Shop / Garage Name | `vendorName` | `VendorName` (`vendor_name`, `VARCHAR(150)`) | Trim to 150 chars |
| Receipt / Invoice / GST Bill No | `billNumber` | `BillNumber` (`bill_number`, `VARCHAR(100)`) | Format via `formatUpperCodeInput(..., false)` |
| Line items, fuel liters, rate/liter, GSTIN, odometer printed on slip | `description` | `Description` (`description`, `VARCHAR(500)`) | Summarize line items (e.g. `52.40L Diesel @ 92.55/L | GSTIN: ...`) within 500 chars |

---

### 3.3 Use Case 2: Odometer / Hour Meter Reading -> `JobFormModal`, `MaintenancePage` & `VehiclesPage`

**Why Vision AI shines here:** Machine clusters show multiple numbers simultaneously — Total Odometer (`124850 km`), Trip A (`245.6`), Engine RPM (`1800`), Digital Clock (`10:42`), or JCB/Tractor **Engine Hour Meter** (`3421.5 hrs`). Pure OCR returns `"124850 245.6 10:42"` with no idea which is which. A Vision AI prompt inspects gauge labels (`ODO`, `HRS`, clock icon, decimal place in red tenth-digit wheel) and isolates the true meter reading.

#### Exact Image-to-Field Mapping Across 3 TRAMS Forms

| TRAMS Screen | Target Form Field(s) | API DTO / Table (`tb_trams_*`) | Specific Behavior & Validation Guardrails |
|---|---|---|---|
| **1. Dispatch Jobs** (`TRAMSUI/src/features/jobs/JobFormModal.tsx`) | `vehicleLogs[i].startReading` or `vehicleLogs[i].endReading` | `UpsertJobVehicleLogRequest.StartReading` / `EndReading` -> `tb_trams_job_vehicle_log` | Call existing `handleReadingChange(logIdx, field, numericValue)` so `JobBillingItem.quantity` auto-calculates `(EndReading - StartReading)` respecting `MinUnits`! Validate `newReading >= lastEndReading` (from `GET /api/jobs/vehicle-setup`). |
| **2. Maintenance** (`TRAMSUI/src/features/maintenance/MaintenancePage.tsx`) | `serviceReading` (and optional `nextServiceReading`) | `CreateVehicleMaintenanceRecordRequest.ServiceReading` -> `tb_trams_vehicle_maintenance_record` | Fill `serviceReading` from current meter photo; optionally suggest `nextServiceReading` if sticker/tag photo includes `"Next Service Due at XXXXX km/hrs"`. |
| **3. Fleet Vehicles** (`TRAMSUI/src/features/vehicles/VehiclesPage.tsx`) | `currentKilometers` | `Vehicle.CurrentKilometers` -> `tb_trams_vehicle` | Update vehicle's baseline odometer/hour reading on onboarding or inspection. |

**Meter Sanity Checks (Backend + UI Before Filling):**
- Reject or flag low-confidence / anomalous jumps (e.g., if `Vehicle.CurrentKilometers = 12,450` and OCR reads `124,500` or `1,245`, highlight amber warning: *"Extracted 124500 differs sharply from last recorded 12450 — please verify cropped meter photo"*).
- Detect `Hours` vs `Kilometers` visually (`HRS`, decimal `0.1h` digit, hour-glass icon -> `UnitsType.Hours` vs `KM` -> `UnitsType.Kilometers`).

---

### 3.4 Use Case 3: Driver Licence ID (+ Vehicle RC Plate) -> `DriversPage` & `VehiclesPage`

**Target Frontend File:** `TRAMSUI/src/features/drivers/DriversPage.tsx`  
**Target API & Entities:** `POST /api/drivers` (`CreateDriverOperatorRequest` -> `tb_trams_driver_operator_detail`) and optionally `POST /api/users` (`CreateUserRequest` -> `tb_trams_user`)

#### Exact Driver Licence Image-to-Field Mapping
| Extracted DL Card Field | `DriversPage` / `User` Target | API DTO / DB Column | Smart Mapping & Normalization Rules |
|---|---|---|---|
| DL Number (`TN01 20200012345` or `TN-01-2020-0012345`) | `DriversPage`: `licenseNo` | `CreateDriverOperatorRequest.LicenseNo` -> `tb_trams_driver_operator_detail.license_no` | Normalize via `formatUpperCodeInput(val, true)` & validate against existing `validateLicenseNo`; max 50 chars |
| Validity Date (**TR / Transport Expiry** if present, else **NT**) | `DriversPage`: `licenseExpiryDate` | `CreateDriverOperatorRequest.LicenseExpiryDate` -> `tb_trams_driver_operator_detail.license_expiry_date` | Commercial/heavy machinery drivers hold both `NT` (Non-Transport) and `TR` (Transport) expiry dates. AI prompt explicitly prioritizes **TR validity** (if listed) and returns both `transportExpiryDate` & `nonTransportExpiryDate` so user can review |
| Vehicle Classes (`HMV`, `HTV`, `TRANS`, `LMV-TR`, `MCWG`, `TRACTOR`) | `DriversPage`: `specialization` | `CreateDriverOperatorRequest.Specialization` -> `tb_trams_driver_operator_detail.specialization` | Map classes into human-readable summary (e.g., `"HMV / Transport Vehicle (TR)"`) within 100 chars |
| Issue Date (`DOI`) | Helps estimate `experienceYears` | `CreateDriverOperatorRequest.ExperienceYears` | Calculate `Math.floor(yearsSinceFirstIssue)` **as a pre-fill suggestion** (labeled *"Estimated from DL issue date"*) |
| Holder Full Name & Address | Match existing `userId` OR pre-fill Quick-Create User | `User.Name`, `User.Address` -> `tb_trams_user` | Fuzzy match extracted `holderName` against `users` dropdown (`DriversPage`); if no `User` exists yet, offer inline **"Create User + Driver Profile"** modal pre-filled with `name` and `address` |

#### Bonus Extension: Vehicle RC Card / Number Plate Photo -> `VehiclesPage.tsx`
- Extracts `vehicleNumber` (normalized via `formatVehicleNumberInput` + `validateIndianVehicleNumber`), `modelName`, `manufacturingYear`, `fuelName` (matched to `fuelTypeId`), and `brandName` (matched to `vehicleBrandId`).

---

### 3.5 TRAMSUI Image Upload, Compression & Field-Fill UX

Never auto-save OCR results directly into PostgreSQL without user confirmation. Follow this **4-step Safe Auto-Fill Flow** matching TRAMS's existing modal design (`ExpensesPage`, `JobFormModal`, `CrudPanel`):

1. **Trigger Button Inside Modal:** Place a `<OcrScanButton documentType="expense_bill" />` / `"Scan Image to Fill"` banner at the top of the Create/Edit modal (right alongside `DraftNoticeBanner`), supporting:
   - Desktop drag-and-drop / file picker (`JPG`, `PNG`, `WEBP`, `PDF` page-1 render)
   - Mobile camera capture (`<input type="file" accept="image/*" capture="environment" />`)
2. **Client-Side Pre-Processing (`imageCompress.ts`):**
   - Resize longest edge to `1400px–1600px` and re-encode to JPEG (`0.85` quality) in browser `<canvas>` — cuts payload from `6 MB` mobile photos down to `~180–350 KB` while preserving readable receipt text and fixing EXIF rotation.
3. **Extraction + Fuzzy Lookup Resolution:**
   - Send image to `POST /api/ai/ocr/extract` with context (`documentType`, optional `vehicleId` / `fieldTarget: "startReading" | "endReading"`).
   - Backend runs Vision AI JSON extraction and resolves tenant IDs (`expenseCategoryId`, `vehicleId`, `userId`) using tenant-scoped queries.
4. **Interactive Field-Fill Preview (`OcrReviewPanel`):**
   - Show side-by-side thumbnail + extracted field list with confidence badges (`High >= 0.85` green, `Medium 0.60–0.84` amber, `Low < 0.60` red) and checkboxes per field.
   - Clicking **"Apply to Form"** populates the modal state (`setForm(prev => ...)`), marks AI-filled fields with a subtle `"AI Filled"` badge, and lets the user edit anything before hitting **Submit**.

---

## 4. Part 2 — Multi-Provider AI Integration (ChatGPT, Claude, DeepSeek, Gemini, Ollama)

To avoid vendor lock-in and let organizations choose models based on **cost, speed, accuracy, or on-premise privacy**, `TRAMSAPI` introduces a unified **Multi-Provider AI Gateway**.

### 4.1 Provider Capability & Protocol Comparison

| Provider Key | Recommended Models | API Endpoint & Auth Header | Vision (OCR Images) | Tool Calling / Function Calling | Best Role in TRAMS |
|---|---|---|---|---|---|
| **`gemini`** | `gemini-2.5-flash` (fast/OCR), `gemini-2.5-pro` (complex reasoning) | `generativelanguage.googleapis.com/v1beta/models/{model}:generateContent` (`x-goog-api-key`) | **Yes** (`inlineData` base64) | **Yes** (`functionDeclarations` + `responseSchema`) | **Best default all-rounder** — cheapest high-accuracy OCR for bills/meters/DLs + native multilingual (`en`/`ta`/`hi`) |
| **`openai`** (ChatGPT) | `gpt-4o-mini` (fast), `gpt-4o` / `gpt-4.1` (high accuracy) | `api.openai.com/v1/chat/completions` (`Authorization: Bearer`) | **Yes** (`image_url` data URI) | **Yes** (`tools` + strict `json_schema`) | Top-tier structured JSON reliability & complex multi-tool orchestration |
| **`claude`** (Anthropic) | `claude-sonnet-4-20250514` / `claude-3-5-haiku` | `api.anthropic.com/v1/messages` (`x-api-key`, `anthropic-version`) | **Yes** (image content block) | **Yes** (`tool_use` blocks + strict schemas) | Strongest nuanced reasoning over payroll rules, reports & careful confirmation prompts |
| **`deepseek`** | `deepseek-chat` (`DeepSeek-V3`), `deepseek-reasoner` (`R1`) | `api.deepseek.com/chat/completions` (`Authorization: Bearer`, OpenAI-compatible) | **Limited / Separate** (`deepseek-chat` API is text+tools; no standard receipt vision) | **Yes** (OpenAI-compatible `tools` on `deepseek-chat`) | Ultra-low-cost **Prompt-to-Query / Text Assistant / Tool Router**; auto-fallback to Vision provider for images |
| **`ollama`** (Self-Hosted / OpenAI-compat) | `qwen2.5-vl` (vision), `qwen2.5:14b` / `llama3.3` (tools) | `http://localhost:11434/v1/chat/completions` | **Yes** (`qwen2.5-vl`, `llama3.2-vision`) | **Model-dependent** | Zero external data egress for strict enterprise/on-prem deployments |

---

### 4.2 Unified Provider Adapter Pattern (`IAiProviderAdapter` & `IAiModelGateway`)

All provider differences (headers, message format, image attachment encoding, tool declaration syntax, token usage fields) are encapsulated inside `TRAMSAPI.Infrastructure/Services/AI/`:

```csharp
// TRAMSAPI.Application/Interfaces/AI/IAiModelGateway.cs
public interface IAiProviderAdapter
{
    string ProviderKey { get; } // "gemini" | "openai" | "claude" | "deepseek" | "ollama"
    bool SupportsVision(string modelName);
    bool SupportsToolCalling(string modelName);

    Task<AiCompletionResponse> CompleteAsync(
        AiCompletionRequest request,
        AiProviderCredentials credentials,
        CancellationToken ct = default);
}

public interface IAiModelGateway
{
    Task<AiCompletionResponse> ExecuteAsync(
        long tenantId,
        AiTaskPurpose purpose,          // OcrExtraction | AssistantChat | SqlGeneration
        string? preferredProvider,      // Optional override from UI dropdown ("gemini", "openai", "claude", "deepseek")
        AiCompletionRequest request,
        CancellationToken ct = default);
}
```

#### Smart Capability Routing Inside `AiModelGateway`
1. If user picks **Gemini / ChatGPT / Claude**: `AiModelGateway` executes both **OCR Vision** and **Chat/Tool Calling** on that provider.
2. If user picks **DeepSeek** for chat, `AssistantChat` & `SqlGeneration` run on `deepseek-chat`. If that user uploads an **image** in the same chat or uses an OCR scanner button, `AiModelGateway` checks `SupportsVision()` — since `deepseek-chat` doesn't support Vision input, it automatically uses the configured fallback Vision provider (e.g., `gemini-2.5-flash` or `gpt-4o-mini` or `qwen2.5-vl`), returns structured extracted data, and hands the context back seamlessly to DeepSeek!

---

## 5. Part 3 — Linking TRAMS Tables + Prompts ("Check / Get Data" & "Add / Update Data")

Look at what happens when a user opens the **TRAMS AI Assistant** in `TRAMSUI` and asks:
- *"Check all unsettled driver wages for March and show total pending"* (**GET / Check**)
- *"Which vehicles are near their next maintenance reading?"* (**GET / Check**)
- *"Add a ₹2,200 diesel expense for TN01AB1234 today paid via UPI"* (**ADD / Mutate**)

### 5.1 Security Rule: Why AI Never Runs Raw SQL Writes

> **CRITICAL RULE:** Never allow any LLM (ChatGPT, Claude, DeepSeek, Gemini, or Ollama) to execute raw `INSERT`, `UPDATE`, or `DELETE` SQL directly against PostgreSQL.

Why? Direct SQL writes bypass core TRAMS invariants:
1. **Multi-Tenancy (`tenant_id`) & Soft Delete (`is_delete`):** An unconstrained write could leak or corrupt another tenant's rows.
2. **Row-Level Audit Trail (`tb_trams_data_audit`):** `ApplicationDbContext.SaveChangesAsync` automatically computes old/new JSON diffs and redacts `PasswordHash`, `AccountNo`, `OtpHash`. Raw SQL skips `DataAudit`.
3. **Sequential Advisory Locks (`pg_advisory_xact_lock`):** `TNT-XXXX`, `JOB-XXXX`, and `IMP-XXXX` require application service lock sequences.
4. **Domain Validation & Calculations:** `JobService` recalculates totals & updates `Vehicle.CurrentKilometers`; `AmountTallyService` sets `JobCrewAssignment.IsSettled = true` and guards against duplicate crew settlements; `AccountNumberProtector` AES-GCM encrypts `AccountNo`.

**Therefore:**
- **ALL Adds / Updates (Writes)** MUST go through **Typed AI Tool Calls -> User Confirmation -> Existing `TRAMSAPI.Application` Services**.
- **Checks / Queries (Reads)** use **Tier-1 Report/Service Tools** first, with **Tier-2 Guarded Read-Only SQL** only for flexible analytical questions.

---

### 5.2 How Tables, Enums & Prompts Connect (`Schema Grounding Catalog`)

AI models cannot reliably query or write TRAMS data unless they know **exact table names (`tb_trams_*`), column meanings, foreign keys, and all 14 integer enum values**. Instead of dumping raw `.cs` files on every request, `TRAMSAPI` builds a compact, versioned **TRAMS Schema & Prompt Context** cached in `IMemoryCache` (similar to `VersionedCacheHelper` + `tb_trams_table_list`).

#### TRAMS 5-Domain Table & Prompt Link Map
| Domain Group | Key TRAMS Tables Linked (`tb_trams_*`) | Key Enums Linked (`int` -> Label) | Linked Read Tools / Read Views | Linked Write Tools (Service Calls) |
|---|---|---|---|---|
| **Fleet & Implements** | `vehicle`, `vehicle_type`, `vehicle_category`, `vehicle_brand`, `fuel_type`, `implement_asset`, `implementation_master` | `Status` (`1=Active..5=Assigned`), `OwnerShipType` (`1=Own,2=Rental,3=Lease`) | `search_vehicles`, `get_implement_assets`, `get_vehicle_setup` | `update_vehicle_reading`, `create_vehicle` |
| **Drivers & Identity** | `driver_operator_detail`, `user`, `user_role_mapping`, `role`, `tenant_master` | — | `search_drivers`, `get_expiring_licenses`, `search_users` | `create_driver_profile`, `update_driver_profile` |
| **Jobs, Rates & Billing** | `job`, `job_vehicle_log`, `job_billing_item`, `job_crew_assignment`, `rate_card`, `rate_card_item`, `additional_job`, `job_payment` | `JobStatusType` (`1=Scheduled..4=Cancelled`), `UnitsType` (`1=Hours..10=Fixed`), `ChargeType` (`1..6`), `CrewRoleType` (`1..5`), `SettlementType` (`1..2`) | `search_jobs`, `get_job_details`, `get_rate_cards`, `get_pending_job_payments` | `create_job`, `add_waiting_charge`, `record_job_payment` |
| **Maintenance & Expenses** | `expense`, `expense_category`, `vehicle_maintenance_record`, `maintenance_type` | — | `search_expenses`, `get_expense_summary`, `get_upcoming_maintenance` | `create_expense`, `create_maintenance_record` |
| **Financials & Payroll** | `salary_config`, `amount_tally`, `account_number` *(masked only)* | `SalaryBasisType` (`1..10`), `TransactionType` (`1..6`) | `get_unsettled_crew`, `get_monthly_proration`, `get_financial_report`, `get_driver_payroll_report` | `settle_crew_wage`, `create_salary_config` |
| **System & Security *(Restricted)*** | `data_audit`, `error_log`, `user_login_history`, `table_list`, `user_otp_verification` | `AuditActionType`, `EventType`, `HttpMethodType`, `Purpose` | **Blocked for normal tenants**; only `data_audit`/`error_log`/`login_history` read tools allowed for **active system `Developer`** | **Read-only** (never AI-writable) |

#### Mandatory Column Redaction Rules in Schema Prompt
Even in read prompts, the schema generator **explicitly excludes**:
- `tb_trams_user.password_hash`, `profile_image`
- `tb_trams_user_otp_verification.otp_hash`
- `tb_trams_account_number.account_no` (encrypted AES-GCM string — expose only masked `CONCAT('****', nonencrypted)`!)
- `tb_trams_ai_provider_config.encrypted_api_key`

---

### 5.3 Read Flow ("Check / Get Data"): Report Tools + Guarded Read-Only SQL

```mermaid
sequenceDiagram
    actor User as Fleet Manager (TRAMSUI)
    participant API as AiAssistantService (.NET)
    participant AI as Selected LLM (DeepSeek/Gemini/GPT/Claude)
    participant Svc as Report / Operations Services
    participant Guard as ReadOnlySqlGuard
    participant PG as PostgreSQL (trams schema)

    User->>API: "Which vehicles spent more than ₹10,000 on fuel this month?"
    API->>AI: System Prompt (36-Table Catalog + Enums) + Available Read Tools + User Prompt
    alt Tier 1: Structured Read Tool Fits
        AI-->>API: Tool Call: run_analytics_or_expense_query / get_expense_summary(...)
        API->>Svc: Execute service with JWT tenant_id & RBAC check
        Svc->>PG: Parameterized EF/SQL query
        PG-->>API: Grounded JSON rows
    else Tier 2: Custom Ad-Hoc Analytical Question
        AI-->>API: Tool Call: execute_readonly_sql(sql, explanation)
        API->>Guard: Validate SELECT-only + No forbidden tables/cols + Enforce tenant_id & is_delete = false + LIMIT 100
        Guard->>PG: SET TRANSACTION READ ONLY (Timeout 5s)
        PG-->>API: Result rows (max 100)
    end
    API->>AI: Tool Result Data
    AI-->>API: Concise answer + structured Markdown/Table summary
    API-->>User: Renders answer card + tabular data + "Export CSV" option
```

#### `ReadOnlySqlGuard` Mandatory Safety Rules (Defense-in-Depth)
Before any AI-generated `SELECT` executes:
1. **RBAC Pre-Check:** User must have `View` permission on every table referenced in the query (e.g., cannot ask AI for `tb_trams_amount_tally` if user lacks `financials:View`, and cannot query `tb_trams_data_audit` unless active system `Developer`).
2. **AST / Lexer Validation:** Parse with `Npgsql` / SQL parser or strict token analyzer:
   - Single statement only (reject `;` followed by another token, reject SQL comments `--` / `/* */` inside query literals where unsafe).
   - Must start with `SELECT` or `WITH ... SELECT`.
   - Reject `INSERT`, `UPDATE`, `DELETE`, `MERGE`, `DROP`, `ALTER`, `TRUNCATE`, `CREATE`, `GRANT`, `REVOKE`, `COPY`, `CALL`, `DO`, `pg_read_file`, `pg_sleep`, `dblink`, `lo_*`.
   - Whitelist schema `trams.` and allowed `tb_trams_*` tables only (block `pg_catalog`, `information_schema`, `tb_trams_user_otp_verification`).
3. **Mandatory Tenant & Soft-Delete Enforcement:** Every referenced `tb_trams_*` table must be wrapped/checked so `tenant_id = @tenantId` (or `(tenant_id = @tenantId OR tenant_id = 0)` for shared masters) and `is_delete = false` (for `ISoftDeletable` tables) are guaranteed — cleanest approach is **PostgreSQL Row-Level Security (RLS) + restricted read-only DB role (`trams_ai_readonly`)** using `SET LOCAL app.current_tenant_id = ...` inside a read-only transaction!
4. **Caps:** Force `LIMIT 100` max and `CommandTimeout = 5` seconds.

---

### 5.4 Write Flow ("Add / Update Data"): Tool Calling + User Confirmation Card

Never let a prompt mutate data silently on the first turn. Always enforce a **2-phase Prepare -> Confirm** protocol:

1. **User Prompt (Text, Voice, or Uploaded Image):**  
   *"Add ₹1,850 diesel expense for TN01AB1234 today paid via UPI at IndianOil."*
2. **AI Preparation Turn (`POST /api/ai/chat`):**
   - AI calls read-only lookup tools (`lookup_vehicle("TN01AB1234")`, `lookup_expense_categories()`) to discover `vehicleId = 12` and `expenseCategoryId = 3`.
   - AI calls write-intent tool `propose_create_expense(...)`.
   - **Important:** `AiAssistantService` **does NOT insert yet**! It validates the DTO (`Validator.TryValidateObject`), checks RBAC (`canAction("expenses", "Create")`), creates a short-lived signed `PendingActionToken` (in `IMemoryCache`, 5-min TTL, bound to `tenantId + userId`), and returns an **`AiActionPreviewDto`** to `TRAMSUI`.
3. **UI Confirmation Card (`TRAMSUI`):**
   - Shows a clear card:
     - **Action:** `Create Expense (tb_trams_expense)`
     - **Fields:** Title: `Diesel Refill`, Category: `Fuel (#3)`, Vehicle: `TN01AB1234 (#12)`, Date: `21-12-2026`, Amount: `₹1,850.00`, Mode: `UPI`, Vendor: `IndianOil`
     - **Buttons:** `[Edit in Full Form]` | `[Confirm & Save]` | `[Cancel]`
4. **Execution Turn (`POST /api/ai/actions/confirm`):**
   - User clicks **Confirm & Save**.
   - Backend validates `PendingActionToken` (`tenantId` + `userId` match), re-verifies RBAC permission, calls **`IExpenseService.CreateAsync(dto)`**, returns saved `ExpenseDto`, and logs `DataAudit` automatically!

---

## 6. TRAMSAPI & TRAMSUI Implementation Blueprint

### 6.1 Proposed Database Additions (`tb_trams_ai_*` + Catalog & RBAC Seeds)

When implementing this feature (next migration `#19`), keep naming aligned with existing `tb_trams_*` PostgreSQL conventions (`trams` schema, `snake_case`, `BIGINT` identity PK, UTC `TIMESTAMPTZ`, `ISoftDeletable` where appropriate):

1. **`tb_trams_ai_provider_config` (`AiProviderConfig`)**
   - `ai_provider_config_id` (`BIGINT PK`), `tenant_id` (`BIGINT NOT NULL`, `0` = global default), `provider_key` (`VARCHAR(30)` — `gemini`/`openai`/`claude`/`deepseek`/`ollama`), `display_name` (`VARCHAR(100)`), `default_chat_model` (`VARCHAR(100)`), `default_vision_model` (`VARCHAR(100)`), `api_base_url` (`VARCHAR(255) NULL`), `encrypted_api_key` (`VARCHAR(512) NULL`, encrypted with AES-GCM via `IAccountNumberProtector`-style protector, optional when env key is used), `supports_vision` (`BOOLEAN`), `supports_tools` (`BOOLEAN`), `is_default` (`BOOLEAN`), `is_active` (`BOOLEAN`), audit columns + `is_delete`.
2. **`tb_trams_ai_prompt_template` (`AiPromptTemplate`)**
   - `ai_prompt_template_id` (`BIGINT PK`), `tenant_id` (`BIGINT NOT NULL`, `0` = system), `template_key` (`VARCHAR(80) UNIQUE`), `menu_key` (`VARCHAR(100) NULL`), `target_tables` (`VARCHAR(500)`), `purpose` (`VARCHAR(30)` — `ocr`/`read_query`/`write_tool`), `system_prompt` (`TEXT NOT NULL`), `json_schema` (`TEXT NULL`), `version` (`INTEGER`), `is_active` (`BOOLEAN`), audit columns + `is_delete`.
3. **`tb_trams_ai_interaction_log` (`AiInteractionLog`)**
   - `ai_interaction_log_id` (`BIGINT PK`), `tenant_id` (`BIGINT NOT NULL`), `user_id` (`BIGINT NOT NULL`), `provider_key` (`VARCHAR(30)`), `model_name` (`VARCHAR(100)`), `feature_type` (`VARCHAR(40)` — `ocr_expense`/`ocr_meter`/`ocr_license`/`assistant_chat`/`action_confirm`), `prompt_summary` (`VARCHAR(500) NULL` — sanitized, no raw images/PII), `executed_tools` (`VARCHAR(500) NULL`), `input_tokens` (`INTEGER`), `output_tokens` (`INTEGER`), `latency_ms` (`INTEGER`), `status` (`VARCHAR(30)`), `created_at` (`TIMESTAMPTZ NOT NULL`).

**Sync Existing Seeds:**
- Add the 3 new table names to `TableListSeedData.cs`.
- Add new permissions to `MenuSeedData.cs` (e.g., `ai_assistant` and `ai_ocr_scanner` with `View` and `Create` actions, plus `ai_provider_settings` marked `IsSystemMenu = true` or `Owner`-configurable).

---

### 6.2 Proposed `TRAMSAPI` Files & API Endpoints (`/api/ai/*`)

Follow TRAMS's 4-project Clean Architecture layout (`Domain` -> `Application` -> `Infrastructure` -> `Web`):

| Layer | Proposed New Folder / Files | Responsibility |
|---|---|---|
| `TRAMSAPI.Domain` | `Entities/AI/` (`AiProviderConfig.cs`, `AiPromptTemplate.cs`, `AiInteractionLog.cs`) + `Enums/AiEnums.cs` (`AiProviderType`, `OcrDocumentType`) | Pure domain entities & enums |
| `TRAMSAPI.Application` | `DTOs/AI/AiDtos.cs`, `Interfaces/AI/` (`IAiModelGateway.cs`, `IAiProviderAdapter.cs`, `IOcrExtractionService.cs`, `IAiAssistantService.cs`, `IReadOnlySqlExecutor.cs`), `Services/AI/` (`OcrExtractionService.cs`, `AiAssistantService.cs`, `TramsSchemaPromptBuilder.cs`) | Business orchestration, DTO mapping, lookup matching, pending action signing, prompt grounding |
| `TRAMSAPI.Infrastructure` | `Persistence/Configurations/AI/*`, `Repositories/AiRepository.cs`, `Services/AI/` (`GeminiAdapter.cs`, `OpenAiAdapter.cs`, `ClaudeAdapter.cs`, `DeepSeekAdapter.cs`, `OllamaAdapter.cs`, `AiModelGateway.cs`, `ReadOnlySqlGuard.cs`) | `HttpClient` provider adapters, EF configurations, read-only SQL execution & validation |
| `TRAMSAPI.Web` | `Controllers/AI/AiController.cs`, `Program.cs` (add `"AiLimiter"` rate limit policy e.g. `20 req/min/user`, max request body size for image uploads) | REST endpoints & Swagger specs |

#### Endpoint Catalog (`AiController` -> `[Route("api/ai")]`)
| Method & Route | Auth / RBAC | Purpose |
|---|---|---|
| `GET /api/ai/providers` | Authenticated | Lists active AI providers & models available to current tenant (without returning API keys) |
| `POST /api/ai/ocr/extract` | Authenticated + target menu `Create`/`Edit` check | Accepts `multipart/form-data` (`image`, `documentType`, optional `vehicleId`/`targetField`) -> returns structured JSON fields + matched TRAMS IDs + per-field confidence |
| `POST /api/ai/chat` | `ai_assistant:View` | Sends prompt + optional `providerKey` + conversation history -> runs read tools / guarded SQL or returns `PendingActionPreview` for writes |
| `POST /api/ai/actions/confirm` | Target entity `Create`/`Edit` RBAC | Validates signed `pendingActionToken` + user-adjusted payload -> executes existing `TRAMSAPI.Application` service |
| `GET /api/ai/schema-catalog` | Authenticated | Returns curated 36-table + 14-enum prompt catalog visible for current user's role |
| `GET /api/ai/logs` | Active system `Developer` (or tenant `Owner`) | Inspects usage, token consumption, latency, and OCR/chat outcomes |

---

### 6.3 Proposed `TRAMSUI` Components, Services & Existing Page Hook Points

| Layer | Proposed File / Update | Purpose |
|---|---|---|
| Service | `TRAMSUI/src/services/ai.service.ts` | Calls `/api/ai/providers`, `/api/ai/ocr/extract` (`multipart/form-data`), `/api/ai/chat`, `/api/ai/actions/confirm` |
| Reusable OCR UI | `TRAMSUI/src/utils/imageCompress.ts`, `TRAMSUI/src/components/common/OcrScanModal.tsx` | Camera/upload capture, canvas resize/JPEG compression, field diff & confidence review modal |
| Reusable Assistant | `TRAMSUI/src/features/ai-assistant/AiAssistantDrawer.tsx` + `AiAssistantPage.tsx` | Global floating/drawer assistant accessible from `WorkspaceLayout`, model switcher (`Gemini`, `ChatGPT`, `Claude`, `DeepSeek`, `Ollama`), **Voice Mic button reusing `useVoiceInput`**, table result cards + CSV export (`exportRowsToCsv`), and write confirmation cards |
| **Expenses Hook** | `TRAMSUI/src/features/expenses/ExpensesPage.tsx` | Add `"Scan Bill / Receipt"` button at top of `trams-expense-form` modal -> populates `ExpenseFormState` (`title`, `expenseCategoryId`, `expenseDate`, `amount`, `paymentMode`, `vehicleId`, `vendorName`, `billNumber`, `description`) |
| **Jobs Meter Hook** | `TRAMSUI/src/features/jobs/JobFormModal.tsx` | Add camera/scan icon next to `startReading` & `endReading` on each `VehicleLogRow` -> extracts reading and calls existing `handleReadingChange` |
| **Maintenance Hook** | `TRAMSUI/src/features/maintenance/MaintenancePage.tsx` | Scan service meter photo -> fills `serviceReading`, scan service bill/tag -> fills `serviceProviderName`, `serviceDate`, `nextServiceReading` |
| **Drivers Hook** | `TRAMSUI/src/features/drivers/DriversPage.tsx` | Add `"Scan Driving Licence"` -> fills `licenseNo`, `licenseExpiryDate`, `specialization`, matches `userId` (or opens pre-filled User create) |
| **Vehicles Hook** | `TRAMSUI/src/features/vehicles/VehiclesPage.tsx` | Scan RC card or vehicle meter -> fills `vehicleNumber`, `modelName`, `manufacturingYear`, `currentKilometers` |

---

## 7. API Payloads & Ready-to-Use Prompt Templates

### 7.1 `POST /api/ai/ocr/extract` Contract

**Request (`multipart/form-data`):**
- `file`: compressed JPEG/PNG/WEBP (max `5 MB`)
- `documentType`: `"expense_bill"` | `"meter_reading"` | `"driver_license"` | `"vehicle_rc"`
- `providerKey` *(optional)*: `"gemini"` | `"openai"` | `"claude"` (auto-routes to Vision model)
- `contextJson` *(optional)*: e.g. `{"targetField":"endReading","vehicleId":12,"lastKnownReading":12450}`

**Response (`ApiResponse<OcrExtractResponseDto>`):**
```json
{
  "success": true,
  "statusCode": 200,
  "message": "Document extracted successfully.",
  "data": {
    "documentType": "expense_bill",
    "providerUsed": "gemini",
    "modelUsed": "gemini-2.5-flash",
    "overallConfidence": 0.94,
    "extractedFields": {
      "title": { "value": "Diesel Refill - 52.40 L", "confidence": 0.92 },
      "expenseDate": { "value": "2026-12-21", "confidence": 0.97 },
      "amount": { "value": 4850.00, "confidence": 0.98 },
      "paymentMode": { "value": "UPI", "confidence": 0.90 },
      "vendorName": { "value": "Sri Lakshmi IndianOil Fuel Station", "confidence": 0.95 },
      "billNumber": { "value": "IOC-26-88412", "confidence": 0.91 },
      "vehicleNumberText": { "value": "TN01AB1234", "confidence": 0.89 },
      "description": { "value": "Diesel 52.40L @ ₹92.55/L | Vehicle: TN01AB1234", "confidence": 0.88 }
    },
    "resolvedLookups": {
      "expenseCategoryId": 3,
      "expenseCategoryName": "Fuel",
      "vehicleId": 12,
      "vehicleNumber": "TN01AB1234",
      "isForVehicle": true
    },
    "warnings": []
  }
}
```

---

### 7.2 System Prompts & OCR JSON Prompts

#### A. OCR Prompt 1 — Expense Bill / Receipt Extraction
```text
You are a structured data extraction engine for TRAMS (Transport & Machinery Fleet ERP).
Analyze the attached bill, fuel receipt, toll slip, or garage invoice image and return ONLY valid JSON matching the schema below.

Rules:
1. Never invent missing numbers or dates. Set unknown fields to null with confidence 0.
2. Convert dates strictly to YYYY-MM-DD.
3. For "amount", extract the FINAL grand total payable (including GST/taxes if billed).
4. Normalize "paymentMode" to one of: "Cash", "UPI", "Bank Transfer", "Card", "Credit", or null if unclear.
5. Extract any Indian vehicle registration number (e.g. TN01AB1234, 22BH1234AA) or implement code (IMP-XXXX) if printed on the slip.
6. Suggest one concise categoryHint from: ["Fuel", "Maintenance", "Spare Parts", "Toll & Permit", "Tyres", "Lubricants", "General"].
7. Build a concise "title" (<= 100 chars) and "description" (<= 300 chars) summarizing item quantity/rate/GSTIN.

Return JSON:
{
  "title": { "value": string|null, "confidence": number },
  "categoryHint": { "value": string|null, "confidence": number },
  "expenseDate": { "value": "YYYY-MM-DD"|null, "confidence": number },
  "amount": { "value": number|null, "confidence": number },
  "paymentMode": { "value": string|null, "confidence": number },
  "vendorName": { "value": string|null, "confidence": number },
  "billNumber": { "value": string|null, "confidence": number },
  "vehicleNumber": { "value": string|null, "confidence": number },
  "description": { "value": string|null, "confidence": number }
}
```

#### B. OCR Prompt 2 — Odometer / Hour Meter Reading Extraction
```text
You are an automotive and heavy-machinery meter reading inspector for TRAMS.
Inspect the attached dashboard or hour-meter photo and return ONLY valid JSON.

Rules:
1. Extract ONLY the primary cumulative TOTAL ODOMETER (KM) or cumulative ENGINE HOUR METER (Hours).
2. Ignore RPM gauges, speedometer needle speed, Trip A / Trip B resettable counters, fuel gauges, temperature, and digital wall/dash clocks.
3. If the last digit box (e.g., white/red tenth digit in analog JCB/tractor hour meters) represents tenths, include the decimal (e.g., 3421.5).
4. Set readingUnit to "Kilometers", "Hours", or "Unknown".
5. Report visual clarity issues in "warnings" (e.g., "glare over digit 4", "blurry display").

Return JSON:
{
  "readingValue": { "value": number|null, "confidence": number },
  "readingUnit": "Kilometers" | "Hours" | "Unknown",
  "tripMeterValue": number|null,
  "warnings": string[]
}
```

#### C. OCR Prompt 3 — Driver Licence ID Extraction
```text
You are an identity & compliance extraction assistant for TRAMS Driver Onboarding.
Extract fields from the attached Driver Licence (front and/or back) image and return ONLY valid JSON.

Rules:
1. Format licenseNo clearly (uppercase alphanumeric + standard spacing, max 50 chars).
2. Extract BOTH "transportExpiryDate" (TR / Transport Validity) and "nonTransportExpiryDate" (NT Validity) in YYYY-MM-DD when shown.
   Set "recommendedExpiryDate" to transportExpiryDate if present, otherwise nonTransportExpiryDate.
3. Extract vehicle classes authorized (e.g., HMV, TRANS, HTV, LMV-TR, TRACTOR, MCWG) into "vehicleClasses" and summarize into "specialization" (<= 100 chars).
4. Extract dateOfFirstIssue (YYYY-MM-DD) so the app can suggest experienceYears.
5. Extract fullName and address cleanly; NEVER hallucinate phone numbers not visible on the card.

Return JSON:
{
  "licenseNo": { "value": string|null, "confidence": number },
  "transportExpiryDate": { "value": "YYYY-MM-DD"|null, "confidence": number },
  "nonTransportExpiryDate": { "value": "YYYY-MM-DD"|null, "confidence": number },
  "recommendedExpiryDate": { "value": "YYYY-MM-DD"|null, "confidence": number },
  "dateOfFirstIssue": { "value": "YYYY-MM-DD"|null, "confidence": number },
  "vehicleClasses": string[],
  "specialization": { "value": string|null, "confidence": number },
  "fullName": { "value": string|null, "confidence": number },
  "address": { "value": string|null, "confidence": number }
}
```

#### D. System Prompt — Linking AI Assistant with TRAMS Schema & Tools
```text
You are TRAMS AI Copilot inside the Transport & Machinery Asset Management System.
You answer questions and prepare actions strictly for the user's authorized tenant (tenant_id = {{TENANT_ID}}).
Preferred response language: {{USER_LANGUAGE}} (en / ta / hi).

SECURITY & DATA RULES:
- You CANNOT execute database writes directly. For any Add/Update request, call a `propose_*` tool so the user can review and confirm in UI.
- Never invent IDs (vehicleId, userId, expenseCategoryId). Always call lookup tools first.
- Never request or display sensitive secrets (password_hash, otp_hash, raw account_no; use nonencrypted last-4 digits only).
- Always obey PostgreSQL integer enums:
  JobStatusType: 1=Scheduled, 2=In_Progress, 3=Completed, 4=Cancelled
  UnitsType: 1=Hours, 2=Kilometers, 3=Days, 4=Feet, 5=Bag, 6=Acre, 7=Ton, 8=Trip, 9=Load, 10=Fixed
  ChargeType: 1=Base_Vehicle_Charge, 2=Extra_Unit_Charge, 3=Implement_Charge, 4=Crew_Manpower_Charge, 5=Waiting_Charge, 6=Bata_Toll_Other
  CrewRoleType: 1=Driver, 2=Operator, 3=Helper, 4=Conductor, 5=Loader_Unloader
  SalaryBasisType: 1=Monthly_Fixed..10=Fixed_Per_Job
  TransactionType: 1=Salary, 2=Bonus, 3=Investment, 4=Withdrawal, 5=Fine, 6=Other

AVAILABLE TABLES (trams schema, prefix tb_trams_, soft-delete where is_delete=false):
{{COMPACT_36_TABLE_CATALOG}}
```

---

### 7.3 Tool Definitions for Write Actions (`ChatGPT` / `Claude` / `DeepSeek` / `Gemini`)

All four providers receive the same normalized JSON Schema tool catalog via `IAiProviderAdapter`:

| Tool Name | Mode | Required Parameters | Target `TRAMSAPI` Service |
|---|---|---|---|
| `lookup_trams_entities` | Read | `entityType` (`"vehicle" | "implement" | "driver" | "customer" | "expense_category" | "maintenance_type"`), `search` | Existing Repositories (`Vehicle`, `ImplementAsset`, `User`, `ExpenseCategory`, `MaintenanceType`) |
| `get_trams_summary` | Read | `reportType` (`"dashboard" | "financial" | "vehicle_utilization" | "driver_payroll" | "expense_summary" | "unsettled_crew"`), `fromDate?`, `toDate?` | `IReportService`, `IExpenseService.GetSummaryAsync`, `IAmountTallyService.GetUnsettledCrewAsync` |
| `execute_readonly_sql` | Read | `sql` (PostgreSQL `SELECT` with `tb_trams_*`), `explanation` | `IReadOnlySqlExecutor` (`ReadOnlySqlGuard` + RLS/Tenant filter) |
| `propose_create_expense` | Write *(Confirm)* | `expenseCategoryId`, `expenseDate`, `title`, `amount`, `paymentMode`, `isForVehicle`, `vehicleId?`, `implementAssetId?`, `vendorName?`, `billNumber?`, `description?` | Validates `CreateExpenseRequestDto` -> returns confirm card -> `IExpenseService.CreateAsync` |
| `propose_update_vehicle_reading` | Write *(Confirm)* | `vehicleId`, `targetScope` (`"vehicle" | "job_log" | "maintenance"`), `readingValue`, `jobVehicleLogId?`, `maintenanceTypeId?` | Validates -> returns confirm card -> `IVehicleService` / `IJobService` / `IVehicleMaintenanceRecordService` |
| `propose_create_driver_profile` | Write *(Confirm)* | `userId`, `licenseNo`, `licenseExpiryDate?`, `experienceYears?`, `specialization?` | Validates `CreateDriverOperatorRequest` -> returns confirm card -> `IDriverService.CreateAsync` |

---

## 8. Voice-to-Text (`en` / `ta` / `hi`), Privacy, Cost & Verification Checklist

### Voice + AI Synergy (Using Existing `TRAMSUI` Infrastructure)
`TRAMSUI` already ships `useVoiceInput.ts` (`en-IN`, `ta-IN`, `hi-IN`) and `TranslationController` / `TranslationService`.
- Attaching `useVoiceInput` directly to the **AI Assistant input bar** lets fleet owners and field drivers speak naturally in **Tamil, Hindi, or English** (e.g., *"TN01AB1234 வண்டிக்கு 1500 ரூபாய் டீசல் செலவு சேர்"*).
- Multimodal LLMs (Gemini, ChatGPT, Claude, DeepSeek) natively understand Tamil/Hindi/Thanglish voice transcripts, map them to English schema tools (`propose_create_expense`), and reply in the user's selected `language` (`en` / `ta` / `hi`).

### Privacy, Cost & Reliability Guardrails
1. **Zero Raw Image Persistence by Default:** OCR images live in memory (`byte[]`) only for the duration of `POST /api/ai/ocr/extract` unless an explicit Document Vault / S3 feature is enabled later; `AiInteractionLog` stores only token counts and field statuses — **never full DL images or account numbers**.
2. **DataAudit Redaction:** Add AI secret fields (`EncryptedApiKey`) to `ApplicationDbContext` audit-redaction lists alongside `PasswordHash`, `ProfileImage`, `OtpHash`, and `AccountNo`.
3. **Cost Control:** Default `OcrExtraction` to fast vision-flash models (`gemini-2.5-flash` / `gpt-4o-mini`), resize images client-side (`<= 1600px`), and cache the `TramsSchemaPromptBuilder` string in `IMemoryCache`.
4. **Rate Limiting & Timeout:** Apply a per-tenant/user `AiLimiter` policy in `Program.cs` (analogous to `LoginLimiter`) and `15s–30s` `HttpClient` timeouts with clear `ServiceResult.ServiceUnavailable` fallback so an offline AI provider never breaks manual TRAMS form entry.

---

## 9. Phased Rollout Plan

| Phase | Scope | Key Deliverables |
|---|---|---|
| **Phase 1 — Core AI Gateway + Expense & Meter OCR** | Backend `IAiModelGateway` (`Gemini` + `OpenAI` adapters) + `POST /api/ai/ocr/extract` + UI `OcrScanModal` | Auto-fill Expense Bills (`ExpensesPage`), Job & Maintenance Meter Readings (`JobFormModal`, `MaintenancePage`, `VehiclesPage`) with confidence review |
| **Phase 2 — Driver Licence & RC Card OCR** | Expand `OcrExtractionService` prompts & Indian DL/RC validation | Auto-fill `DriversPage` (`licenseNo`, `licenseExpiryDate`, `specialization`, user matching) + `VehiclesPage` (`vehicleNumber`, `modelName`, `fuelTypeId`) |
| **Phase 3 — Multi-Model Chat & Read Queries (`Check / Get`)** | Add `Claude`, `DeepSeek`, `Ollama` adapters + `TramsSchemaPromptBuilder` + `ReadOnlySqlGuard` + `AiAssistantDrawer` | Natural-language & voice (`en`/`ta`/`hi`) queries across 36 tables, reports, expiring licenses, unsettled crew, and CSV export |
| **Phase 4 — Safe AI Actions (`Add / Update`) & Usage Governance** | Two-phase `propose_*` tool calling + `POST /api/ai/actions/confirm` + `tb_trams_ai_*` migration + Admin AI settings | End-to-end voice/chat/image expense creation, meter updates, RBAC guards, token quota tracking & audit logs |
