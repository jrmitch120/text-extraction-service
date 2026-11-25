using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace TextExtraction.Core;

/// <summary>Instruments published under the meter <c>TextExtraction</c>.</summary>
internal sealed class ExtractionMetrics : IDisposable
{
    public const string MeterName = "TextExtraction";

    private readonly Meter _meter = new(MeterName);
    private readonly Counter<long> _extractions;
    private readonly Histogram<double> _duration;
    private readonly Histogram<long> _fileSize;
    private int _inProgress;

    public ExtractionMetrics()
    {
        _extractions = _meter.CreateCounter<long>("textextraction.extractions", unit: "{extraction}",
            description: "Extractions, tagged by format and outcome.");
        _duration = _meter.CreateHistogram<double>("textextraction.duration", unit: "ms",
            description: "Extraction duration in milliseconds, tagged by format.");
        _fileSize = _meter.CreateHistogram<long>("textextraction.file_size", unit: "By",
            description: "Size of the uploaded file in bytes.");
        _meter.CreateObservableGauge("textextraction.in_progress", () => Volatile.Read(ref _inProgress), unit: "{extraction}",
            description: "Extractions currently running.");
    }

    public void ExtractionStarted() => Interlocked.Increment(ref _inProgress);

    public void ExtractionFinished() => Interlocked.Decrement(ref _inProgress);

    public void Record(string format, string outcome, long sizeBytes, TimeSpan duration)
    {
        _extractions.Add(1, new TagList { { "format", format }, { "outcome", outcome } });
        _duration.Record(duration.TotalMilliseconds, new TagList { { "format", format } });
        _fileSize.Record(sizeBytes);
    }

    public void Dispose() => _meter.Dispose();
}
