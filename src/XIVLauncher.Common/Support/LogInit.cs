using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;

namespace XIVLauncher.Common.Support;

public static partial class LogInit
{
    private const string MASKED_TEXT = "***MASKED***";

    public static LoggingLevelSwitch LevelSwitch;

    [GeneratedRegex(@"(?:DEV\.TestSID=\S+)|(ULS21-[a-z0-9]+)", RegexOptions.IgnoreCase)]
    private static partial Regex TestSidRegex();

    [GeneratedRegex(@"(?:\/\/\*\*sqex[0-9]+\S+\/\/)")]
    private static partial Regex EncryptedArgsRegex();

    public static void Setup(string defaultLogPath, string[] args)
    {
        var (verbose, logPath) = ParseLogOptions(args);

        LevelSwitch = new LoggingLevelSwitch(GetDefaultLevel());

        if (verbose)
            LevelSwitch.MinimumLevel = LogEventLevel.Verbose;

        var innerConfig = new LoggerConfiguration()
            .MinimumLevel.ControlledBy(LevelSwitch)
            .WriteTo.Sink(SerilogEventSink.Instance);

        if (!string.IsNullOrEmpty(logPath))
        {
            innerConfig.WriteTo.Async(a =>
            {
                a.File(logPath);
            });
        }
        else
        {
            innerConfig.WriteTo.Async(a =>
            {
                a.File(defaultLogPath);
            });
        }

#if DEBUG
        innerConfig.WriteTo.Debug();
#endif

        var innerLogger = innerConfig.CreateLogger();

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.ControlledBy(LevelSwitch)
            .WriteTo.Sink(new SensitiveMaskingSink(innerLogger))
            .CreateLogger();
    }

    private static (bool Verbose, string? LogPath) ParseLogOptions(string[]? args)
    {
        var verbose = false;
        string? logPath = null;

        if (args == null)
            return (verbose, logPath);

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (string.IsNullOrEmpty(arg))
                continue;

            if (string.Equals(arg, "-v", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(arg, "--verbose", StringComparison.OrdinalIgnoreCase))
            {
                verbose = true;
            }
            else if (arg.StartsWith("--log-file-path=", StringComparison.OrdinalIgnoreCase))
            {
                logPath = arg["--log-file-path=".Length..];
            }
            else if (string.Equals(arg, "--log-file-path", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                logPath = args[++i];
            }
        }

        return (verbose, logPath);
    }

    public static LogEventLevel GetDefaultLevel()
    {
        var logLevel = LogEventLevel.Information;
#if DEBUG
        logLevel = LogEventLevel.Verbose;
#endif
        return logLevel;
    }

    internal static string MaskSensitiveText(string input)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        var masked = EncryptedArgsRegex().Replace(input, MASKED_TEXT);
        masked = TestSidRegex().Replace(masked, static m => m.Value == "DEV.TestSID=0" ? m.Value : MASKED_TEXT);
        return masked;
    }

    private static LogEventPropertyValue MaskPropertyValue(LogEventPropertyValue value)
    {
        switch (value)
        {
            case ScalarValue { Value: string s }:
            {
                var masked = MaskSensitiveText(s);
                return ReferenceEquals(masked, s) ? value : new ScalarValue(masked);
            }
            case SequenceValue seq:
            {
                var changed = false;
                var items = new LogEventPropertyValue[seq.Elements.Count];
                for (var i = 0; i < seq.Elements.Count; i++)
                {
                    var original = seq.Elements[i];
                    var updated = MaskPropertyValue(original);
                    if (!ReferenceEquals(updated, original))
                        changed = true;
                    items[i] = updated;
                }
                return changed ? new SequenceValue(items) : value;
            }
            case StructureValue structure:
            {
                var changed = false;
                var props = new LogEventProperty[structure.Properties.Count];
                for (var i = 0; i < structure.Properties.Count; i++)
                {
                    var prop = structure.Properties[i];
                    var updated = MaskPropertyValue(prop.Value);
                    if (!ReferenceEquals(updated, prop.Value))
                    {
                        changed = true;
                        props[i] = new LogEventProperty(prop.Name, updated);
                    }
                    else
                    {
                        props[i] = prop;
                    }
                }
                return changed ? new StructureValue(props, structure.TypeTag) : value;
            }
            case DictionaryValue dict:
            {
                var changed = false;
                var items = new List<KeyValuePair<ScalarValue, LogEventPropertyValue>>(dict.Elements.Count);
                foreach (var kvp in dict.Elements)
                {
                    var updatedKey = (ScalarValue)MaskPropertyValue(kvp.Key);
                    var updatedVal = MaskPropertyValue(kvp.Value);
                    if (!ReferenceEquals(updatedKey, kvp.Key) || !ReferenceEquals(updatedVal, kvp.Value))
                        changed = true;
                    items.Add(new KeyValuePair<ScalarValue, LogEventPropertyValue>(updatedKey, updatedVal));
                }
                return changed ? new DictionaryValue(items) : value;
            }
            default:
                return value;
        }
    }

    private sealed class SensitiveMaskingSink : ILogEventSink, IDisposable
    {
        private readonly Logger _innerLogger;
        private readonly MessageTemplateParser _templateParser = new();

        public SensitiveMaskingSink(Logger innerLogger)
        {
            _innerLogger = innerLogger;
        }

        public void Emit(LogEvent logEvent)
        {
            var templateText = logEvent.MessageTemplate.Text;
            var maskedTemplateText = MaskSensitiveText(templateText);
            var templateChanged = !string.Equals(templateText, maskedTemplateText, StringComparison.Ordinal);

            var propertiesChanged = false;
            var properties = new List<LogEventProperty>(logEvent.Properties.Count);
            foreach (var kvp in logEvent.Properties)
            {
                var maskedVal = MaskPropertyValue(kvp.Value);
                if (!ReferenceEquals(maskedVal, kvp.Value))
                    propertiesChanged = true;
                properties.Add(new LogEventProperty(kvp.Key, maskedVal));
            }

            if (!templateChanged && !propertiesChanged)
            {
                _innerLogger.Write(logEvent);
                return;
            }

            var finalTemplate = templateChanged ? _templateParser.Parse(maskedTemplateText) : logEvent.MessageTemplate;
            var maskedEvent = new LogEvent(
                logEvent.Timestamp,
                logEvent.Level,
                logEvent.Exception,
                finalTemplate,
                properties);
            _innerLogger.Write(maskedEvent);
        }

        public void Dispose()
        {
            _innerLogger.Dispose();
        }
    }
}
