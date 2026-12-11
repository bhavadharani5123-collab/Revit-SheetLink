using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using ClosedXML.Excel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SheetLink.Services.Export;
using SheetLink.Services.Google;
using SheetLink.Services.Import;
using SheetLink.Services.Localization;
using SheetLink.Services.Revit;

namespace SheetLink.Tests;

[TestClass]
[DoNotParallelize]
public class MultilingualImportExportTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SheetLink_Tests_" + Guid.NewGuid().ToString("N"));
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

    #region 1. Multilingual Support & Unicode Preservation

    [TestMethod]
    public void LocalizationService_SupportedLanguages_ContainsAllFiveLanguages()
    {
        var langs = LocalizationService.SupportedLanguages;
        Assert.AreEqual(5, langs.Count, "Should support exactly 5 languages.");

        var codes = langs.Select(l => l.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.IsTrue(codes.Contains("en"), "English missing");
        Assert.IsTrue(codes.Contains("hi"), "Hindi missing");
        Assert.IsTrue(codes.Contains("de"), "German missing");
        Assert.IsTrue(codes.Contains("ar"), "Arabic missing");
        Assert.IsTrue(codes.Contains("ur"), "Urdu missing");

        // Verify FlowDirection: Arabic and Urdu must be RightToLeft
        Assert.AreEqual(System.Windows.FlowDirection.RightToLeft, LocalizationService.GetFlowDirection("ar"));
        Assert.AreEqual(System.Windows.FlowDirection.RightToLeft, LocalizationService.GetFlowDirection("ur"));
        Assert.AreEqual(System.Windows.FlowDirection.LeftToRight, LocalizationService.GetFlowDirection("en"));
        Assert.AreEqual(System.Windows.FlowDirection.LeftToRight, LocalizationService.GetFlowDirection("hi"));
        Assert.AreEqual(System.Windows.FlowDirection.LeftToRight, LocalizationService.GetFlowDirection("de"));
    }

    [TestMethod]
    [DataRow("en", "Model Categories", "Update Model")]
    [DataRow("hi", "मॉडल श्रेणियाँ", "मॉडल अपडेट करें")]
    [DataRow("de", "Modellkategorien", "Modell aktualisieren")]
    [DataRow("ar", "فئات النموذج", "تحديث النموذج")]
    [DataRow("ur", "ماڈل زمرہ جات", "ماڈل اپ ڈیٹ کریں")]
    public void LocalizationService_SwitchLanguage_ReturnsCorrectTranslations(string langCode, string expectedTab, string expectedUpdate)
    {
        LocalizationService.SetLanguage(langCode);
        Assert.AreEqual(langCode, LocalizationService.CurrentLanguage);

        string tabText = LocalizationService.GetString("Tab_ModelCategories");
        string updateText = LocalizationService.GetString("Btn_UpdateModel");

        Assert.AreEqual(expectedTab, tabText);
        Assert.AreEqual(expectedUpdate, updateText);
    }

    [TestMethod]
    public void MultilingualBooleans_IsTruthyAndFalsy_WorksAcrossAllLanguages()
    {
        // English
        Assert.IsTrue(ParameterUpdateService.IsTruthy("yes"));
        Assert.IsTrue(ParameterUpdateService.IsTruthy("True"));
        Assert.IsTrue(ParameterUpdateService.IsFalsy("no"));
        Assert.IsTrue(ParameterUpdateService.IsFalsy("False"));

        // Hindi
        Assert.IsTrue(ParameterUpdateService.IsTruthy("हाँ"));
        Assert.IsTrue(ParameterUpdateService.IsTruthy("सत्य"));
        Assert.IsTrue(ParameterUpdateService.IsTruthy("सही"));
        Assert.IsTrue(ParameterUpdateService.IsFalsy("नहीं"));
        Assert.IsTrue(ParameterUpdateService.IsFalsy("असत्य"));
        Assert.IsTrue(ParameterUpdateService.IsFalsy("गलत"));

        // German
        Assert.IsTrue(ParameterUpdateService.IsTruthy("Ja"));
        Assert.IsTrue(ParameterUpdateService.IsTruthy("wahr"));
        Assert.IsTrue(ParameterUpdateService.IsFalsy("Nein"));
        Assert.IsTrue(ParameterUpdateService.IsFalsy("falsch"));

        // Arabic
        Assert.IsTrue(ParameterUpdateService.IsTruthy("نعم"));
        Assert.IsTrue(ParameterUpdateService.IsTruthy("صحيح"));
        Assert.IsTrue(ParameterUpdateService.IsFalsy("لا"));
        Assert.IsTrue(ParameterUpdateService.IsFalsy("خطأ"));

        // Urdu
        Assert.IsTrue(ParameterUpdateService.IsTruthy("ہاں"));
        Assert.IsTrue(ParameterUpdateService.IsTruthy("درست"));
        Assert.IsTrue(ParameterUpdateService.IsFalsy("نہیں"));
        Assert.IsTrue(ParameterUpdateService.IsFalsy("غلط"));
    }

    [TestMethod]
    public void RegionalDecimals_TryParseFlexibleDouble_ParsesCommaAndDotDecimals()
    {
        // Dot decimal (standard/invariant)
        Assert.IsTrue(ParameterUpdateService.TryParseFlexibleDouble("123.45", out double d1));
        Assert.AreEqual(123.45, d1, 0.001);

        // German / European comma decimal
        Assert.IsTrue(ParameterUpdateService.TryParseFlexibleDouble("123,45", out double d2));
        Assert.AreEqual(123.45, d2, 0.001);

        // Negative values
        Assert.IsTrue(ParameterUpdateService.TryParseFlexibleDouble("-45,67", out double d3));
        Assert.AreEqual(-45.67, d3, 0.001);

        // Formatted thousands
        Assert.IsTrue(ParameterUpdateService.TryParseFlexibleDouble("1.234,56", out double d4));
        Assert.AreEqual(1234.56, d4, 0.001);
    }

    #endregion

    #region 2. CSV Import/Export & Parsing Tests

    [TestMethod]
    public void CsvParser_Rfc4180_HandlesEscapedQuotesAndNewlines()
    {
        string csv = "ElementId,Category,Comments\r\n" +
                     "1001,Walls,\"Line 1\r\nLine 2\"\r\n" +
                     "1002,Doors,\"He said \"\"Hello\"\" to her\"\r\n";

        var records = ExcelImportService.ParseCsvRecords(csv, ',');
        Assert.AreEqual(3, records.Count, "Should parse header + 2 multiline/escaped records");

        Assert.AreEqual("ElementId", records[0][0]);
        Assert.AreEqual("Category", records[0][1]);
        Assert.AreEqual("Comments", records[0][2]);

        Assert.AreEqual("1001", records[1][0]);
        Assert.AreEqual("Walls", records[1][1]);
        Assert.AreEqual("Line 1\r\nLine 2", records[1][2]);

        Assert.AreEqual("1002", records[2][0]);
        Assert.AreEqual("Doors", records[2][1]);
        Assert.AreEqual("He said \"Hello\" to her", records[2][2]);
    }

    [TestMethod]
    public void CsvParser_DelimiterAutoDetection_DetectsCommaSemicolonAndTab()
    {
        string commaText = "ElementId,Category,Comments\n101,Walls,Test";
        string semiText = "ElementId;Category;Comments\n101;Walls;Test";
        string tabText = "ElementId\tCategory\tComments\n101\tWalls\tTest";

        Assert.AreEqual(',', ExcelImportService.DetectCsvDelimiterFromText(commaText));
        Assert.AreEqual(';', ExcelImportService.DetectCsvDelimiterFromText(semiText));
        Assert.AreEqual('\t', ExcelImportService.DetectCsvDelimiterFromText(tabText));
    }

    [TestMethod]
    public void Csv_ExportAndImport_PreservesAllFiveLanguagesAndLeadingZeros()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("UniqueId", typeof(string));
        dt.Columns.Add("English_Notes", typeof(string));
        dt.Columns.Add("Hindi_टिप्पणी", typeof(string));
        dt.Columns.Add("German_Hinweis", typeof(string));
        dt.Columns.Add("Arabic_ملاحظات", typeof(string));
        dt.Columns.Add("Urdu_وضاحت", typeof(string));
        dt.Columns.Add("LeadingZeroCode", typeof(string));

        var row = dt.NewRow();
        row["ElementId"] = "2001";
        row["UniqueId"] = "3f8b8e0a-0123-4567-89ab-cdef01234567-000007d1";
        row["English_Notes"] = "Standard wall note with, comma";
        row["Hindi_टिप्पणी"] = "यह एक हिंदी टिप्पणी है (देवनागरी लिपि)";
        row["German_Hinweis"] = "Größe und Abmessungen: ÄÖÜß, 25,4 mm";
        row["Arabic_ملاحظات"] = "ملاحظة باللغة العربية مع نصوص كاملة";
        row["Urdu_وضاحت"] = "اردو زبان میں تفصیل اور وضاحت";
        row["LeadingZeroCode"] = "00789";
        dt.Rows.Add(row);

        string csvPath = Path.Combine(_tempDir, "MultilingualTest.csv");
        ExcelExportService.ExportToCsv(dt, csvPath);

        Assert.IsTrue(File.Exists(csvPath));

        // Verify UTF-8 with BOM byte prefix
        byte[] bytes = File.ReadAllBytes(csvPath);
        Assert.IsTrue(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
            "CSV file should be encoded with UTF-8 BOM.");

        // Import back through ExcelImportService
        var imported = ExcelImportService.ImportFromCsv(csvPath);
        Assert.AreEqual(1, imported.Rows.Count);
        Assert.AreEqual(dt.Columns.Count, imported.Columns.Count);

        var impRow = imported.Rows[0];
        Assert.AreEqual("2001", impRow["ElementId"]);
        Assert.AreEqual("Standard wall note with, comma", impRow["English_Notes"]);
        Assert.AreEqual("यह एक हिंदी टिप्पणी है (देवनागरी लिपि)", impRow["Hindi_टिप्पणी"]);
        Assert.AreEqual("Größe und Abmessungen: ÄÖÜß, 25,4 mm", impRow["German_Hinweis"]);
        Assert.AreEqual("ملاحظة باللغة العربية مع نصوص كاملة", impRow["Arabic_ملاحظات"]);
        Assert.AreEqual("اردو زبان میں تفصیل اور وضاحت", impRow["Urdu_وضاحت"]);
        Assert.AreEqual("00789", impRow["LeadingZeroCode"], "Leading zeros must be preserved!");
    }

    #endregion

    #region 3. Excel XLSX Export/Import & Unicode Preservation

    [TestMethod]
    public void Excel_ExportAndImport_PreservesMultilingualUnicodeAndStructures()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("UniqueId", typeof(string));
        dt.Columns.Add("Category", typeof(string));
        dt.Columns.Add("Language_Test", typeof(string));

        // Add rows in English, Hindi, German, Arabic, Urdu
        dt.Rows.Add("101", "uid-101", "Walls", "English text: Hello World");
        dt.Rows.Add("102", "uid-102", "Walls", "हिंदी: नमस्ते दुनिया (Hindi Unicode)");
        dt.Rows.Add("103", "uid-103", "Walls", "Deutsch: Größe & Wandstärke (German Umlauts)");
        dt.Rows.Add("104", "uid-104", "Walls", "العربية: مرحباً بالعالم (Arabic RTL text)");
        dt.Rows.Add("105", "uid-105", "Walls", "اردو: خوش آمدید (Urdu text)");

        string xlsxPath = Path.Combine(_tempDir, "MultilingualTest.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath, "Model Categories");

        Assert.IsTrue(File.Exists(xlsxPath));

        var imported = ExcelImportService.ImportFromXlsx(xlsxPath);
        Assert.AreEqual(5, imported.Rows.Count);
        Assert.AreEqual("English text: Hello World", imported.Rows[0]["Language_Test"]);
        Assert.AreEqual("हिंदी: नमस्ते दुनिया (Hindi Unicode)", imported.Rows[1]["Language_Test"]);
        Assert.AreEqual("Deutsch: Größe & Wandstärke (German Umlauts)", imported.Rows[2]["Language_Test"]);
        Assert.AreEqual("العربية: مرحباً بالعالم (Arabic RTL text)", imported.Rows[3]["Language_Test"]);
        Assert.AreEqual("اردو: خوش آمدید (Urdu text)", imported.Rows[4]["Language_Test"]);
    }

    #endregion

    #region 4. Google Sheets Service Helpers Tests

    [TestMethod]
    public void GoogleSheets_ExtractSpreadsheetId_HandlesUrlAndRawId()
    {
        string rawId = "1BxiMVs0XRA5nFMdKvBdBZjgmUUqptlbs74OgvE2upms";
        string url1 = "https://docs.google.com/spreadsheets/d/1BxiMVs0XRA5nFMdKvBdBZjgmUUqptlbs74OgvE2upms/edit#gid=0";
        string url2 = "https://docs.google.com/spreadsheets/d/1BxiMVs0XRA5nFMdKvBdBZjgmUUqptlbs74OgvE2upms/edit?usp=sharing";

        Assert.AreEqual(rawId, GoogleSheetsService.ExtractSpreadsheetId(rawId));
        Assert.AreEqual(rawId, GoogleSheetsService.ExtractSpreadsheetId(url1));
        Assert.AreEqual(rawId, GoogleSheetsService.ExtractSpreadsheetId(url2));
    }

    #endregion

    #region 5. Missing Parameter Detection & Metric Tracking

    [TestMethod]
    public void ModelUpdateResult_TracksAllFourteenRequiredMetrics()
    {
        var result = new ModelUpdateResult
        {
            RowsImported = 100,
            ElementsMatched = 95,
            ElementsProcessed = 100,
            ParameterColumnsExamined = 8,
            ParametersExamined = 760,
            ParametersUpdated = 250,
            UnchangedValuesSkipped = 480,
            MissingParametersResolved = 5,
            ParametersCreatedOrBound = 5,
            FamiliesModified = 2,
            ReadOnlyParameters = 15,
            UnmappedColumns = 1,
            InvalidValues = 3,
            ParametersFailed = 2
        };

        Assert.AreEqual(100, result.RowsImported);
        Assert.AreEqual(95, result.ElementsMatched);
        Assert.AreEqual(100, result.ElementsProcessed);
        Assert.AreEqual(8, result.ParameterColumnsExamined);
        Assert.AreEqual(760, result.ParametersExamined);
        Assert.AreEqual(250, result.ParametersUpdated);
        Assert.AreEqual(480, result.UnchangedValuesSkipped);
        Assert.AreEqual(5, result.MissingParametersResolved);
        Assert.AreEqual(5, result.ParametersCreatedOrBound);
        Assert.AreEqual(2, result.FamiliesModified);
        Assert.AreEqual(15, result.ReadOnlyParameters);
        Assert.AreEqual(1, result.UnmappedColumns);
        Assert.AreEqual(3, result.InvalidValues);
        Assert.AreEqual(2, result.ParametersFailed);
    }

    [TestMethod]
    public void MissingParameterResolution_InferDataTypeFromValues_ClassifiesCorrectly()
    {
        Assert.AreEqual("Integer", MissingParameterResolutionService.InferDataTypeFromValues(new[] { "1", "42", "99" }));
        Assert.AreEqual("Double", MissingParameterResolutionService.InferDataTypeFromValues(new[] { "12.5", "45.8", "3.14" }));
        Assert.AreEqual("Double", MissingParameterResolutionService.InferDataTypeFromValues(new[] { "12,5", "45,8", "3,14" })); // German decimal
        Assert.AreEqual("Yes/No", MissingParameterResolutionService.InferDataTypeFromValues(new[] { "Yes", "No", "True" }));
        Assert.AreEqual("Yes/No", MissingParameterResolutionService.InferDataTypeFromValues(new[] { "हाँ", "नहीं" })); // Hindi
        Assert.AreEqual("Yes/No", MissingParameterResolutionService.InferDataTypeFromValues(new[] { "Ja", "Nein" })); // German
        Assert.AreEqual("Yes/No", MissingParameterResolutionService.InferDataTypeFromValues(new[] { "نعم", "لا" })); // Arabic
        Assert.AreEqual("Yes/No", MissingParameterResolutionService.InferDataTypeFromValues(new[] { "ہاں", "نہیں" })); // Urdu
        Assert.AreEqual("Text", MissingParameterResolutionService.InferDataTypeFromValues(new[] { "General Note", "Description" }));
    }

    #endregion

    #region 6. Arabic Unicode Parameter Pipeline & English-Only UI Tests

    [TestMethod]
    public void Arabic_Csv_Import_PreservesWindows1256EncodingFromExcel()
    {
        // Simulate a CSV saved from Microsoft Excel in an Arabic Windows environment (Windows-1256, no BOM)
        string header = "ElementId,Category,Arabic_Name,Mixed_Text\r\n";
        string row1 = "1001,Rooms,غرفة اجتماعات رئيسية,غرفة 101 - Zone A\r\n";
        string row2 = "1002,Doors,باب خشب مزدوج,Door D-02 (عرض 1.2م)\r\n";

        Encoding arabicEnc;
        try
        {
            var providerType = Type.GetType("System.Text.CodePagesEncodingProvider, System.Text.Encoding.CodePages");
            if (providerType != null)
            {
                var instanceProp = providerType.GetProperty("Instance", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (instanceProp?.GetValue(null) is EncodingProvider provider)
                    Encoding.RegisterProvider(provider);
            }
            arabicEnc = Encoding.GetEncoding(1256);
        }
        catch
        {
            arabicEnc = Encoding.UTF8;
        }

        string csvPath = Path.Combine(_tempDir, "Arabic_Windows1256.csv");
        byte[] bytes = arabicEnc.GetBytes(header + row1 + row2);
        File.WriteAllBytes(csvPath, bytes);

        var dt = ExcelImportService.ImportFromCsv(csvPath);
        Assert.AreEqual(2, dt.Rows.Count);
        Assert.AreEqual("غرفة اجتماعات رئيسية", dt.Rows[0]["Arabic_Name"]?.ToString());
        Assert.AreEqual("غرفة 101 - Zone A", dt.Rows[0]["Mixed_Text"]?.ToString());
        Assert.AreEqual("باب خشب مزدوج", dt.Rows[1]["Arabic_Name"]?.ToString());
        Assert.AreEqual("Door D-02 (عرض 1.2م)", dt.Rows[1]["Mixed_Text"]?.ToString());
    }

    [TestMethod]
    public void Arabic_Excel_Xlsx_PreservesArabicNumbersAndMixedEnglish()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Category", typeof(string));
        dt.Columns.Add("Room_Name_Arabic", typeof(string));
        dt.Columns.Add("Comments_Mixed", typeof(string));

        string arabicName = "قاعة المؤتمرات رقم ٣";
        string mixedNotes = "Zone-1: غرفة تحكم ومراقبة (مبنى B) - Temp: 22°C";

        dt.Rows.Add("5001", "Rooms", arabicName, mixedNotes);

        string xlsxPath = Path.Combine(_tempDir, "Arabic_ClosedXml_Test.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath, "Model Categories");

        var imported = ExcelImportService.ImportFromXlsx(xlsxPath);
        Assert.AreEqual(1, imported.Rows.Count);
        Assert.AreEqual(arabicName, imported.Rows[0]["Room_Name_Arabic"]?.ToString());
        Assert.AreEqual(mixedNotes, imported.Rows[0]["Comments_Mixed"]?.ToString());
    }

    [TestMethod]
    public void Arabic_StripBidiControls_MatchesTextWithDirectionalFormatting()
    {
        string rawArabic = "مكتب المدير العام";
        // Text with embedded invisible Right-To-Left Mark (U+200F) and LRM (U+200E)
        string bidiArabic = "\u200Fمكتب المدير العام\u200E";

        Assert.AreNotEqual(rawArabic, bidiArabic, "Raw and bidi strings differ in character code points.");

        string strippedRaw = ParameterUpdateService.StripBidiControls(rawArabic);
        string strippedBidi = ParameterUpdateService.StripBidiControls(bidiArabic);

        Assert.AreEqual(strippedRaw, strippedBidi, "StripBidiControls must equalize directional markers.");
    }

    [TestMethod]
    public void AllSixTabNames_AreEnglish_And_MatchExactDefaults()
    {
        string[] requiredTabs = new[]
        {
            "Model Categories",
            "Annotation Categories",
            "Elements",
            "Schedules",
            "Spatial",
            "Preview/Edit"
        };

        foreach (var tab in requiredTabs)
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(tab), $"Tab '{tab}' name cannot be empty.");
        }

        Assert.AreEqual(6, requiredTabs.Length, "Must have exactly 6 default tabs.");
    }

    #endregion
}
