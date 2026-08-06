# `src/CurveAlign.Cloud.Api/wwwroot/js/views/protocol.mjs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```javascript
function renderProfile(profile) {
  const customized = profile.source === "database";
  profileSourcePill.className =
    `status-pill ${customized ? "warning" : "neutral"}`;
  profileSourcePill.textContent = customized ? "自定义配置" : "默认配置";
  profileSourceText.textContent = customized
    ? `更新于 ${formatDate(profile.updatedAt)}` +
      (profile.updatedBy ? ` · 操作人 ${profile.updatedBy}` : "")
    : "当前使用服务端内置默认值，保存档案后转为自定义配置。";
  profileMinimumOffset.value = profile.minimumOffset;
  profileVoltageTolerance.value = profile.voltageToleranceMicrovolts;
  profileSettle.value = profile.settleMilliseconds;
  profileSampleInterval.value = profile.sampleIntervalMilliseconds;
  profileSampleWindow.value = profile.sampleWindowMilliseconds;
  profileMinimumValidSamples.value = profile.minimumValidSamples;
  profileMaximumStddev.value = profile.maximumStandardDeviationMicrovolts;
  profileUseLightWorkload.checked = profile.useLightWorkload;
  protocolProfileError.textContent = "";
}

function renderCatalog(entries) {
  catalogEntries = entries;
  fmaxCatalogRows.replaceChildren();
  if (!entries.length) {
    fmaxCatalogRows.append(emptyRow(7, "内嵌目录为空", true));
    return;
  }
  for (const entry of entries) {
    const row = document.createElement("tr");
    const status = entry.embeddedModel === null
      ? ["自定义", "warning"]
      : entry.overridden
        ? ["已覆盖", "warning"]
        : ["内嵌", "neutral"];
    row.append(
      modelCell(entry.displayModel, entry.cpuModelKey),
      cell(formatFmaxCell(entry.embeddedStandardFmaxMhz)),
      cell(formatTopologyCell(
        entry.embeddedCcdCount,
        entry.embeddedCoreCount)),
      cell(entry.overridden ? `${entry.standardFmaxMhz} MHz` : "—"),
      cell(entry.overridden
        ? `${entry.ccdCount} CCD · ${entry.coreCount} 核`
        : "—"),
      statusCellFor(...status),
      catalogActionsCell(entry));
    fmaxCatalogRows.append(row);
  }
}

function formatFmaxCell(value) {
  return value === null || value === undefined ? "—" : `${value} MHz`;
}

function formatTopologyCell(ccdCount, coreCount) {
  return ccdCount === null || ccdCount === undefined
    ? "—"
    : `${ccdCount} CCD · ${coreCount} 核`;
}

function statusCellFor(label, statusClass) {
  const value = document.createElement("td");
  value.append(statusPill(label, statusClass));
  return value;
}

function catalogActionsCell(entry) {
  const value = document.createElement("td");
  const actions = document.createElement("div");
  actions.className = "inline-actions";

  const editButton = document.createElement("button");
  editButton.type = "button";
  editButton.className = "link-button";
  editButton.textContent = entry.overridden ? "编辑覆盖" : "新增覆盖";
  editButton.addEventListener("click", () => openOverrideDialog(entry));
  actions.append(editButton);

  if (entry.overridden) {
    const deleteButton = document.createElement("button");
    deleteButton.type = "button";
    deleteButton.className = "link-button";
    deleteButton.textContent = "删除覆盖";
    deleteButton.addEventListener(
      "click",
      () => deleteOverride(entry));
    actions.append(deleteButton);
  }

  value.append(actions);
  return value;
}

function renderQueries(queries) {
  fmaxQueryRows.replaceChildren();
  if (!queries.length) {
    fmaxQueryRows.append(
      emptyRow(4, "暂无未匹配型号，目录已覆盖所有客户端查询", true));
    return;
  }
  for (const query of queries) {
    const row = document.createElement("tr");
    row.append(
      modelCell(query.displayModel, query.cpuModelKey),
      cell(formatNumber(query.queryCount)),
      cell(formatDate(query.lastSeenAt)),
      queryActionsCell(query));
    fmaxQueryRows.append(row);
  }
}

function queryActionsCell(query) {
  const value = document.createElement("td");
  const actions = document.createElement("div");
  actions.className = "inline-actions";

  const adoptButton = document.createElement("button");
  adoptButton.type = "button";
  adoptButton.className = "link-button";
  adoptButton.textContent = "加入目录";
  adoptButton.addEventListener("click", () => {
    const existing = catalogEntries.find(
      entry => entry.cpuModelKey === query.cpuModelKey);
    openOverrideDialog(existing ?? null, query.displayModel);
  });

  const deleteButton = document.createElement("button");
  deleteButton.type = "button";
  deleteButton.className = "link-button";
  deleteButton.textContent = "删除记录";
  deleteButton.addEventListener("click", () => deleteQuery(query));

  actions.append(adoptButton, deleteButton);
  value.append(actions);
  return value;
}
```
