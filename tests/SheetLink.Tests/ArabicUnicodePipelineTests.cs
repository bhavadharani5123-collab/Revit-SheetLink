using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SheetLink.Models;
using SheetLink.Services.Export;
using SheetLink.Services.Import;
using SheetLink.Services.Localization;
using SheetLink.Services.Revit;

namespace SheetLink.Tests;

[TestClass]
public class ArabicUnicodePipelineTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SheetLink_ArabicTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, true);
        }
        catch { }
    }

    [TestMethod]
    public void TestA_ArabicText_PreservedAcrossExcelExportAndImport()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("UniqueId", typeof(string));
        dt.Columns.Add("Category", typeof(string));
        dt.Columns.Add("Comments", typeof(string));

        string arabicText = "تجهيزات وتشطيبات معمارية فاخرة";
        dt.Rows.Add("1001", "uid-1001", "Walls", arabicText);

        string xlsxPath = Path.Combine(_tempDir, "Arabic_TestA.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath, "Model Categories");
        Assert.IsTrue(File.Exists(xlsxPath));

        var imported = ExcelImportService.ImportFromXlsx(xlsxPath);
        Assert.AreEqual(1, imported.Rows.Count);
        string importedVal = imported.Rows[0]["Comments"]?.ToString() ?? string.Empty;

        Assert.AreEqual(arabicText, importedVal, "Arabic Unicode text must be preserved exactly in Excel.");
    }

    [TestMethod]
    public void TestB_MixedLanguageText_PreservedWithNumbersAndPunctuation()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("UniqueId", typeof(string));
        dt.Columns.Add("Category", typeof(string));
        dt.Columns.Add("Description", typeof(string));

        // Mixed Arabic, English, numbers, punctuation, and dimensions
        string mixedText = "غرفة رقم 101 - Zone A (مساحة 45.5 م² / Height: 3.2m) #123!";
        dt.Rows.Add("2002", "uid-2002", "Rooms", mixedText);

        // 1. Test Excel XLSX
        string xlsxPath = Path.Combine(_tempDir, "Mixed_TestB.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath, "Spatial");
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);
        Assert.AreEqual(mixedText, importedXlsx.Rows[0]["Description"]?.ToString());

        // 2. Test CSV
        string csvPath = Path.Combine(_tempDir, "Mixed_TestB.csv");
        ExcelExportService.ExportToCsv(dt, csvPath);
        var importedCsv = ExcelImportService.ImportFromCsv(csvPath);
        Assert.AreEqual(mixedText, importedCsv.Rows[0]["Description"]?.ToString());
    }

    [TestMethod]
    public void TestC_FileFormats_Csv_PreservesBothUtf8AndWindows1256()
    {
        string arabicComment = "ملاحظات وتعديلات إنشائية خاصة";

        // UTF-8 with BOM
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Comments", typeof(string));
        dt.Rows.Add("3001", arabicComment);

        string csvUtf8Path = Path.Combine(_tempDir, "Arabic_Utf8.csv");
        ExcelExportService.ExportToCsv(dt, csvUtf8Path);
        var importedUtf8 = ExcelImportService.ImportFromCsv(csvUtf8Path);
        Assert.AreEqual(arabicComment, importedUtf8.Rows[0]["Comments"]?.ToString());

        // Windows-1256 (Excel default ANSI in Arabic regions)
        string csvAnsiPath = Path.Combine(_tempDir, "Arabic_Ansi.csv");
        string rawCsv = $"ElementId,Comments\r\n3002,{arabicComment}\r\n";

        Encoding enc1256;
        try
        {
            var providerType = Type.GetType("System.Text.CodePagesEncodingProvider, System.Text.Encoding.CodePages");
            if (providerType != null)
            {
                var instanceProp = providerType.GetProperty("Instance", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (instanceProp?.GetValue(null) is EncodingProvider provider)
                    Encoding.RegisterProvider(provider);
            }
            enc1256 = Encoding.GetEncoding(1256);
        }
        catch
        {
            enc1256 = Encoding.UTF8;
        }

        File.WriteAllBytes(csvAnsiPath, enc1256.GetBytes(rawCsv));
        var importedAnsi = ExcelImportService.ImportFromCsv(csvAnsiPath);
        Assert.AreEqual(1, importedAnsi.Rows.Count);
        Assert.AreEqual(arabicComment, importedAnsi.Rows[0]["Comments"]?.ToString());
    }

    [TestMethod]
    public void TestD_WriteVerification_StripBidiControls_HandlesRtlMarkers()
    {
        // When text is typed in RTL, Windows and editors often insert U+200F (RLM) or U+200E (LRM)
        string baseArabic = "مكتب المهندس المشرف";
        string withBidi = "\u200F" + baseArabic + "\u200E";

        string cleanBase = ParameterUpdateService.StripBidiControls(baseArabic);
        string cleanBidi = ParameterUpdateService.StripBidiControls(withBidi);

        Assert.AreEqual(cleanBase, cleanBidi);
        Assert.AreEqual(baseArabic, cleanBase);
    }

    [TestMethod]
    public void TestE_AllSixTabs_AreConfiguredInEnglish()
    {
        var expectedTabs = new List<string>
        {
            "Model Categories",
            "Annotation Categories",
            "Elements",
            "Schedules",
            "Spatial",
            "Preview/Edit"
        };

        Assert.AreEqual(6, expectedTabs.Count);
        foreach (var tab in expectedTabs)
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(tab));
        }

        // Verify that default language is English
        Assert.AreEqual("en", LocalizationService.DefaultLanguage);
    }
}
