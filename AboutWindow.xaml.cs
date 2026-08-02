using System.Diagnostics;
using System.IO;
using System.Windows;
using GsxVoice.Diagnostics;
using GsxVoice.Ui;

namespace GsxVoice;

/// <summary>
/// Das Ueber-Fenster.
///
/// Es nennt Version und Herkunft und oeffnet den Logordner (die haeufigste
/// Bitte bei einer Rueckfrage: "schick mir mal das Log"). Der Urheber-Hinweis
/// gehoert bewusst gross hierher: das Programm ist von Thomas Kant, und
/// Aenderungen sind nur mit seiner Zustimmung erlaubt.
///
/// Alle Texte laufen ueber <see cref="Texts"/> -- in Englisch also kein
/// deutsches Wort.
/// </summary>
public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();

        Title = Texts.Get("aboutTitle");
        VersionText.Text = $"{Texts.Get("version")} {AppInfo.Version}";
        HeartText.Text = Texts.Get("heart");
        CopyrightText.Text = AppInfo.Copyright;
        RightsText.Text = Texts.Get("rightsNotice");

        LogButton.Content = Texts.Get("openLogs");
        CloseButton.Content = Texts.Get("close2");
    }

    private void OnOpenLogs(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = AppLog.Folder;

            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                LogInfo.Text = Texts.Get("noLogFolder");
                return;
            }

            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("ABOUT", "Could not open log folder", ex);
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
