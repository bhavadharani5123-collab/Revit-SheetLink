using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;

namespace SheetLink.Services.Localization;

public class LanguageItem
{
    public string Code { get; set; } = string.Empty;
    public string NativeName { get; set; } = string.Empty;
    public string EnglishName { get; set; } = string.Empty;
    public FlowDirection FlowDirection { get; set; } = FlowDirection.LeftToRight;

    public string DisplayName => $"{NativeName} ({EnglishName})";

    public override string ToString() => DisplayName;
}

public static class LocalizationService
{
    public const string DefaultLanguage = "en";

    public static readonly List<LanguageItem> SupportedLanguages = new()
    {
        new LanguageItem { Code = "en", NativeName = "English", EnglishName = "English", FlowDirection = FlowDirection.LeftToRight },
        new LanguageItem { Code = "hi", NativeName = "हिंदी", EnglishName = "Hindi", FlowDirection = FlowDirection.LeftToRight },
        new LanguageItem { Code = "de", NativeName = "Deutsch", EnglishName = "German", FlowDirection = FlowDirection.LeftToRight },
        new LanguageItem { Code = "ar", NativeName = "العربية", EnglishName = "Arabic", FlowDirection = FlowDirection.RightToLeft },
        new LanguageItem { Code = "ur", NativeName = "اردو", EnglishName = "Urdu", FlowDirection = FlowDirection.RightToLeft }
    };

    private static string _currentLanguage = DefaultLanguage;

    public static string CurrentLanguage
    {
        get => _currentLanguage;
        set => SetLanguage(value);
    }

    public static FlowDirection CurrentFlowDirection => GetFlowDirection(_currentLanguage);

    public static event Action? LanguageChanged;

    public static FlowDirection GetFlowDirection(string langCode)
    {
        if (string.Equals(langCode, "ar", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(langCode, "ur", StringComparison.OrdinalIgnoreCase))
        {
            return FlowDirection.RightToLeft;
        }
        return FlowDirection.LeftToRight;
    }

    public static void SetLanguage(string langCode)
    {
        if (string.IsNullOrWhiteSpace(langCode))
            langCode = DefaultLanguage;

        langCode = langCode.ToLowerInvariant().Trim();
        if (langCode.Contains("-"))
            langCode = langCode.Split('-')[0];

        if (!Translations.ContainsKey(langCode))
            langCode = DefaultLanguage;

        _currentLanguage = langCode;

        try
        {
            var culture = new CultureInfo(langCode switch
            {
                "hi" => "hi-IN",
                "de" => "de-DE",
                "ar" => "ar-SA",
                "ur" => "ur-PK",
                _ => "en-US"
            });
            CultureInfo.CurrentUICulture = culture;
        }
        catch { }

        // Update WPF application dynamic resources
        UpdateApplicationResources();

        LanguageChanged?.Invoke();
    }

    public static string GetString(string key, string? defaultText = null)
    {
        if (Translations.TryGetValue(_currentLanguage, out var dict) && dict.TryGetValue(key, out var text))
        {
            return text;
        }

        if (Translations.TryGetValue(DefaultLanguage, out var enDict) && enDict.TryGetValue(key, out var enText))
        {
            return enText;
        }

        return defaultText ?? key;
    }

    public static void UpdateApplicationResources()
    {
        try
        {
            var app = System.Windows.Application.Current;
            if (app == null) return;

            var dict = Translations.TryGetValue(_currentLanguage, out var currentDict)
                ? currentDict
                : Translations[DefaultLanguage];

            foreach (var kvp in dict)
            {
                app.Resources[$"Loc_{kvp.Key}"] = kvp.Value;
            }

            app.Resources["Loc_CurrentFlowDirection"] = CurrentFlowDirection;
        }
        catch { }
    }

    private static readonly Dictionary<string, Dictionary<string, string>> Translations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = new Dictionary<string, string>
        {
            // Tabs
            ["Tab_ModelCategories"] = "Model Categories",
            ["Tab_AnnotationCategories"] = "Annotation Categories",
            ["Tab_Elements"] = "Elements",
            ["Tab_Schedules"] = "Schedules",
            ["Tab_Spatial"] = "Spatial",
            ["Tab_PreviewEdit"] = "Preview/Edit",
            ["Tab_Settings"] = "Settings",

            // Actions & Buttons
            ["Btn_Export"] = "Export",
            ["Btn_Import"] = "Import",
            ["Btn_UpdateModel"] = "Update Model",
            ["Btn_Preview"] = "Preview",
            ["Btn_ResetValues"] = "Reset Values",
            ["Btn_IsolateSelection"] = "Isolate Selection",
            ["Btn_Refresh"] = "Refresh",
            ["Btn_ExportExcel"] = "Export to Excel (.xlsx)",
            ["Btn_ExportGoogleSheets"] = "Export to Google Sheets",
            ["Btn_ExportCsv"] = "Export to CSV (.csv)",
            ["Btn_ExportSettings"] = "Export / Google Settings",
            ["Btn_ImportExcel"] = "Import from Excel (.xlsx)",
            ["Btn_ImportGoogleSheets"] = "Import from Google Sheets",
            ["Btn_ImportCsv"] = "Import from CSV (.csv)",
            ["Btn_ImportSettings"] = "Configure Google Credentials",
            ["Btn_Add"] = "Add",
            ["Btn_Remove"] = "Remove",
            ["Btn_Top"] = "Top",
            ["Btn_Up"] = "Up",
            ["Btn_Down"] = "Down",
            ["Btn_Bottom"] = "Bottom",
            ["Btn_ResetOrder"] = "Reset Order",
            ["Btn_Close"] = "Close",
            ["Btn_Cancel"] = "Cancel",
            ["Btn_Skip"] = "Skip",
            ["Btn_Confirm"] = "Confirm",
            ["Btn_CreateAndUpdate"] = "Create & Update Model",
            ["Btn_SkipMissing"] = "Skip Missing Parameters",

            // UI Headers & Labels
            ["Lbl_Categories"] = "Categories",
            ["Lbl_Parameters"] = "Parameters",
            ["Lbl_SelectedParameters"] = "Selected Parameters",
            ["Lbl_SearchCategories"] = "Search categories...",
            ["Lbl_SearchParameters"] = "Search parameters...",
            ["Lbl_Language"] = "Language:",
            ["Lbl_Settings"] = "Settings",
            ["Lbl_GoogleSpreadsheetId"] = "Google Spreadsheet ID:",
            ["Lbl_GoogleWorksheetName"] = "Google Worksheet Name:",
            ["Lbl_GoogleCredentials"] = "Google Credentials File (.json):",
            ["Lbl_Browse"] = "Browse...",
            ["Lbl_DefaultExportFormat"] = "Default Export Format:",
            ["Lbl_SaveSettings"] = "Save Settings",
            ["Lbl_MissingParametersTitle"] = "Missing Parameters Review & Resolution",
            ["Lbl_MissingParametersDesc"] = "The imported file contains parameter columns that are missing on target Revit elements or families. Review the proposed creation method and data type, then choose whether to create them before updating the model.",
            ["Lbl_ParameterName"] = "Parameter Name",
            ["Lbl_Category"] = "Category",
            ["Lbl_Family"] = "Family",
            ["Lbl_ElementId"] = "Element ID",
            ["Lbl_Scope"] = "Scope",
            ["Lbl_Availability"] = "Availability",
            ["Lbl_ProposedMethod"] = "Proposed Creation Method",
            ["Lbl_DataType"] = "Data Type",
            ["Lbl_ExpectedAction"] = "Expected Action",
            ["Lbl_StrategyProject"] = "Project Parameter",
            ["Lbl_StrategyFamily"] = "Family Parameter",
            ["Lbl_StrategySkip"] = "Skip",
            ["Lbl_Instance"] = "Instance",
            ["Lbl_Type"] = "Type",

            // Status & Messages
            ["Msg_Ready"] = "Ready",
            ["Msg_ImportSuccess"] = "Imported {0} rows from {1}.",
            ["Msg_ExportSuccess"] = "Successfully exported {0} records to {1}.",
            ["Msg_UpdatingModel"] = "Updating Revit model parameters...",
            ["Msg_UpdateSuccess"] = "Update completed in {0}s.",
            ["Msg_NoChanges"] = "No changes needed (all values up-to-date).",
            ["Msg_MissingParamCreated"] = "{0} parameter(s) created or bound.",
            ["Msg_GoogleConfigMissing"] = "Google Spreadsheet ID or Credentials are not configured. Please check Settings."
        },

        ["hi"] = new Dictionary<string, string>
        {
            // Tabs
            ["Tab_ModelCategories"] = "मॉडल श्रेणियाँ",
            ["Tab_AnnotationCategories"] = "एनोटेशन श्रेणियाँ",
            ["Tab_Elements"] = "तत्व (Elements)",
            ["Tab_Schedules"] = "अनुसूचियाँ (Schedules)",
            ["Tab_Spatial"] = "स्थानिक (Spatial)",
            ["Tab_PreviewEdit"] = "पूर्वावलोकन / संपादन",
            ["Tab_Settings"] = "सेटिंग्स",

            // Actions & Buttons
            ["Btn_Export"] = "निर्यात करें (Export)",
            ["Btn_Import"] = "आयात करें (Import)",
            ["Btn_UpdateModel"] = "मॉडल अपडेट करें",
            ["Btn_Preview"] = "पूर्वावलोकन",
            ["Btn_ResetValues"] = "मान रीसेट करें",
            ["Btn_IsolateSelection"] = "चयन अलग करें",
            ["Btn_Refresh"] = "ताज़ा करें",
            ["Btn_ExportExcel"] = "एक्सेल में निर्यात करें (.xlsx)",
            ["Btn_ExportGoogleSheets"] = "गूगल शीट्स में निर्यात करें",
            ["Btn_ExportCsv"] = "सीएसवी में निर्यात करें (.csv)",
            ["Btn_ExportSettings"] = "गूगल शीट्स सेटिंग्स",
            ["Btn_ImportExcel"] = "एक्सेल से आयात करें (.xlsx)",
            ["Btn_ImportGoogleSheets"] = "गूगल शीट्स से आयात करें",
            ["Btn_ImportCsv"] = "सीएसवी से आयात करें (.csv)",
            ["Btn_ImportSettings"] = "गूगल क्रेडेंशियल्स कॉन्फ़िगर करें",
            ["Btn_Add"] = "जोड़ें",
            ["Btn_Remove"] = "हटाएं",
            ["Btn_Top"] = "शीर्ष",
            ["Btn_Up"] = "ऊपर",
            ["Btn_Down"] = "नीचे",
            ["Btn_Bottom"] = "तल",
            ["Btn_ResetOrder"] = "क्रम रीसेट करें",
            ["Btn_Close"] = "बंद करें",
            ["Btn_Cancel"] = "रद्द करें",
            ["Btn_Skip"] = "छोड़ें",
            ["Btn_Confirm"] = "पुष्टि करें",
            ["Btn_CreateAndUpdate"] = "बनाएं और मॉडल अपडेट करें",
            ["Btn_SkipMissing"] = "अनुपलब्ध पैरामीटर छोड़ें",

            // UI Headers & Labels
            ["Lbl_Categories"] = "श्रेणियाँ",
            ["Lbl_Parameters"] = "पैरामीटर",
            ["Lbl_SelectedParameters"] = "चयनित पैरामीटर",
            ["Lbl_SearchCategories"] = "श्रेणियाँ खोजें...",
            ["Lbl_SearchParameters"] = "पैरामीटर खोजें...",
            ["Lbl_Language"] = "भाषा (Language):",
            ["Lbl_Settings"] = "सेटिंग्स",
            ["Lbl_GoogleSpreadsheetId"] = "गूगल स्प्रेडशीट आईडी:",
            ["Lbl_GoogleWorksheetName"] = "गूगल वर्कशीट का नाम:",
            ["Lbl_GoogleCredentials"] = "गूगल क्रेडेंशियल्स फ़ाइल (.json):",
            ["Lbl_Browse"] = "ब्राउज़ करें...",
            ["Lbl_DefaultExportFormat"] = "डिफ़ॉल्ट निर्यात प्रारूप:",
            ["Lbl_SaveSettings"] = "सेटिंग्स सहेजें",
            ["Lbl_MissingParametersTitle"] = "अनुपलब्ध पैरामीटर समीक्षा और समाधान",
            ["Lbl_MissingParametersDesc"] = "आयात की गई फ़ाइल में ऐसे पैरामीटर कॉलम हैं जो लक्षित रेविट तत्वों या परिवारों में उपलब्ध नहीं हैं। प्रस्तावित निर्माण विधि और डेटा प्रकार की समीक्षा करें, फिर मॉडल अपडेट करने से पहले उन्हें बनाना चुनें।",
            ["Lbl_ParameterName"] = "पैरामीटर का नाम",
            ["Lbl_Category"] = "श्रेणी",
            ["Lbl_Family"] = "परिवार (Family)",
            ["Lbl_ElementId"] = "एलिमेंट आईडी",
            ["Lbl_Scope"] = "स्कोप",
            ["Lbl_Availability"] = "उपलब्धता",
            ["Lbl_ProposedMethod"] = "प्रस्तावित निर्माण विधि",
            ["Lbl_DataType"] = "डेटा प्रकार",
            ["Lbl_ExpectedAction"] = "अपेक्षित कार्रवाई",
            ["Lbl_StrategyProject"] = "प्रोजेक्ट पैरामीटर",
            ["Lbl_StrategyFamily"] = "परिवार पैरामीटर",
            ["Lbl_StrategySkip"] = "छोड़ें",
            ["Lbl_Instance"] = "इंस्टेंस (Instance)",
            ["Lbl_Type"] = "टाइप (Type)",

            // Status & Messages
            ["Msg_Ready"] = "तैयार",
            ["Msg_ImportSuccess"] = "{1} से {0} पंक्तियाँ आयात की गईं।",
            ["Msg_ExportSuccess"] = "{1} में सफलतापूर्वक {0} रिकॉर्ड निर्यात किए गए।",
            ["Msg_UpdatingModel"] = "रेविट मॉडल पैरामीटर अपडेट किए जा रहे हैं...",
            ["Msg_UpdateSuccess"] = "{0} सेकंड में अपडेट पूरा हुआ।",
            ["Msg_NoChanges"] = "किसी बदलाव की आवश्यकता नहीं है (सभी मान अद्यतित हैं)।",
            ["Msg_MissingParamCreated"] = "{0} पैरामीटर बनाए या जोड़े गए।",
            ["Msg_GoogleConfigMissing"] = "गूगल स्प्रेडशीट आईडी या क्रेडेंशियल्स कॉन्फ़िगर नहीं हैं। कृपया सेटिंग्स जांचें।"
        },

        ["de"] = new Dictionary<string, string>
        {
            // Tabs
            ["Tab_ModelCategories"] = "Modellkategorien",
            ["Tab_AnnotationCategories"] = "Beschriftungskategorien",
            ["Tab_Elements"] = "Elemente",
            ["Tab_Schedules"] = "Bauteillisten",
            ["Tab_Spatial"] = "Räumlich",
            ["Tab_PreviewEdit"] = "Vorschau / Bearbeiten",
            ["Tab_Settings"] = "Einstellungen",

            // Actions & Buttons
            ["Btn_Export"] = "Exportieren",
            ["Btn_Import"] = "Importieren",
            ["Btn_UpdateModel"] = "Modell aktualisieren",
            ["Btn_Preview"] = "Vorschau",
            ["Btn_ResetValues"] = "Werte zurücksetzen",
            ["Btn_IsolateSelection"] = "Auswahl isolieren",
            ["Btn_Refresh"] = "Aktualisieren",
            ["Btn_ExportExcel"] = "Nach Excel exportieren (.xlsx)",
            ["Btn_ExportGoogleSheets"] = "Nach Google Sheets exportieren",
            ["Btn_ExportCsv"] = "Nach CSV exportieren (.csv)",
            ["Btn_ExportSettings"] = "Google Sheets-Einstellungen",
            ["Btn_ImportExcel"] = "Aus Excel importieren (.xlsx)",
            ["Btn_ImportGoogleSheets"] = "Aus Google Sheets importieren",
            ["Btn_ImportCsv"] = "Aus CSV importieren (.csv)",
            ["Btn_ImportSettings"] = "Google-Anmeldedaten konfigurieren",
            ["Btn_Add"] = "Hinzufügen",
            ["Btn_Remove"] = "Entfernen",
            ["Btn_Top"] = "Nach oben",
            ["Btn_Up"] = "Auf",
            ["Btn_Down"] = "Ab",
            ["Btn_Bottom"] = "Nach unten",
            ["Btn_ResetOrder"] = "Reihenfolge zurücksetzen",
            ["Btn_Close"] = "Schließen",
            ["Btn_Cancel"] = "Abbrechen",
            ["Btn_Skip"] = "Überspringen",
            ["Btn_Confirm"] = "Bestätigen",
            ["Btn_CreateAndUpdate"] = "Erstellen & Modell aktualisieren",
            ["Btn_SkipMissing"] = "Fehlende Parameter überspringen",

            // UI Headers & Labels
            ["Lbl_Categories"] = "Kategorien",
            ["Lbl_Parameters"] = "Parameter",
            ["Lbl_SelectedParameters"] = "Ausgewählte Parameter",
            ["Lbl_SearchCategories"] = "Kategorien suchen...",
            ["Lbl_SearchParameters"] = "Parameter suchen...",
            ["Lbl_Language"] = "Sprache:",
            ["Lbl_Settings"] = "Einstellungen",
            ["Lbl_GoogleSpreadsheetId"] = "Google Spreadsheet-ID:",
            ["Lbl_GoogleWorksheetName"] = "Google Tabellenblattname:",
            ["Lbl_GoogleCredentials"] = "Google Anmeldedatei (.json):",
            ["Lbl_Browse"] = "Durchsuchen...",
            ["Lbl_DefaultExportFormat"] = "Standard-Exportformat:",
            ["Lbl_SaveSettings"] = "Einstellungen speichern",
            ["Lbl_MissingParametersTitle"] = "Fehlende Parameter prüfen & auflösen",
            ["Lbl_MissingParametersDesc"] = "Die importierte Datei enthält Parameterspalten, die auf den Zielelementen oder Familien in Revit fehlen. Überprüfen Sie die vorgeschlagene Methode und den Datentyp vor der Modellaktualisierung.",
            ["Lbl_ParameterName"] = "Parametername",
            ["Lbl_Category"] = "Kategorie",
            ["Lbl_Family"] = "Familie",
            ["Lbl_ElementId"] = "Element-ID",
            ["Lbl_Scope"] = "Geltungsbereich",
            ["Lbl_Availability"] = "Verfügbarkeit",
            ["Lbl_ProposedMethod"] = "Vorgeschlagene Methode",
            ["Lbl_DataType"] = "Datentyp",
            ["Lbl_ExpectedAction"] = "Erwartete Aktion",
            ["Lbl_StrategyProject"] = "Projektparameter",
            ["Lbl_StrategyFamily"] = "Familienparameter",
            ["Lbl_StrategySkip"] = "Überspringen",
            ["Lbl_Instance"] = "Exemplar",
            ["Lbl_Type"] = "Typ",

            // Status & Messages
            ["Msg_Ready"] = "Bereit",
            ["Msg_ImportSuccess"] = "{0} Zeilen aus {1} importiert.",
            ["Msg_ExportSuccess"] = "{0} Datensätze erfolgreich nach {1} exportiert.",
            ["Msg_UpdatingModel"] = "Revit-Modellparameter werden aktualisiert...",
            ["Msg_UpdateSuccess"] = "Aktualisierung in {0}s abgeschlossen.",
            ["Msg_NoChanges"] = "Keine Änderungen erforderlich (alle Werte aktuell).",
            ["Msg_MissingParamCreated"] = "{0} Parameter erstellt oder gebunden.",
            ["Msg_GoogleConfigMissing"] = "Google Spreadsheet-ID oder Anmeldedaten nicht konfiguriert. Bitte Einstellungen prüfen."
        },

        ["ar"] = new Dictionary<string, string>
        {
            // Tabs
            ["Tab_ModelCategories"] = "فئات النموذج",
            ["Tab_AnnotationCategories"] = "فئات التعليقات التوضيحية",
            ["Tab_Elements"] = "العناصر",
            ["Tab_Schedules"] = "الجداول الزمنية",
            ["Tab_Spatial"] = "المكاني",
            ["Tab_PreviewEdit"] = "معاينة / تعديل",
            ["Tab_Settings"] = "الإعدادات",

            // Actions & Buttons
            ["Btn_Export"] = "تصدير",
            ["Btn_Import"] = "استيراد",
            ["Btn_UpdateModel"] = "تحديث النموذج",
            ["Btn_Preview"] = "معاينة",
            ["Btn_ResetValues"] = "إعادة تعيين القيم",
            ["Btn_IsolateSelection"] = "عزل التحديد",
            ["Btn_Refresh"] = "تحديث",
            ["Btn_ExportExcel"] = "تصدير إلى إكسيل (.xlsx)",
            ["Btn_ExportGoogleSheets"] = "تصدير إلى جداول بيانات جوجل",
            ["Btn_ExportCsv"] = "تصدير إلى CSV (.csv)",
            ["Btn_ExportSettings"] = "إعدادات جداول بيانات جوجل",
            ["Btn_ImportExcel"] = "استيراد من إكسيل (.xlsx)",
            ["Btn_ImportGoogleSheets"] = "استيراد من جداول بيانات جوجل",
            ["Btn_ImportCsv"] = "استيراد من CSV (.csv)",
            ["Btn_ImportSettings"] = "تكوين بيانات اعتماد جوجل",
            ["Btn_Add"] = "إضافة",
            ["Btn_Remove"] = "إزالة",
            ["Btn_Top"] = "الأعلى",
            ["Btn_Up"] = "فوق",
            ["Btn_Down"] = "تحت",
            ["Btn_Bottom"] = "الأسفل",
            ["Btn_ResetOrder"] = "إعادة تعيين الترتيب",
            ["Btn_Close"] = "إغلاق",
            ["Btn_Cancel"] = "إلغاء",
            ["Btn_Skip"] = "تخطي",
            ["Btn_Confirm"] = "تأكيد",
            ["Btn_CreateAndUpdate"] = "إنشاء وتحديث النموذج",
            ["Btn_SkipMissing"] = "تخطي المعلمات المفقودة",

            // UI Headers & Labels
            ["Lbl_Categories"] = "الفئات",
            ["Lbl_Parameters"] = "المعلمات",
            ["Lbl_SelectedParameters"] = "المعلمات المحددة",
            ["Lbl_SearchCategories"] = "البحث في الفئات...",
            ["Lbl_SearchParameters"] = "البحث في المعلمات...",
            ["Lbl_Language"] = "اللغة:",
            ["Lbl_Settings"] = "الإعدادات",
            ["Lbl_GoogleSpreadsheetId"] = "معرف جدول بيانات جوجل:",
            ["Lbl_GoogleWorksheetName"] = "اسم ورقة العمل:",
            ["Lbl_GoogleCredentials"] = "ملف اعتماد جوجل (.json):",
            ["Lbl_Browse"] = "استعراض...",
            ["Lbl_DefaultExportFormat"] = "تنسيق التصدير الافتراضي:",
            ["Lbl_SaveSettings"] = "حفظ الإعدادات",
            ["Lbl_MissingParametersTitle"] = "مراجعة وحل المعلمات المفقودة",
            ["Lbl_MissingParametersDesc"] = "يحتوي الملف المستورد على أعمدة معلمات مفقودة في عناصر ريفيت أو العائلات المستهدفة. راجع طريقة الإنشاء ونوع البيانات قبل التحديث.",
            ["Lbl_ParameterName"] = "اسم المعلمة",
            ["Lbl_Category"] = "الفئة",
            ["Lbl_Family"] = "العائلة",
            ["Lbl_ElementId"] = "معرف العنصر",
            ["Lbl_Scope"] = "النطاق",
            ["Lbl_Availability"] = "التوافر",
            ["Lbl_ProposedMethod"] = "طريقة الإنشاء المقترحة",
            ["Lbl_DataType"] = "نوع البيانات",
            ["Lbl_ExpectedAction"] = "الإجراء المتوقع",
            ["Lbl_StrategyProject"] = "معلمة المشروع",
            ["Lbl_StrategyFamily"] = "معلمة العائلة",
            ["Lbl_StrategySkip"] = "تخطي",
            ["Lbl_Instance"] = "مثيل (Instance)",
            ["Lbl_Type"] = "نوع (Type)",

            // Status & Messages
            ["Msg_Ready"] = "جاهز",
            ["Msg_ImportSuccess"] = "تم استيراد {0} صفاً من {1}.",
            ["Msg_ExportSuccess"] = "تم تصدير {0} سجلاً بنجاح إلى {1}.",
            ["Msg_UpdatingModel"] = "جارٍ تحديث معلمات نموذج ريفيت...",
            ["Msg_UpdateSuccess"] = "اكتمل التحديث في {0} ثانية.",
            ["Msg_NoChanges"] = "لا توجد تغييرات مطلوبة (جميع القيم محدثة).",
            ["Msg_MissingParamCreated"] = "تم إنشاء أو ربط {0} معلمة.",
            ["Msg_GoogleConfigMissing"] = "لم يتم تكوين معرف جدول بيانات جوجل أو بيانات الاعتماد. يرجى التحقق من الإعدادات."
        },

        ["ur"] = new Dictionary<string, string>
        {
            // Tabs
            ["Tab_ModelCategories"] = "ماڈل زمرہ جات",
            ["Tab_AnnotationCategories"] = "تشریحی زمرہ جات",
            ["Tab_Elements"] = "عناصر (Elements)",
            ["Tab_Schedules"] = "شیڈولز",
            ["Tab_Spatial"] = "مکانی (Spatial)",
            ["Tab_PreviewEdit"] = "پیش نظارہ / ترمیم",
            ["Tab_Settings"] = "ترتیبات",

            // Actions & Buttons
            ["Btn_Export"] = "برآمد کریں (Export)",
            ["Btn_Import"] = "درآمد کریں (Import)",
            ["Btn_UpdateModel"] = "ماڈل اپ ڈیٹ کریں",
            ["Btn_Preview"] = "پیش نظارہ",
            ["Btn_ResetValues"] = "قیمتیں ری سیٹ کریں",
            ["Btn_IsolateSelection"] = "انتخاب الگ کریں",
            ["Btn_Refresh"] = "تازہ کریں",
            ["Btn_ExportExcel"] = "ایکسل میں برآمد کریں (.xlsx)",
            ["Btn_ExportGoogleSheets"] = "گوگل شیٹس میں برآمد کریں",
            ["Btn_ExportCsv"] = "سی ایس وی میں برآمد کریں (.csv)",
            ["Btn_ExportSettings"] = "گوگل شیٹس کی ترتیبات",
            ["Btn_ImportExcel"] = "ایکسل سے درآمد کریں (.xlsx)",
            ["Btn_ImportGoogleSheets"] = "گوگل شیٹس سے درآمد کریں",
            ["Btn_ImportCsv"] = "سی ایس وی سے درآمد کریں (.csv)",
            ["Btn_ImportSettings"] = "گوگل اسناد کی ترتیب",
            ["Btn_Add"] = "شامل کریں",
            ["Btn_Remove"] = "ہٹائیں",
            ["Btn_Top"] = "سب سے اوپر",
            ["Btn_Up"] = "اوپر",
            ["Btn_Down"] = "نیچے",
            ["Btn_Bottom"] = "سب سے نیچے",
            ["Btn_ResetOrder"] = "ترتیب ری سیٹ کریں",
            ["Btn_Close"] = "بند کریں",
            ["Btn_Cancel"] = "منسوخ کریں",
            ["Btn_Skip"] = "چھوڑ دیں",
            ["Btn_Confirm"] = "تصدیق کریں",
            ["Btn_CreateAndUpdate"] = "بنائیں اور ماڈل اپ ڈیٹ کریں",
            ["Btn_SkipMissing"] = "غائب پیرامیٹرز چھوڑیں",

            // UI Headers & Labels
            ["Lbl_Categories"] = "زمرہ جات",
            ["Lbl_Parameters"] = "پیرامیٹرز",
            ["Lbl_SelectedParameters"] = "منتخب پیرامیٹرز",
            ["Lbl_SearchCategories"] = "زمرہ جات تلاش کریں...",
            ["Lbl_SearchParameters"] = "پیرامیٹرز تلاش کریں...",
            ["Lbl_Language"] = "زبان (Language):",
            ["Lbl_Settings"] = "ترتیبات",
            ["Lbl_GoogleSpreadsheetId"] = "گوگل اسپریڈ شیٹ آئی ڈی:",
            ["Lbl_GoogleWorksheetName"] = "گوگل ورک شیٹ کا نام:",
            ["Lbl_GoogleCredentials"] = "گوگل اسناد کی فائل (.json):",
            ["Lbl_Browse"] = "براؤز کریں...",
            ["Lbl_DefaultExportFormat"] = "ڈیفالٹ برآمدی فارمیٹ:",
            ["Lbl_SaveSettings"] = "ترتیبات محفوظ کریں",
            ["Lbl_MissingParametersTitle"] = "غائب پیرامیٹرز کا جائزہ اور حل",
            ["Lbl_MissingParametersDesc"] = "درآمد شدہ فائل میں ایسے پیرامیٹرز کے کالم موجود ہیں جو ہدف ریویٹ عناصر یا فیملیز میں موجود نہیں ہیں۔ مجوزہ طریقہ کار اور ڈیٹا کی قسم کا جائزہ لیں اور ماڈل اپ ڈیٹ سے پہلے تخلیق کا انتخاب کریں۔",
            ["Lbl_ParameterName"] = "پیرامیٹر کا نام",
            ["Lbl_Category"] = "زمرہ",
            ["Lbl_Family"] = "فیملی",
            ["Lbl_ElementId"] = "عنصر کی آئی ڈی",
            ["Lbl_Scope"] = "دائرہ کار",
            ["Lbl_Availability"] = "دستیابی",
            ["Lbl_ProposedMethod"] = "مجوزہ تخلیقی طریقہ",
            ["Lbl_DataType"] = "ڈیٹا کی قسم",
            ["Lbl_ExpectedAction"] = "متوقع کارروائی",
            ["Lbl_StrategyProject"] = "پروجیکٹ پیرامیٹر",
            ["Lbl_StrategyFamily"] = "فیملی پیرامیٹر",
            ["Lbl_StrategySkip"] = "چھوڑ دیں",
            ["Lbl_Instance"] = "انسٹنس (Instance)",
            ["Lbl_Type"] = "ٹائپ (Type)",

            // Status & Messages
            ["Msg_Ready"] = "تیار",
            ["Msg_ImportSuccess"] = "{1} سے {0} قطاریں درآمد کی گئیں۔",
            ["Msg_ExportSuccess"] = "{1} میں کامیابی سے {0} ریکارڈز برآمد کیے گئے۔",
            ["Msg_UpdatingModel"] = "ریویٹ ماڈل پیرامیٹرز اپ ڈیٹ کیے جا رہے ہیں...",
            ["Msg_UpdateSuccess"] = "{0} سیکنڈ میں اپ ڈیٹ مکمل ہو گیا۔",
            ["Msg_NoChanges"] = "کسی تبدیلی کی ضرورت نہیں (تمام اقدار تازہ ترین ہیں)۔",
            ["Msg_MissingParamCreated"] = "{0} پیرامیٹرز بنائے یا منسلک کیے گئے۔",
            ["Msg_GoogleConfigMissing"] = "گوگل اسپریڈ شیٹ آئی ڈی یا اسناد ترتیب نہیں دی گئیں۔ براہ کرم ترتیبات چیک کریں۔"
        }
    };
}
