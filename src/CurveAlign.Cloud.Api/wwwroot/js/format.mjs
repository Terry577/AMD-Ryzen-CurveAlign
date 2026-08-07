export function formatNumber(value) {
  return new Intl.NumberFormat("zh-CN").format(value ?? 0);
}

export function formatDate(value) {
  return value
    ? new Intl.DateTimeFormat("zh-CN", {
        dateStyle: "medium",
        timeStyle: "medium"
      }).format(new Date(value))
    : "—";
}

export function voltage(microvolts) {
  return Number.isFinite(microvolts)
    ? `${(microvolts / 1_000_000).toFixed(4)} V`
    : "—";
}

export function formatFmax(value) {
  return Number.isFinite(value) ? `${value} MHz` : "未知";
}

export function formatBytes(bytes) {
  if (!Number.isFinite(bytes) || bytes < 0)
    return "—";
  const units = ["B", "KB", "MB", "GB", "TB"];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit += 1;
  }
  const rounded = unit === 0 || value >= 100
    ? String(Math.round(value))
    : value.toFixed(1);
  return `${rounded} ${units[unit]}`;
}

export function formatUptime(seconds) {
  if (!Number.isFinite(seconds) || seconds < 0)
    return "—";
  const days = Math.floor(seconds / 86_400);
  const hours = Math.floor((seconds % 86_400) / 3_600);
  const minutes = Math.floor((seconds % 3_600) / 60);
  if (days > 0)
    return `${days} 天 ${hours} 小时`;
  if (hours > 0)
    return `${hours} 小时 ${minutes} 分`;
  return `${minutes} 分 ${Math.floor(seconds % 60)} 秒`;
}

export function numberOrNaN(value) {
  return value === null || value === undefined || value === ""
    ? Number.NaN
    : Number(value);
}

export function parseJson(value) {
  try {
    return typeof value === "string" ? JSON.parse(value) : value;
  } catch {
    return {};
  }
}

export function formatFmaxRange(range) {
  const minimum = Number(range?.minimumMhz ?? range?.minimum);
  const maximum = Number(range?.maximumMhz ?? range?.maximum);
  if (!Number.isFinite(minimum) || !Number.isFinite(maximum)) {
    return "—";
  }
  return minimum === maximum
    ? formatFmax(minimum)
    : `${minimum}–${maximum} MHz`;
}

export function abbreviatedHash(value) {
  const normalized = String(value ?? "");
  return normalized.length > 28
    ? `${normalized.slice(0, 14)}…${normalized.slice(-10)}`
    : normalized || "—";
}

export function abbreviatedDeviceId(deviceId) {
  const value = String(deviceId ?? "");
  return value.length > 24
    ? `${value.slice(0, 12)}…${value.slice(-8)}`
    : value || "—";
}
