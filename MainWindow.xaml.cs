using System.Windows;
using IrohaBuilder.Views;

namespace IrohaBuilder;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private void ImportSamples_Click(
    object sender, RoutedEventArgs e)
    {
        SampleImporterWindow importer = new()
        {
            Owner = this
        };

        importer.ShowDialog();
    }

    private void PhonemeAnalysis_Click(object sender, RoutedEventArgs e)
    {
        var window = new PhonemeAnalysisWindow();
        window.Owner = this;
        window.ShowDialog();
    }


    private void AIGeneration_Click(
        object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            "AI Generation",
            "IROHA BUILDER");
    }

    private void OTOEditor_Click(
        object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            "OTO Editor",
            "IROHA BUILDER");
    }

    private void ExportVoicebank_Click(
        object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            "Voicebank Export",
            "IROHA BUILDER");
    }
}