using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace IrohaBuilder.Models;

public class CvSample : INotifyPropertyChanged
{
    private string _durationText = "Loading...";

    public string Name { get; set; } = "";

    public string FilePath { get; set; } = "";

    public string Format { get; set; } = "";

    public string DurationText
    {
        get => _durationText;
        set
        {
            _durationText = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler?
        PropertyChanged;

    private void OnPropertyChanged(
        [CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(propertyName));
    }
}