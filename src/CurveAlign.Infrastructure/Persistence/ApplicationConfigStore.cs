// SPDX-License-Identifier: GPL-3.0-only
using System.Security.Cryptography;
using System.Text.Json;
using CurveAlign.Core;
using CurveAlign.Core.Application;
using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Persistence;

public static class ApplicationConfigStore
{
    public static AppliedConfiguration Validate(AppliedConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration.SchemaVersion != AppliedConfiguration.CurrentSchemaVersion)
            throw new ArgumentException(
                $"Unsupported saved configuration schema {configuration.SchemaVersion}.");
        if (string.IsNullOrWhiteSpace(configuration.CpuManufacturer) ||
            string.IsNullOrWhiteSpace(configuration.CpuModel) ||
            configuration.EnvironmentId is null ||
            configuration.CoreToCcd is null ||
            configuration.Offsets is null ||
            configuration.SourceKind is null ||
            configuration.SourceReportPath is null ||
            configuration.TargetVoltagesByCcd is null ||
            configuration.ObservedVoltageSensorId is null ||
            configuration.ObservedVoltageSensorName is null ||
            configuration.AlgorithmVersion is null)
        {
            throw new ArgumentException("The saved configuration contains missing values.");
        }
        if (!LocalPaths.ValidKey(configuration.EnvironmentId))
            throw new ArgumentException(
                "The saved configuration environment ID must be a SHA-256 digest.");
        if (configuration.PhysicalCoreCount < 2 ||
            configuration.LogicalProcessorCount < configuration.PhysicalCoreCount ||
            configuration.CcdCount is < 1 or > 2)
        {
            throw new ArgumentException("The saved CPU topology is invalid.");
        }
        var expectedCoreIds = Enumerable.Range(0, configuration.PhysicalCoreCount).ToArray();
        if (!configuration.Offsets.Keys.Order().SequenceEqual(expectedCoreIds) ||
            !configuration.CoreToCcd.Keys.Order().SequenceEqual(expectedCoreIds) ||
            configuration.CoreToCcd.Values.Any(
                ccd => ccd < 0 || ccd >= configuration.CcdCount) ||
            Enumerable.Range(0, configuration.CcdCount).Any(
                ccd => !configuration.CoreToCcd.Values.Contains(ccd)))
        {
            throw new ArgumentException(
                "The saved configuration does not contain a complete CCD/core map.");
        }
        HardwareSafety.ValidateAppliedOffsets(configuration.Offsets);
        if (configuration.FmaxMhz is not null)
            HardwareSafety.ValidateFmax(configuration.FmaxMhz.Value);
        if (configuration.ApplyFmax && configuration.FmaxMhz is null)
            throw new ArgumentException("Applying FMax requires a saved FMax value.");
        if (configuration.LocalConfigurationId is null !=
            configuration.LocalRevision is null)
        {
            throw new ArgumentException(
                "The local configuration identity is incomplete.");
        }
        if (configuration.LocalRevision is < 1)
            throw new ArgumentException("The local configuration revision is invalid.");
        if (configuration.LocalConfigurationId is not null &&
            (string.IsNullOrWhiteSpace(configuration.LocalConfigurationName) ||
             configuration.LocalConfigurationName.Trim().Length > 80 ||
             configuration.LocalConfigurationName.Any(char.IsControl)))
        {
            throw new ArgumentException("The local configuration name is invalid.");
        }
        foreach (var pair in configuration.TargetVoltagesByCcd)
        {
            if (pair.Key < 0 ||
                pair.Key >= configuration.CcdCount ||
                !double.IsFinite(pair.Value) ||
                pair.Value <= 0)
                throw new ArgumentException("The saved target-voltage summary is invalid.");
        }
        if (configuration.ObservedVoltageV is not null)
        {
            if (!double.IsFinite(configuration.ObservedVoltageV.Value) ||
                configuration.ObservedVoltageV.Value <= 0 ||
                configuration.ObservedVoltageAtUtc is null ||
                string.IsNullOrWhiteSpace(configuration.ObservedVoltageSensorId) ||
                string.IsNullOrWhiteSpace(configuration.ObservedVoltageSensorName))
            {
                throw new ArgumentException(
                    "The saved observed-voltage record is invalid.");
            }
        }
        else if (configuration.ObservedVoltageAtUtc is not null ||
                 !string.IsNullOrEmpty(configuration.ObservedVoltageSensorId) ||
                 !string.IsNullOrEmpty(configuration.ObservedVoltageSensorName))
        {
            throw new ArgumentException(
                "The saved observed-voltage record is incomplete.");
        }
        return configuration;
    }
}
