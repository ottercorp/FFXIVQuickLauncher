using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Serilog;
using Serilog.Core;
using Serilog.Enrichers.Sensitive;
using Serilog.Events;

namespace XIVLauncher.Common.Support;

public static class LogInit
{
    public static LoggingLevelSwitch LevelSwitch;

    public static void Setup(string defaultLogPath, string[] args)
    {
        var (verbose, logPath) = ParseLogOptions(args);

        var config = new LoggerConfiguration()
                     .WriteTo.Sink(SerilogEventSink.Instance);

        if (!string.IsNullOrEmpty(logPath))
        {
            config.WriteTo.Async(a =>
            {
                a.File(logPath);
            });
        }
        else
        {
            config.WriteTo.Async(a =>
            {
                a.File(defaultLogPath);
            });
        }

#if DEBUG
        config.WriteTo.Debug();
#endif
        //config.MinimumLevel.Verbose();
        LevelSwitch = new LoggingLevelSwitch(GetDefaultLevel());

        config.Enrich.WithSensitiveDataMasking(o =>
        {
            o.MaskingOperators = new List<IMaskingOperator>()
            {
                new SeEncryptedArgsMaskingOperator(),
                new SeTestSidMaskingOperator(),
            };
        });

        config.MinimumLevel.ControlledBy(LevelSwitch);

        if (verbose)
            LevelSwitch.MinimumLevel = LogEventLevel.Verbose;

        Log.Logger = config.CreateLogger();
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


    private class SeTestSidMaskingOperator : RegexMaskingOperator
    {
        private const string TEST_SID_PATTERN =
            "(?:DEV\\.TestSID=\\S+)|(ULS21-[a-z0-9]+)";

        public SeTestSidMaskingOperator()
            : base(TEST_SID_PATTERN, RegexOptions.IgnoreCase | RegexOptions.Compiled)
        {
        }

        protected override bool ShouldMaskInput(string input)
        {
            return input != "DEV.TestSID=0";
        }
    }

    private class SeEncryptedArgsMaskingOperator : RegexMaskingOperator
    {
        private const string ENCRYPTED_ARGS_PATTERN =
            "(?:\\/\\/\\*\\*sqex[0-9]+\\S+\\/\\/)";

        public SeEncryptedArgsMaskingOperator()
            : base(ENCRYPTED_ARGS_PATTERN, RegexOptions.IgnoreCase | RegexOptions.Compiled)
        {
        }
    }
}
