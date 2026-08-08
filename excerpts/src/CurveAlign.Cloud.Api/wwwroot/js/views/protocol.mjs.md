# `src/CurveAlign.Cloud.Api/wwwroot/js/views/protocol.mjs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```javascript
function renderCatalog(entries) {
  catalogEntries = Array.isArray(entries) ? entries : [];
  applyCatalogView();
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
  queryEntries = Array.isArray(queries) ? queries : [];
  applyQueryView();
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
