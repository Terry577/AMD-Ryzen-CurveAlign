# `src/CurveAlign.Cloud.Api/wwwroot/js/state.mjs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```javascript
export function loadDashboardVersionFilter() {
  try {
    const raw = window.sessionStorage.getItem(
      "curvealign.dashboard.versions.v2");
    if (raw == null)
      return undefined;
    const value = JSON.parse(raw);
    if (value === "all")
      return null;
    return Array.isArray(value) && value.length
      ? new Set(value.filter(item => typeof item === "string"))
      : undefined;
  } catch {
    return undefined;
  }
}

export function saveDashboardVersionFilter() {
  try {
    if (state.dashboardVersionFilter?.size) {
      window.sessionStorage.setItem(
        "curvealign.dashboard.versions.v2",
        JSON.stringify([...state.dashboardVersionFilter]));
    } else if (state.dashboardVersionFilter === null) {
      window.sessionStorage.setItem(
        "curvealign.dashboard.versions.v2",
        JSON.stringify("all"));
    } else {
      window.sessionStorage.removeItem("curvealign.dashboard.versions.v2");
    }
  } catch {
    // Filtering still works for this page even if session storage is blocked.
  }
}
```
