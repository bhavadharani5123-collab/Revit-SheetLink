using System;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using SheetLink.Services.Google;
using SheetLink.Services.Localization;
using SheetLink.Services.Settings;

namespace SheetLink.Views;

public partial class GoogleSettingsView : Window
{
    private SheetLinkSettings _settings;

    public GoogleSettingsView()
    {
        InitializeComponent();
        FlowDirection = LocalizationService.CurrentFlowDirection;
        _settings = SettingsService.LoadSettings();

        TxtSpreadsheetId.Text = _settings.GoogleSpreadsheetId ?? string.Empty;
        TxtWorksheetName.Text = !string.IsNullOrWhiteSpace(_settings.GoogleWorksheetName) ? _settings.GoogleWorksheetName : "SheetLink";
        TxtCredentialsPath.Text = _settings.GoogleCredentialsPath ?? string.Empty;
    }

    private void OnBrowseCredentialsClicked(object sender, RoutedEventArgs e)
    {
        var ofd = new OpenFileDialog
        {
            Title = "Select Google Credentials JSON File",
            Filter = "JSON Files (*.json)|*.json|All Files (*.*)|*.*"
        };

        if (ofd.ShowDialog() == true && File.Exists(ofd.FileName))
        {
            TxtCredentialsPath.Text = ofd.FileName;
        }
    }

    private void OnSaveClicked(object sender, RoutedEventArgs e)
    {
        string rawId = TxtSpreadsheetId.Text?.Trim() ?? string.Empty;
        string cleanId = GoogleSheetsService.ExtractSpreadsheetId(rawId);

        _settings.GoogleSpreadsheetId = cleanId;
        _settings.GoogleWorksheetName = !string.IsNullOrWhiteSpace(TxtWorksheetName.Text) ? TxtWorksheetName.Text.Trim() : "SheetLink";
        _settings.GoogleCredentialsPath = TxtCredentialsPath.Text?.Trim() ?? string.Empty;

        SettingsService.SaveSettings(_settings);
        DialogResult = true;
        Close();
    }

    private void OnCancelClicked(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
