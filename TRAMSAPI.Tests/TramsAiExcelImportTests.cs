using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using Xunit;

namespace TRAMSAPI.Tests;

public class TramsAiExcelImportTests
{
    [Fact]
    public async Task ExcelImport_BlocksReadOnlyUser_AndEnforcesModuleCreatePermission()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        // Viewer (1002) has View-only access on expenses
        harness.CurrentUser.ActAs(100, 1002, "ReadOnly Viewer", "Viewer");
        var excelSvc = harness.GetService<IAiExcelImportService>();

        using var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("Title,Amount\nDiesel,1000\n"));
        var analyzeRes = await excelSvc.AnalyzeExcelAsync(
            100, 1002, false, ["Viewer"],
            new FileUploadInput { FileName = "expenses.csv", ContentType = "text/csv", Length = ms.Length, Stream = ms },
            null, "expenses", null);

        Assert.True(analyzeRes.Success);
        Assert.NotNull(analyzeRes.Data);
        Assert.False(analyzeRes.Data.CanImportModule);

        var prepRes = await excelSvc.PrepareImportPreviewAsync(
            100, 1002, false, ["Viewer"],
            new AiExcelPrepareImportRequestDto
            {
                FileName = "expenses.csv",
                TargetModule = "expenses",
                Rows = [new() { ["title"] = "Diesel", ["amount"] = 1000m }]
            });

        Assert.False(prepRes.Success);
        Assert.Equal(TRAMSAPI.Application.DTOs.Common.ServiceErrorType.Forbidden, prepRes.ErrorType);
    }

    [Fact]
    public async Task ExcelImport_Expenses_PreviewConfirmAndAudit_PersistsRowsInDb()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        harness.CurrentUser.ActAs(100, 1001, "Admin User", "FleetAdmin");
        var excelSvc = harness.GetService<IAiExcelImportService>();
        var confirmSvc = harness.GetService<IAiWriteConfirmationService>();

        var beforeCount = await harness.Db.Expenses.IgnoreQueryFilters().CountAsync(e => e.TenantId == 100);

        var prepRes = await excelSvc.PrepareImportPreviewAsync(
            100, 1001, false, ["FleetAdmin"],
            new AiExcelPrepareImportRequestDto
            {
                FileName = "jan_expenses.xlsx",
                SheetName = "Expenses",
                TargetModule = "expenses",
                Rows =
                [
                    new() { ["expenseDate"] = "2027-01-01", ["title"] = "Bulk Diesel 1", ["amount"] = 2500m, ["paymentMode"] = "UPI" },
                    new() { ["expenseDate"] = "2027-01-01", ["title"] = "Bulk Toll 2", ["amount"] = 350m, ["paymentMode"] = "Cash" }
                ]
            });

        Assert.True(prepRes.Success, prepRes.Message);
        Assert.NotNull(prepRes.Data);
        Assert.Equal("expenses", prepRes.Data.MenuKey);
        Assert.Equal("Create", prepRes.Data.RequiredAction);
        Assert.Equal("bulk_import_excel", prepRes.Data.ToolName);

        Assert.NotNull(prepRes.Data.ConfirmationToken);
        var confirmRes = await confirmSvc.ConfirmAsync(
            100, 1001, false, ["FleetAdmin"],
            prepRes.Data.ProposalId,
            prepRes.Data.ConfirmationToken!);

        Assert.True(confirmRes.Success, confirmRes.Message);
        var afterCount = await harness.Db.Expenses.IgnoreQueryFilters().CountAsync(e => e.TenantId == 100);
        Assert.Equal(beforeCount + 2, afterCount);

        var auditExists = await harness.Db.AiAuditLogs.IgnoreQueryFilters()
            .AnyAsync(a => a.ProposalId == prepRes.Data.ProposalId && a.EventType == "ActionExecuted" && a.Outcome == "Success");
        Assert.True(auditExists);
    }

    [Fact]
    public async Task ExcelImport_BlocksOversizedBatchAbove50Rows()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        harness.CurrentUser.ActAs(100, 1001, "Admin User", "FleetAdmin");
        var excelSvc = harness.GetService<IAiExcelImportService>();

        var rows = Enumerable.Range(1, 51)
            .Select(i => new Dictionary<string, object?> { ["title"] = $"Row {i}", ["amount"] = 100m })
            .ToList();

        var res = await excelSvc.PrepareImportPreviewAsync(
            100, 1001, false, ["FleetAdmin"],
            new AiExcelPrepareImportRequestDto { FileName = "big.csv", TargetModule = "expenses", Rows = rows });

        Assert.False(res.Success);
        Assert.Contains("50", res.Message);
    }

    [Fact]
    public async Task AnalyzeExcel_SupportsPastedRawText_AndRejectsUnsupportedExtension()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();
        harness.CurrentUser.ActAs(100, 1001, "Admin User", "FleetAdmin");
        var excelSvc = harness.GetService<IAiExcelImportService>();

        var pastedRes = await excelSvc.AnalyzeExcelAsync(
            100, 1001, false, ["FleetAdmin"],
            file: null,
            sheetName: null,
            targetModule: "expenses",
            columnMapping: null,
            rawText: "01/01/2027 - Diesel 2500 TN36AT4609 UPI",
            fileName: "pasted_notes.txt");
        Assert.True(pastedRes.Success, pastedRes.Message);
        Assert.NotNull(pastedRes.Data);
        Assert.True(pastedRes.Data.CanImportModule);

        using var badStream = new MemoryStream([1, 2, 3]);
        var badRes = await excelSvc.AnalyzeExcelAsync(
            100, 1001, false, ["FleetAdmin"],
            new FileUploadInput { FileName = "archive.exe", ContentType = "application/octet-stream", Length = 3, Stream = badStream },
            null, null, null);
        Assert.False(badRes.Success);
    }
}
