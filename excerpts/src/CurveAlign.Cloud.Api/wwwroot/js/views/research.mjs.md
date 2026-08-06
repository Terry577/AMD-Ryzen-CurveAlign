# `src/CurveAlign.Cloud.Api/wwwroot/js/views/research.mjs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```javascript
function formatResearchProgress(submission) {
  const completed = submission.pointCount ??
    submission.completedFmaxCount ??
    submission.completedStepCount ??
    submission.completedPoints;
  const rangeCount =
    Number.isFinite(submission.fmaxStartMhz) &&
    Number.isFinite(submission.fmaxEndMhz) &&
    Number.isFinite(submission.fmaxStepMhz) &&
    submission.fmaxStepMhz > 0
      ? Math.floor(
        (submission.fmaxEndMhz - submission.fmaxStartMhz) /
        submission.fmaxStepMhz) + 1
      : null;
  const expected = submission.expectedFmaxCount ??
    submission.expectedStepCount ??
    submission.expectedPoints ??
    (rangeCount == null
      ? null
      : rangeCount * contributionPhaseCount(submission.clientVersion));
  const status = {
    completed: "已完成",
    running: "进行中",
    interrupted: "已中断",
    cancelled: "已取消",
    failed: "失败"
  }[String(submission.status).toLowerCase()] || submission.status || "未完成";
  if (Number.isFinite(completed) && Number.isFinite(expected) && expected > 0)
    return `${completed} / ${expected} · ${status}`;
  return status;
}

function createResearchPointTable(points, inspector) {
  const wrapper = document.createElement("div");
  wrapper.className = "table-wrap embedded-table";
  const table = document.createElement("table");
  const head = document.createElement("thead");
  const headRow = document.createElement("tr");
  for (const title of [
    "FMax", "阶段", "CCD / 核心", "参考核 CO", "全核实际 CO",
    "代表电压", "样本", "采集时间", ""
  ]) {
    const header = document.createElement("th");
    header.textContent = title;
    headRow.append(header);
  }
  head.append(headRow);

  const body = document.createElement("tbody");
  const orderedPoints = [...points].sort((left, right) =>
    left.fmaxMhz - right.fmaxMhz ||
    researchPhaseOrder(left.phase) - researchPhaseOrder(right.phase));
  for (const point of orderedPoints) {
    for (const measurement of point.measurements ?? []) {
      const row = document.createElement("tr");
      const coValue = researchCoValue(point, measurement);
      row.append(
        cell(formatFmax(point.fmaxMhz)),
        cell(researchPhaseName(point.phase)),
        cell(measurement.coreIndex == null
          ? `CCD${measurement.ccdIndex} 汇总`
          : `CCD${measurement.ccdIndex} / ${measurement.coreIndex}`),
        cell(String(coValue)),
        researchCoLayoutCell(point.coOffsets),
        cell(voltage(measurement.representativeMicrovolts)),
        cell(formatNumber(measurement.sampleCount)),
        cell(formatDate(point.capturedAt)),
        actionCell("原始样本", () =>
          renderResearchSamples(point, measurement, coValue, inspector))
      );
      body.append(row);
    }
  }
  if (!body.childElementCount)
    body.append(emptyRow(9, "尚未收到逐核数据", true));
  table.append(head, body);
  wrapper.append(table);
  return wrapper;
}

function researchCoLayoutCell(offsets) {
  const value = document.createElement("td");
  value.className = "research-co-layout";
  value.textContent = formatResearchCoLayout(offsets);
  return value;
}

function formatResearchCoLayout(offsets) {
  const ordered = Array.isArray(offsets)
    ? [...offsets].sort((left, right) =>
      Number(left.ccdIndex) - Number(right.ccdIndex) ||
      Number(left.coreIndex) - Number(right.coreIndex))
    : [];
  if (!ordered.length)
    return "—";
  const groups = new Map();
  for (const offset of ordered) {
    const ccdIndex = Number(offset.ccdIndex);
    if (!groups.has(ccdIndex))
      groups.set(ccdIndex, []);
    groups.get(ccdIndex).push(
      `${Number(offset.coreIndex)}:${Number(offset.coValue)}`);
  }
  return [...groups.entries()]
    .map(([ccdIndex, values]) => `CCD${ccdIndex} ${values.join(" · ")}`)
    .join("  |  ");
}

function renderResearchSamples(point, measurement, coValue, target) {
  const location = measurement.coreIndex == null
    ? `CCD${measurement.ccdIndex} 汇总`
    : `CCD${measurement.ccdIndex} 核心 ${measurement.coreIndex}`;
  const heading = sectionHeading(
    `${formatFmax(point.fmaxMhz)} · ${researchPhaseName(point.phase)} · ` +
    location);
  const summary = document.createElement("div");
  summary.className = "detail-grid sample-summary";
  summary.append(
    detailField("CO", String(coValue)),
    detailField("代表电压", voltage(measurement.representativeMicrovolts)),
    detailField("样本数量", formatNumber(measurement.sampleCount)),
    detailField("采集时间", formatDate(point.capturedAt))
  );
  const samples = measurement.samplesMicrovolts ?? [];
  const chart = createSparkline(samples);
  const raw = document.createElement("textarea");
  raw.className = "raw-samples";
  raw.readOnly = true;
  raw.value = samples.map((sample, index) =>
    `${index}\t${sample}\t${(sample / 1_000_000).toFixed(6)} V`).join("\n");
  target.replaceChildren(heading, summary, chart, raw);
  target.scrollIntoView({ behavior: "smooth", block: "nearest" });
}

function researchCoValue(point, measurement) {
  if (normalizeResearchPhase(point.phase) === "zero_offset")
    return 0;
  const offsets = point.coOffsets ?? [];
  if (measurement.coreIndex == null)
    return "—";
  return offsets.find(offset =>
    offset.ccdIndex === measurement.ccdIndex &&
    offset.coreIndex === measurement.coreIndex)?.coValue ?? "—";
}

function countResearchMeasurements(points) {
  return (points ?? []).reduce(
    (total, point) => total + (point.measurements?.length ?? 0),
    0);
}
```
