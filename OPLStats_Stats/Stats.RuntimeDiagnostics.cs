using System;
using Codebase;
using UnityEngine;

namespace OPLStats_Stats;

public partial class Stats
{
    private static bool _reportedZeroRotationWarning;

    private static void StartRuntimeDiagnostics()
    {
        _reportedZeroRotationWarning = false;
        Application.logMessageReceived -= CaptureZeroRotationWarning;
        Application.logMessageReceived += CaptureZeroRotationWarning;
    }

    private static void StopRuntimeDiagnostics()
    {
        Application.logMessageReceived -= CaptureZeroRotationWarning;
    }

    private static void CaptureZeroRotationWarning(string condition, string stackTrace, LogType type)
    {
        if (_reportedZeroRotationWarning || condition == null
            || condition.IndexOf("Look rotation viewing vector is zero", StringComparison.OrdinalIgnoreCase) < 0) return;
        // Set this before logging to prevent recursion through Unity's log callback.
        _reportedZeroRotationWarning = true;
        string availableTrace = string.IsNullOrWhiteSpace(stackTrace) ? Environment.StackTrace : stackTrace;
        Logging.Log("Captured the first zero-direction rotation warning for diagnosis. Available call stack:\n" + availableTrace,
            ServerConfig, bypassConfig: true);
    }
}
