# `src/CurveAlign.Cloud.Api/wwwroot/js/alerts.mjs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```javascript
function renderAlerts(alerts) {
  alertBanner.replaceChildren();
  // No placeholder: the whole banner leaves the layout without alerts.
  alertBanner.hidden = alerts.length === 0;
  for (const alert of alerts) {
    const critical = alert.severity === "critical";
    const item = document.createElement("div");
    item.className = `alert-item ${critical ? "critical" : "warning"}`;
    const severity = document.createElement("span");
    severity.className = "alert-severity";
    severity.textContent = critical ? "严重" : "警告";
    const message = document.createElement("span");
    message.className = "alert-message";
    message.textContent = alert.message;
    item.append(severity, message);
    alertBanner.append(item);
  }
}
```
