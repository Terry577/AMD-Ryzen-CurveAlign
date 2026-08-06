import { isModernClientVersion } from "./admin-contribution.mjs";
import { emptyCurrentVersionScope, state } from "./state.mjs";

export function partitionVersions(versions) {
  const availableVersions = [...new Set((versions ?? [])
    .map(item => item.clientVersion)
    .filter(Boolean))].sort((left, right) =>
    right.localeCompare(left, undefined, { numeric: true }));
  return {
    current: availableVersions.filter(isModernClientVersion),
    legacy: availableVersions.filter(version =>
      !isModernClientVersion(version))
  };
}

export function currentVersionsParameter(
  selected,
  availableCurrent,
  base = {}) {
  const result = new URLSearchParams(base);
  const current = selected?.size
    ? availableCurrent.filter(version => selected.has(version))
    : availableCurrent;
  result.set(
    "versions",
    (current.length ? current : [emptyCurrentVersionScope]).sort().join(","));
  return result;
}

export function legacyVersionsParameter(availableLegacy, base = {}) {
  const result = new URLSearchParams(base);
  result.set(
    "versions",
    (availableLegacy.length
      ? availableLegacy
      : ["0.0.0-legacy-empty"]).sort().join(","));
  return result;
}

export function dashboardVersionParameters(parameters = {}) {
  return currentVersionsParameter(
    state.dashboardVersionFilter,
    state.availableDashboardVersions,
    parameters);
}

export function legacyVersionParameters(parameters = {}) {
  return legacyVersionsParameter(state.availableLegacyVersions, parameters);
}
