# `src/CurveAlign.Cloud.Api/wwwroot/js/views/legacy-sessions.mjs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```javascript
function measurementTable(measurements, sampleInspector, detailScope = null) {
  const wrapper = document.createElement("div");
  wrapper.className = "table-wrap embedded-table";
  const table = document.createElement("table");
  const head = document.createElement("thead");
  const headRow = document.createElement("tr");
  for (const title of ["序号", "CCD / 核心", "阶段", "结果", "轮次", "FMax", "CO", "代表电压", "样本", ""]) {
    const header = document.createElement("th");
    header.textContent = title;
    headRow.append(header);
  }
  head.append(headRow);
  const body = document.createElement("tbody");
  for (const measurement of measurements) {
    const row = document.createElement("tr");
    row.append(
      cell(String(measurement.sequenceNumber)),
      cell(`CCD${measurement.ccdIndex} / ${measurement.coreIndex}`),
      cell(stageName(measurement.stage)),
      cell(measurement.carriedForward
        ? "沿用"
        : measurement.isSelected ? "选中" : "候选"),
      cell(measurement.roundIndex == null ? "—" : String(measurement.roundIndex)),
      cell(formatFmax(measurement.fmaxMhz)),
      cell(String(measurement.coValue)),
      cell(voltage(measurement.representativeMicrovolts)),
      cell(formatNumber(measurement.sampleCount)),
      actionCell(
        "原始样本",
        () => showMeasurement(measurement.id, sampleInspector, detailScope))
    );
    body.append(row);
  }
  table.append(head, body);
  wrapper.append(table);
  return wrapper;
}

function stageName(stage) {
  return {
    baseline_zero: "CO=0 基准",
    ranking_baseline: "逐核排名基准",
    alignment_candidate: "对齐候选",
    alignment_final: "最终对齐",
    extreme_alignment: "极限测试起始档",
    extreme_step: "极限测试步进"
  }[stage] || stage;
}
```
