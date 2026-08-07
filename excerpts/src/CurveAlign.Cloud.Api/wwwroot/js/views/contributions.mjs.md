# `src/CurveAlign.Cloud.Api/wwwroot/js/views/contributions.mjs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```javascript
function contributionProgressValue(session) {
  let percent = Number(
    session.progressPercent ?? session.currentProgressPercent);
  if (!Number.isFinite(percent) &&
      String(session.status).toLowerCase() === "completed") {
    percent = 100;
  }
  return Number.isFinite(percent) ? percent : -1;
}

function updateContributionListFooter() {
  contributionListCount.textContent =
    `已加载 ${formatNumber(state.contributionSessions.length)} 条`;
  contributionLoadMore.hidden = !contributionHasMore;
}

function renderContributionStatusSummary(sessions) {
  const counts = sessions.reduce((result, session) => {
    const status = String(session.status ?? "").toLowerCase();
    result[status] = (result[status] ?? 0) + 1;
    return result;
  }, {});
  contributionSessionTotal.textContent = formatNumber(sessions.length);
  contributionSessionRunning.textContent = formatNumber(
    counts.running ?? 0);
  contributionSessionCompleted.textContent = formatNumber(
    counts.completed ?? 0);
  contributionSessionInterrupted.textContent = formatNumber(
    (counts.aborted ?? 0) + (counts.cancelled ?? 0));
}

function contributionProgressCell(session) {
  const tableCell = document.createElement("td");
  const wrapper = document.createElement("div");
  wrapper.className = "contribution-progress";
  let percent = Number(
    session.progressPercent ?? session.currentProgressPercent);
  if (!Number.isFinite(percent) &&
      String(session.status).toLowerCase() === "completed") {
    percent = 100;
  }
  if (!Number.isFinite(percent)) {
    wrapper.textContent = `${formatNumber(session.currentSequence + 1)} 步`;
    tableCell.append(wrapper);
    return tableCell;
  }
  percent = Math.max(0, Math.min(100, percent));
  const label = document.createElement("strong");
  label.textContent = `${percent.toFixed(percent % 1 ? 1 : 0)}%`;
  const progress = document.createElement("progress");
  progress.max = 100;
  progress.value = percent;
  progress.setAttribute("aria-label", `送测进度 ${percent}%`);
  wrapper.append(label, progress);
  tableCell.append(wrapper);
  return tableCell;
}
```
