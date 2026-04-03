using Microsoft.Extensions.Logging;

namespace LinqToStdf;

internal static partial class StdfLog
{
    [LoggerMessage(EventId = 1000, Level = LogLevel.Trace,
        Message = "Converting {RecordName} ({ContentLength} bytes)")]
    public static partial void ConvertingRecord(
        ILogger logger, string recordName, int contentLength);

    [LoggerMessage(EventId = 1001, Level = LogLevel.Trace,
        Message = "Converted {RecordName} successfully")]
    public static partial void RecordConverted(
        ILogger logger, string recordName);

    [LoggerMessage(EventId = 2000, Level = LogLevel.Trace,
        Message = "Unconverting {RecordName}")]
    public static partial void UnconvertingRecord(
        ILogger logger, string recordName);

    [LoggerMessage(EventId = 2001, Level = LogLevel.Trace,
        Message = "Unconverted {RecordName} ({ContentLength} bytes)")]
    public static partial void RecordUnconverted(
        ILogger logger, string recordName, int contentLength);

    [LoggerMessage(EventId = 3000, Level = LogLevel.Debug,
        Message = "Registering {Count} source-generated converters")]
    public static partial void RegisteringConverters(
        ILogger logger, int count);

    [LoggerMessage(EventId = 3001, Level = LogLevel.Debug,
        Message = "Registered converter for {RecordName} (type {RecordType})")]
    public static partial void RegisteredConverter(
        ILogger logger, string recordName, RecordType recordType);

    [LoggerMessage(EventId = 4000, Level = LogLevel.Warning,
        Message = "Skipping unknown record type {RecordType}, {Length} bytes")]
    public static partial void SkippingUnknownRecord(
        ILogger logger, RecordType recordType, int length);

    [LoggerMessage(EventId = 4001, Level = LogLevel.Warning,
        Message = "End of stream reached while reading {RecordName} at field index {FieldIndex}")]
    public static partial void EndOfStreamInRecord(
        ILogger logger, string recordName, int fieldIndex);

    [LoggerMessage(EventId = 5000, Level = LogLevel.Information,
        Message = "Processed {Count} records in {ElapsedMs}ms")]
    public static partial void ProcessingComplete(
        ILogger logger, long count, long elapsedMs);
}
