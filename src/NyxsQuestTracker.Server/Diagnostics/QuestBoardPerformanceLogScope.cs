using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Status;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Diagnostics;

internal sealed class QuestBoardPerformanceLogScope : IDisposable
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly HttpContext? _context;
    private readonly string _operation;
    private readonly Stopwatch? _stopwatch;
    private readonly Dictionary<string, string> _fields = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    private QuestBoardPerformanceLogScope(
        ISptLogger<NyxsQuestTrackerMod> logger,
        HttpContext? context,
        string operation,
        bool enabled)
    {
        _logger = logger;
        _context = context;
        _operation = operation;
        _stopwatch = enabled ? Stopwatch.StartNew() : null;
    }

    public static QuestBoardPerformanceLogScope Start(
        HttpContext context,
        ISptLogger<NyxsQuestTrackerMod> logger,
        string operation)
    {
        var enabled = false;
        try
        {
            var settings = context.RequestServices.GetService<QuestBoardRuntimeSettingsStore>();
            enabled = settings?.Get().EnablePerformanceLogging == true;
        }
        catch
        {
            // Telemetry setup is optional and must never prevent an endpoint from running.
        }

        return new QuestBoardPerformanceLogScope(logger, context, operation, enabled);
    }

    public static QuestBoardPerformanceLogScope Start(
        ISptLogger<NyxsQuestTrackerMod> logger,
        QuestBoardRuntimeSettingsStore settings,
        string operation)
    {
        var enabled = false;
        try
        {
            enabled = settings.Get().EnablePerformanceLogging;
        }
        catch
        {
            // Index work must continue even when optional telemetry settings are unavailable.
        }

        return new QuestBoardPerformanceLogScope(logger, context: null, operation, enabled);
    }

    public QuestBoardPerformanceLogScope Set(string key, object? value)
    {
        if (_stopwatch is null || string.IsNullOrWhiteSpace(key) || value is null)
        {
            return this;
        }

        _fields[key.Trim()] = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        return this;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_stopwatch is null)
        {
            return;
        }

        try
        {
            _stopwatch.Stop();

            if (_context is not null)
            {
                var statusCode = _context.Response.StatusCode == 0 ? 200 : _context.Response.StatusCode;
                _fields.TryAdd("statusCode", statusCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
                _fields.TryAdd("method", _context.Request.Method);
            }

            var fields = _fields.Count == 0
                ? string.Empty
                : ", " + string.Join(", ", _fields.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => $"{kv.Key}={kv.Value}"));

            _logger.Info($"[Nyx''s Quest Tracker] perf operation={_operation}, durationMs={_stopwatch.ElapsedMilliseconds}{fields}.");
        }
        catch
        {
            // Diagnostics must never escape an endpoint or background-work boundary.
        }
    }
}
