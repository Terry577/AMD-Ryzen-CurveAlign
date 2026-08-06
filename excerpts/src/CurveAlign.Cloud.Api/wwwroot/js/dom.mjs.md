# `src/CurveAlign.Cloud.Api/wwwroot/js/dom.mjs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```javascript
export function cell(text) {
  const value = document.createElement("td");
  value.textContent = text;
  return value;
}

export function emptyRow(columns, text, compact = false) {
  const row = document.createElement("tr");
  const value = document.createElement("td");
  value.colSpan = columns;
  value.className = compact ? "empty compact" : "empty";
  value.textContent = text;
  row.append(value);
  return row;
}

export function statusPill(label, statusClass) {
  const status = document.createElement("span");
  status.className = `status-pill ${statusClass}`;
  status.textContent = label;
  return status;
}

export function namedStatusCell(label, statusClass) {
  const value = document.createElement("td");
  const status = document.createElement("span");
  status.className = `status-pill ${statusClass}`;
  status.textContent = label;
  value.append(status);
  return value;
}

export function reasonCell(reason) {
  const value = document.createElement("td");
  value.className = "policy-reason";
  value.textContent = reason || "—";
  value.title = reason || "";
  return value;
}

export function detailField(label, value) {
  const field = document.createElement("div");
  field.className = "detail-field";
  const name = document.createElement("span");
  name.textContent = label;
  const content = document.createElement("strong");
  content.textContent = value;
  content.title = value;
  field.append(name, content);
  return field;
}

export function infoRow(label, value) {
  const row = document.createElement("div");
  row.className = "info-row";
  const name = document.createElement("span");
  name.textContent = label;
  const content = document.createElement("strong");
  content.textContent = String(value);
  row.append(name, content);
  return row;
}

export function sectionHeading(text) {
  const heading = document.createElement("h3");
  heading.className = "detail-section-title";
  heading.textContent = text;
  return heading;
}

export function jsonDetails(label, value) {
  const details = document.createElement("details");
  details.className = "json-details";
  const summary = document.createElement("summary");
  summary.textContent = label;
  const pre = document.createElement("pre");
  pre.textContent = JSON.stringify(value, null, 2);
  details.append(summary, pre);
  return details;
}

export function rawJsonDetails(label, value) {
  const details = document.createElement("details");
  details.className = "json-details raw-calculation-json";
  const summary = document.createElement("summary");
  summary.textContent = label;
  const pre = document.createElement("pre");
  pre.textContent = "展开后显示 JSON";
  let rendered = false;
  details.addEventListener("toggle", () => {
    if (!details.open || rendered)
      return;
    rendered = true;
    try {
      const parsed = typeof value === "string" ? JSON.parse(value) : value;
      pre.textContent = JSON.stringify(parsed, null, 2);
    } catch {
      pre.textContent = String(value ?? "");
    }
  });
  details.append(summary, pre);
  return details;
}

export function actionCell(label, action) {
  const value = document.createElement("td");
  const button = document.createElement("button");
  button.type = "button";
  button.className = "link-button";
  button.textContent = label;
  button.addEventListener("click", action);
  value.append(button);
  return value;
}

export function diagnosticCodeCell(value) {
  const container = document.createElement("td");
  const code = document.createElement("code");
  code.className = "diagnostic-code";
  code.textContent = value;
  container.append(code);
  return container;
}
```
