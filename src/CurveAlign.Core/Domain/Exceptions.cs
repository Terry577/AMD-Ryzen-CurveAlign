// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Core.Domain;

public class CurveAlignException(string message, Exception? inner = null)
    : Exception(message, inner);

public sealed class BackendException(string message, Exception? inner = null)
    : CurveAlignException(message, inner);

public sealed class SensorException(string message, Exception? inner = null)
    : CurveAlignException(message, inner);

public sealed class MeasurementUnstableException(string message)
    : CurveAlignException(message);
