using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using NAudio.Wave;
using IrohaBuilder.Models;

namespace IrohaBuilder.Views
{
    public partial class SampleImporterWindow : Window
    {
        private readonly ObservableCollection<CvSample> _samples = new();

        private readonly string _storageFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IrohaBuilder");

        private readonly string _samplesFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IrohaBuilder", "Samples");

        private readonly string _databaseFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IrohaBuilder", "samples.json");

        private readonly Dictionary<string, string> _sourcePaths =
            new(StringComparer.OrdinalIgnoreCase);

        private readonly MediaPlayer _player = new();

        private CvSample? _currentSample;

        private class SavedSample
        {
            public string Name { get; set; } = "";
            public string FilePath { get; set; } = "";
            public string SourcePath { get; set; } = "";
            public string Format { get; set; } = "";
            public string DurationText { get; set; } = "";
        }

        public SampleImporterWindow()
        {
            InitializeComponent();

            SamplesGrid.ItemsSource = _samples;

            _player.Volume = 0.8;
            _player.MediaEnded += Player_MediaEnded;

            LoadSamples();
        }

        // IMPORT

        private void AddSamples_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new()
            {
                Title = "Import CV Samples",
                Filter = "Audio Files (*.wav;*.mp3)|*.wav;*.mp3",
                Multiselect = true
            };

            if (dialog.ShowDialog() != true)
                return;

            Directory.CreateDirectory(_samplesFolder);

            int added = 0;
            int failed = 0;

            foreach (string file in dialog.FileNames)
            {
                string destination = "";

                try
                {
                    string source = Path.GetFullPath(file);

                    if (_sourcePaths.Values.Any(p =>
                        string.Equals(p, source,
                            StringComparison.OrdinalIgnoreCase)))
                        continue;

                    string extension = Path.GetExtension(file);
                    string storedName = Guid.NewGuid().ToString("N") + extension;

                    destination = Path.Combine(_samplesFolder, storedName);

                    File.Copy(source, destination);

                    string duration;

                    using (AudioFileReader reader = new(destination))
                    {
                        duration = reader.TotalTime.ToString(@"mm\:ss");
                    }

                    CvSample sample = new()
                    {
                        Name = Path.GetFileNameWithoutExtension(file),
                        FilePath = destination,
                        Format = extension.TrimStart('.').ToUpperInvariant(),
                        DurationText = duration
                    };

                    _samples.Add(sample);
                    _sourcePaths[sample.FilePath] = source;

                    added++;
                }
                catch (Exception ex)
                {
                    failed++;

                    if (!string.IsNullOrEmpty(destination) &&
                        File.Exists(destination))
                    {
                        try { File.Delete(destination); }
catch { }
            }

            StatusText.Text = "Import error: " + ex.Message;
        }
            }

            UpdateCounter();
        SaveSamples();

            StatusText.Text = $"Imported: {added} | Failed: {failed}";
        }

// PLAY

private void Play_Click(object sender, RoutedEventArgs e)
{
    if (SamplesGrid.SelectedItem is not CvSample sample)
    {
        StatusText.Text = "Select a sample first";
        return;
    }

    if (!File.Exists(sample.FilePath))
    {
        StatusText.Text = "Audio file not found";
        return;
    }

    try
    {
        _player.Stop();
        _player.Close();

        _currentSample = sample;

        _player.Open(new Uri(sample.FilePath, UriKind.Absolute));
        _player.Play();

        StatusText.Text = "Playing: " + sample.Name;
    }
    catch (Exception ex)
    {
        StatusText.Text = "Playback error: " + ex.Message;
    }
}

// STOP

private void Stop_Click(object sender, RoutedEventArgs e)
{
    _player.Stop();
    StatusText.Text = "Playback stopped";
}

private void Player_MediaEnded(object? sender, EventArgs e)
{
    _player.Stop();
    StatusText.Text = "Playback finished";
}

// REMOVE

private void Remove_Click(object sender, RoutedEventArgs e)
{
    if (SamplesGrid.SelectedItem is not CvSample sample)
    {
        StatusText.Text = "Select a sample first";
        return;
    }

    string filePath = sample.FilePath;

    if (_currentSample == sample)
    {
        _player.Stop();
        _player.Close();
        _currentSample = null;
    }

    _samples.Remove(sample);
    _sourcePaths.Remove(filePath);

    WaveformCanvas.Children.Clear();

    try
    {
        if (File.Exists(filePath))
            File.Delete(filePath);
    }
    catch (Exception ex)
    {
        StatusText.Text = "File deletion error: " + ex.Message;
    }

    UpdateCounter();
    SaveSamples();

    StatusText.Text = "Sample removed";
}

// COUNTER

private void UpdateCounter()
{
    SampleCountText.Text = $"Samples: {_samples.Count}";
}

// SAVE

private void SaveSamples()
{
    string temporaryFile = _databaseFile + ".tmp";

    try
    {
        Directory.CreateDirectory(_storageFolder);
        Directory.CreateDirectory(_samplesFolder);

        List<SavedSample> data = _samples.Select(sample =>
            new SavedSample
            {
                Name = sample.Name,
                FilePath = sample.FilePath,
                SourcePath = _sourcePaths.TryGetValue(
                    sample.FilePath, out string? source)
                    ? source
                    : sample.FilePath,
                Format = sample.Format,
                DurationText = sample.DurationText
            }).ToList();

        string json = JsonSerializer.Serialize(
            data,
            new JsonSerializerOptions
            {
                WriteIndented = true
            });

        File.WriteAllText(temporaryFile, json);

        File.Move(temporaryFile, _databaseFile, true);
    }
    catch (Exception ex)
    {
        StatusText.Text = "Save error: " + ex.Message;
    }


    finally
    {
        try
        {
            if (File.Exists(temporaryFile))
                File.Delete(temporaryFile);
        }
        catch { }
    }
}

// LOAD

private void LoadSamples()
{
    try
    {
        Directory.CreateDirectory(_storageFolder);
        Directory.CreateDirectory(_samplesFolder);

        if (!File.Exists(_databaseFile))
        {
            UpdateCounter();
            StatusText.Text = "New sample library created";
            return;
        }

        string json = File.ReadAllText(_databaseFile);

                List<SavedSample> data =
            JsonSerializer.Deserialize < List < SavedSample>>(json) ?? new List<SavedSample>();

                int loaded = 0;
        int missing = 0;

        foreach (SavedSample item in data)
        {
            if (string.IsNullOrWhiteSpace(item.FilePath) ||
                !File.Exists(item.FilePath))
            {
                missing++;
                continue;
            }

            CvSample sample = new()
            {
                Name = item.Name,
                FilePath = item.FilePath,
                Format = item.Format,
                DurationText = item.DurationText
            };

            _samples.Add(sample);

            _sourcePaths[sample.FilePath] =
                string.IsNullOrWhiteSpace(item.SourcePath)
                    ? sample.FilePath
                    : item.SourcePath;

            loaded++;
        }

        UpdateCounter();

        StatusText.Text = missing > 0
            ? $"Loaded {loaded}. Missing: {missing}"
            : $"Loaded {loaded} samples";
    }
    catch (Exception ex)
    {
        StatusText.Text = "Load error: " + ex.Message;
    }
}

// SELECTION

private void SamplesGrid_SelectionChanged(
    object sender,
    System.Windows.Controls.SelectionChangedEventArgs e)
{
    if (SamplesGrid.SelectedItem is CvSample sample)
        DrawWaveform(sample.FilePath);
    else
        WaveformCanvas.Children.Clear();
}

// RESIZE

private void WaveformCanvas_SizeChanged(
    object sender,
    SizeChangedEventArgs e)
{
    if (SamplesGrid.SelectedItem is CvSample sample)
        DrawWaveform(sample.FilePath);
}

// WAVEFORM

private void DrawWaveform(string filePath)
{
    WaveformCanvas.Children.Clear();

    double width = WaveformCanvas.ActualWidth;
    double height = WaveformCanvas.ActualHeight;

    if (width <= 0 || height <= 0 || !File.Exists(filePath))
        return;

    try
    {
        const int bucketCount = 1000;

        float[] peaks = new float[bucketCount];

        using (AudioFileReader reader = new(filePath))
        {
            long totalSamples =
                (long)(reader.TotalTime.TotalSeconds *
                reader.WaveFormat.SampleRate *
                reader.WaveFormat.Channels);

            if (totalSamples <= 0)
                return;

            float[] buffer = new float[4096];
            long sampleIndex = 0;
            int samplesRead;

            while ((samplesRead =
                reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                for (int i = 0; i < samplesRead; i++)
                {


                    int bucket = (int)(
                                                    sampleIndex * bucketCount / totalSamples);

                    bucket = Math.Clamp(bucket, 0, bucketCount - 1);

                    float amplitude = Math.Abs(buffer[i]);

                    if (amplitude > peaks[bucket])
                        peaks[bucket] = amplitude;

                    sampleIndex++;
                }
            }
        }

        double center = height / 2;

        System.Windows.Shapes.Line centerLine = new()
        {
            X1 = 0,
            Y1 = center,
            X2 = width,
            Y2 = center,
            Stroke = new SolidColorBrush(Color.FromRgb(65, 70, 85)),
            StrokeThickness = 1
        };

        WaveformCanvas.Children.Add(centerLine);

        System.Windows.Shapes.Polyline waveform = new()
        {
            Stroke = new SolidColorBrush(Color.FromRgb(167, 139, 250)),
            StrokeThickness = 1.5
        };

        for (int i = 0; i < bucketCount; i++)
        {
            double x = i * width / bucketCount;
            double amplitude = peaks[i] * height * 0.43;

            waveform.Points.Add(
                new Point(x, center - amplitude));

            waveform.Points.Add(
                new Point(x, center + amplitude));
        }

        WaveformCanvas.Children.Add(waveform);

        StatusText.Text =
            "Waveform loaded: " + Path.GetFileName(filePath);
    }
    catch (Exception ex)
    {
        StatusText.Text = "Waveform error: " + ex.Message;
    }
}

// CLOSE

private void Close_Click(object sender, RoutedEventArgs e)
{
    Close();
}

protected override void OnClosed(EventArgs e)
{
    SaveSamples();

    _player.Stop();
    _player.Close();

    base.OnClosed(e);
}
    }
}