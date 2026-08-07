# `src/CurveAlign.Cloud.Api/wwwroot/js/views/ops.mjs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```javascript
function setBackupPill(label, statusClass) {
  opsBackupStatusPill.className = `status-pill ${statusClass}`;
  opsBackupStatusPill.textContent = label;
}

function renderRetention(policies, runs) {
  const latestRuns = new Map();
  // cleanup-runs arrives newest first: the first row per class wins.
  for (const run of runs) {
    if (!latestRuns.has(run.dataClass))
      latestRuns.set(run.dataClass, run);
  }

  rowControls.clear();
  dirtyClasses.clear();
  saveRetentionButton.disabled = true;
  opsRetentionRows.replaceChildren();
  if (!policies.length) {
    opsRetentionRows.append(emptyRow(5, "没有清理策略", true));
    return;
  }

  for (const policy of policies) {
    const label = DATA_CLASS_LABELS[policy.dataClass] ?? policy.dataClass;
    const row = document.createElement("tr");

    const enabledCell = document.createElement("td");
    const enabledInput = document.createElement("input");
    enabledInput.type = "checkbox";
    enabledInput.checked = policy.enabled;
    enabledInput.setAttribute("aria-label", `自动清理${label}`);
    enabledInput.addEventListener("change", () => markDirty(policy.dataClass));
    enabledCell.append(enabledInput);

    const daysCell = document.createElement("td");
    daysCell.classList.add("num");
    const daysInput = document.createElement("input");
    daysInput.type = "number";
    daysInput.min = "1";
    daysInput.max = "3650";
    daysInput.value = String(policy.retentionDays);
    daysInput.className = "ops-days-input";
    daysInput.setAttribute("aria-label", `${label}保留天数`);
    daysInput.addEventListener("change", () => markDirty(policy.dataClass));
    daysCell.append(daysInput);

    const lastRunCell = document.createElement("td");
    renderLastRun(lastRunCell, latestRuns.get(policy.dataClass));

    const action = document.createElement("td");
    const runButton = document.createElement("button");
    runButton.className = "button secondary";
    runButton.type = "button";
    runButton.textContent = "立即清理";
    runButton.addEventListener("click", () =>
      runCleanupNow(policy.dataClass, label, runButton, lastRunCell));
    action.append(runButton);

    rowControls.set(policy.dataClass, { enabledInput, daysInput });
    row.append(
      cell(label),
      enabledCell,
      daysCell,
      lastRunCell,
      action);
    opsRetentionRows.append(row);
  }
}

function renderLastRun(container, run) {
  container.replaceChildren();
  if (!run) {
    container.textContent = "从未执行";
    return;
  }
  const trigger = run.triggeredBy === "manual" ? "手动" : "定时";
  const text = document.createElement("span");
  text.textContent =
    `${formatDate(run.ranAt)} · 删除 ${formatNumber(run.deletedCount)} 条 · ${trigger}`;
  container.append(text);
  if (!run.success)
    container.append(" ", statusPill("失败", "blocked"));
}
```
