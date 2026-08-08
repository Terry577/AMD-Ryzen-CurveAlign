# `src/CurveAlign.Cloud.Api/wwwroot/js/views/nodes.mjs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```javascript
function actionButton(label, handler) {
  const button = document.createElement("button");
  button.type = "button";
  button.className = "button secondary";
  button.textContent = label;
  button.addEventListener("click", handler);
  return button;
}

function formatHost(host) {
  return String(host).includes(":") ? `[${host}]` : host;
}
```
