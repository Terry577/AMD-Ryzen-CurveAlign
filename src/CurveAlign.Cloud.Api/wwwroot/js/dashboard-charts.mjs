// Cockpit charts for the dashboard overview: pure functions mapping data
// to SVG strings. No DOM access, so Node can unit-test them directly;
// the view layer injects the returned markup via innerHTML.

const SERIES_SESSIONS = "#2867e8";
const SERIES_CONTRIBUTIONS = "#158a5b";
const AXIS_TEXT = "#64748b";
const GRID_LINE = "#e2e8f0";
const EMPTY_TEXT = "#94a3b8";

export function escapeHtml(value) {
  return String(value ?? "")
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;");
}

function emptyChart(label, width, height) {
  return `<svg viewBox="0 0 ${width} ${height}" role="img" ` +
    `aria-label="${escapeHtml(label)}" class="chart chart-is-empty">` +
    `<text x="${width / 2}" y="${height / 2}" text-anchor="middle" ` +
    `font-size="12" fill="${EMPTY_TEXT}">暂无数据</text></svg>`;
}

function shortDateLabel(date) {
  // "2026-08-06" → "8/6"; anything unexpected is shown as-is.
  const parts = String(date ?? "").split("-");
  return parts.length === 3
    ? `${Number(parts[1])}/${Number(parts[2])}`
    : String(date ?? "");
}

// Grouped bars for the last N days: 会话 (blue) with 上传 (green) beside
// it. Points: [{ date, sessionCount, contributionCount }].
export function renderDailySeriesChart(points) {
  const width = 640;
  const height = 220;
  const label = "最近 14 天每日会话与硬件数据上传";
  const days = (points ?? []).filter(point =>
    Number.isFinite(point?.sessionCount) &&
    Number.isFinite(point?.contributionCount));
  if (!days.length)
    return emptyChart(label, width, height);

  const padding = { top: 12, right: 8, bottom: 24, left: 36 };
  const innerWidth = width - padding.left - padding.right;
  const innerHeight = height - padding.top - padding.bottom;
  const maxValue = Math.max(
    1,
    ...days.map(day => day.sessionCount));
  const groupWidth = innerWidth / days.length;
  const barWidth = Math.max(2, Math.min(13, (groupWidth - 6) / 2));
  const bottom = padding.top + innerHeight;
  const barTop = value =>
    bottom - (value / maxValue) * innerHeight;

  const parts = [];
  const yTicks = [...new Set([0, Math.ceil(maxValue / 2), maxValue])];
  for (const tick of yTicks) {
    const y = barTop(tick);
    parts.push(
      `<line x1="${padding.left}" y1="${y}" x2="${width - padding.right}" ` +
      `y2="${y}" stroke="${GRID_LINE}" stroke-width="1"/>`,
      `<text x="${padding.left - 6}" y="${y + 3}" text-anchor="end" ` +
      `font-size="10" fill="${AXIS_TEXT}">${tick}</text>`);
  }

  const labelEvery = Math.ceil(days.length / 7);
  days.forEach((day, index) => {
    const groupX = padding.left + index * groupWidth;
    const center = groupX + groupWidth / 2;
    const sessionsX = center - barWidth - 1;
    const contributionsX = center + 1;
    const sessionsHeight = bottom - barTop(day.sessionCount);
    const contributionsHeight = bottom - barTop(day.contributionCount);
    const dateLabel = shortDateLabel(day.date);
    if (day.sessionCount > 0) {
      parts.push(
        `<rect class="chart-bar-sessions" x="${sessionsX}" ` +
        `y="${barTop(day.sessionCount)}" width="${barWidth}" ` +
        `height="${sessionsHeight}" rx="2" fill="${SERIES_SESSIONS}">` +
        `<title>${escapeHtml(dateLabel)} 会话 ${day.sessionCount}</title>` +
        `</rect>`);
    }
    if (day.contributionCount > 0) {
      parts.push(
        `<rect class="chart-bar-contributions" x="${contributionsX}" ` +
        `y="${barTop(day.contributionCount)}" width="${barWidth}" ` +
        `height="${contributionsHeight}" rx="2" ` +
        `fill="${SERIES_CONTRIBUTIONS}">` +
        `<title>${escapeHtml(dateLabel)} 上传 ${day.contributionCount}</title>` +
        `</rect>`);
    }
    if (index % labelEvery === 0) {
      parts.push(
        `<text x="${center}" y="${height - 8}" text-anchor="middle" ` +
        `font-size="9" fill="${AXIS_TEXT}">${escapeHtml(dateLabel)}</text>`);
    }
  });

  return `<svg viewBox="0 0 ${width} ${height}" role="img" ` +
    `aria-label="${label}" class="chart">${parts.join("")}</svg>`;
}

// Horizontal bars for version distribution, sorted desc by the server.
// Slices: [{ clientVersion, sessionCount }].
export function renderVersionDistributionChart(slices) {
  const width = 640;
  const rowHeight = 28;
  const label = "最近 14 天客户端版本分布";
  const rows = (slices ?? []).filter(slice =>
    slice?.clientVersion && Number.isFinite(slice?.sessionCount));
  if (!rows.length)
    return emptyChart(label, width, 120);

  const height = 16 + rows.length * rowHeight;
  const labelWidth = 104;
  const valueWidth = 96;
  const barLeft = labelWidth + 8;
  const barMaxWidth = width - barLeft - valueWidth;
  const total = rows.reduce((sum, row) => sum + row.sessionCount, 0);
  const maxValue = Math.max(1, ...rows.map(row => row.sessionCount));

  const parts = [];
  rows.forEach((row, index) => {
    const y = 8 + index * rowHeight;
    const barWidth = Math.max(
      row.sessionCount > 0 ? 2 : 0,
      (row.sessionCount / maxValue) * barMaxWidth);
    const percent = total > 0
      ? Math.round((row.sessionCount / total) * 100)
      : 0;
    parts.push(
      `<text x="${labelWidth}" y="${y + rowHeight / 2 + 3}" ` +
      `text-anchor="end" font-size="11" fill="${AXIS_TEXT}">` +
      `${escapeHtml(row.clientVersion)}</text>`,
      `<rect class="chart-bar-version" x="${barLeft}" y="${y + 5}" ` +
      `width="${barWidth}" height="${rowHeight - 10}" rx="3" ` +
      `fill="${SERIES_SESSIONS}" fill-opacity="0.85">` +
      `<title>${escapeHtml(row.clientVersion)} ${row.sessionCount} 次（${percent}%）</title>` +
      `</rect>`,
      `<text x="${barLeft + barWidth + 8}" y="${y + rowHeight / 2 + 3}" ` +
      `font-size="11" fill="${AXIS_TEXT}">${row.sessionCount} · ${percent}%</text>`);
  });

  return `<svg viewBox="0 0 ${width} ${height}" role="img" ` +
    `aria-label="${label}" class="chart">${parts.join("")}</svg>`;
}
