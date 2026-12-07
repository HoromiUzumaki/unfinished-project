namespace IrohaBuilder.Models;

public sealed class AnalysisSegment
{
    public int Index { get; set; }
    public string Kana { get; set; } = "";
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
    public double Confidence { get; set; }
    public string Status { get; set; } = "";

    public string StartText => StartSeconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
    public string EndText => EndSeconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
    public string ConfidenceText => (Confidence * 100).ToString("F1") + "%";
}
