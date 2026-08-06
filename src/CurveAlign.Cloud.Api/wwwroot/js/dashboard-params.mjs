import { isModernClientVersion } from "./admin-contribution.mjs";
import { emptyCurrentVersionScope, state } from "./state.mjs";

export function currentVersions(versions) {
  return [...new Set((versions ?? [])
    .map(item => item.clientVersion)
    .filter(Boolean)
    .filter(isModernClientVersion))].sort((left, right) =>
    right.localeCompare(left, undefined, { numeric: true }));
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

export function dashboardVersionParameters(parameters = {}) {
  return currentVersionsParameter(
    state.dashboardVersionFilter,
    state.availableDashboardVersions,
    parameters);
}
