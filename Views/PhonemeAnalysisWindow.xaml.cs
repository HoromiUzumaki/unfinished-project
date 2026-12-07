using IrohaBuilder.Models;
using IrohaBuilder.Services;
using Microsoft.Win32;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace IrohaBuilder.Views;

public partial class PhonemeAnalysisWindow : Window
{
    private readonly ObservableCollection<AnalysisSegment> _segments = new();
    private string? _audioPath;
    private CancellationTokenSource? _analysisCts;
    private JapaneseCtcAligner? _aligner;

    private static string DataRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IrohaBuilder");

    private static string ModelRoot => Path.Combine(DataRoot, "Models", "JapaneseAligner");
    private static string ModelPath => Path.Combine(ModelRoot, "model.int8.onnx");
    private static string VocabPath => Path.Combine(ModelRoot, "vocab.json");

    public PhonemeAnalysisWindow()
    {
        InitializeComponent();
        SegmentsGrid.ItemsSource = _segments;
        Directory.CreateDirectory(ModelRoot);
        CheckModel();
    }

    private void CheckModel()
    {
        bool ready = File.Exists(ModelPath) && File.Exists(VocabPath);
        ModelStatusText.Text = ready ? "Модель найдена • локальный режим" : "Нужно установить модель";
        ModelStatusText.Foreground = ready ? System.Windows.Media.Brushes.LightGreen : System.Windows.Media.Brushes.Orange;
    }

    private void OpenAudio_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выберите длинную японскую запись",
            Filter = "Аудио|*.wav;*.mp3;*.flac;*.aiff;*.wma|Все файлы|*.*"
        };
        if (dialog.ShowDialog() == true)
        {
            _audioPath = dialog.FileName;
            AudioPathText.Text = Path.GetFileName(_audioPath);
            SummaryText.Text = "Аудио выбрано. Задайте ожидаемую последовательность и нажмите «Распознать и выровнять».";
        }
    }

    private async void Analyze_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_audioPath) || !File.Exists(_audioPath))
        {
            MessageBox.Show("Сначала выберите аудиофайл.", "IROHA BUILDER", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!File.Exists(ModelPath) || !File.Exists(VocabPath))
        {
            MessageBox.Show(
                "Не найдены файлы японской модели.\n\nСкачайте model.int8.onnx и vocab.json по инструкции README и поместите их в:\n" + ModelRoot,
                "Модель не установлена", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            BusyBar.Visibility = Visibility.Visible;
            SummaryText.Text = "Подготовка аудио…";
            _analysisCts?.Cancel();
            _analysisCts = new CancellationTokenSource();

            float[] audio = await Task.Run(() => LoadAsMono16k(_audioPath));
            SummaryText.Text = $"Аудио загружено: {audio.Length / 16000.0:F1} сек. Запуск CTC-модели…";

            _aligner ??= new JapaneseCtcAligner(ModelPath, VocabPath);
            string expected = ExpectedKanaTextBox.Text;

            var result = await _aligner.AlignAsync(audio, expected, _analysisCts.Token);

            _segments.Clear();
            foreach (var item in result)
            {
                _segments.Add(new AnalysisSegment
                {
                    Index = item.Index,
                    Kana = item.Kana,
                    StartSeconds = item.StartSeconds,
                    EndSeconds = item.EndSeconds,
                    Confidence = item.Confidence,
                    Status = item.Status
                });
            }

            SaveProject();
            int low = _segments.Count(x => x.Confidence < 0.25 || x.EndSeconds <= x.StartSeconds);
            SummaryText.Text = $"Готово: {_segments.Count} символов • требуют проверки: {low} • сохранено автоматически.";
        }
        catch (OperationCanceledException)
        {
            SummaryText.Text = "Анализ отменён.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Ошибка анализа", MessageBoxButton.OK, MessageBoxImage.Error);
            SummaryText.Text = "Ошибка анализа.";
        }
        finally
        {
            BusyBar.Visibility = Visibility.Collapsed;
        }
    }

    private static float[] LoadAsMono16k(string path)
    {
        using var reader = new AudioFileReader(path);
        ISampleProvider provider = reader;

        if (provider.WaveFormat.Channels == 2)
        {
            provider = new StereoToMonoSampleProvider(provider)
            {
                LeftVolume = 0.5f,
                RightVolume = 0.5f
            };
        }
        else if (provider.WaveFormat.Channels > 2)
        {
            throw new NotSupportedException("Для этого этапа поддерживается моно или стерео аудио. Сведите многоканальный файл в моно.");
        }

        if (provider.WaveFormat.SampleRate != 16000)
            provider = new WdlResamplingSampleProvider(provider, 16000);

        var buffer = new float[8192];
        var data = new List<float>();
        int read;
        while ((read = provider.Read(buffer, 0, buffer.Length)) > 0)
            data.AddRange(buffer.Take(read));

        return data.ToArray();
    }

    private void SaveProject()
    {
        Directory.CreateDirectory(DataRoot);
        string path = Path.Combine(DataRoot, "phoneme-analysis.json");
        var payload = new
        {
            AudioPath = _audioPath,
            ExpectedKana = ExpectedKanaTextBox.Text,
            Segments = _segments
        };
        File.WriteAllText(path, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_segments.Count == 0)
        {
            MessageBox.Show("Сначала выполните анализ.", "Экспорт", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            FileName = "iroha_phoneme_alignment.tsv",
            Filter = "TSV файл|*.tsv",
            DefaultExt = ".tsv"
        };
        if (dialog.ShowDialog() != true) return;

        var sb = new StringBuilder();
        sb.AppendLine("index\tkana\tstart\tend\tconfidence\tstatus");
        foreach (var s in _segments)
        {
            sb.Append(s.Index).Append('\t')
              .Append(s.Kana).Append('\t')
              .Append(s.StartSeconds.ToString("F4", CultureInfo.InvariantCulture)).Append('\t')
              .Append(s.EndSeconds.ToString("F4", CultureInfo.InvariantCulture)).Append('\t')
              .Append(s.Confidence.ToString("F4", CultureInfo.InvariantCulture)).Append('\t')
              .AppendLine(s.Status);
        }
        File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
        SummaryText.Text = "TSV экспортирован: " + dialog.FileName;
    }

    protected override void OnClosed(EventArgs e)
    {
        _analysisCts?.Cancel();
        _analysisCts?.Dispose();
        _aligner?.Dispose();
        base.OnClosed(e);
    }
}
