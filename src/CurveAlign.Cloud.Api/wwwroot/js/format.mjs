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

export function milliseconds(value) {
  return Number.isFinite(value) ? `${value} ms` : "—";
}

export function microvolts(value) {
  return Number.isFinite(value) ? `±${value / 1000} mV` : "—";
}

export function duration(start, end) {
  const millisecondsValue = Math.max(0, new Date(end) - new Date(start));
  const minutes = Math.floor(millisecondsValue / 60_000);
  const seconds = Math.floor((millisecondsValue % 60_000) / 1000);
  return `${minutes} 分 ${seconds} 秒`;
}
