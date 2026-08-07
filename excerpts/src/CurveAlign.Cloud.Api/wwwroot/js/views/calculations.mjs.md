# `src/CurveAlign.Cloud.Api/wwwroot/js/views/calculations.mjs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```javascript
function updateCalculationListFooter() {
  calculationListCount.textContent =
    `已加载 ${formatNumber(state.calculationSessions.length)} 条`;
  calculationLoadMore.hidden = !calculationHasMore;
}

export function calculationStatusCell(status, errorCode = null) {
  const normalized = String(status ?? "").toLowerCase();
  const names = {
    running: "运行中",
    completed: "已完成",
    aborted: "已中止",
    cancelled: "已取消"
  };
  const classes = {
    running: "warning",
    completed: "allowed",
    aborted: "blocked",
    cancelled: "neutral"
  };
  const value = namedStatusCell(
    names[normalized] || status || "未知",
    classes[normalized] || "neutral");
  if (errorCode)
    value.title = errorCode;
  return value;
}

function calculationContributionSection(detail) {
  const view = buildCalculationContributionView(detail);
  const analysis = view.analysis;
  const summary = document.createElement("div");
  summary.className = "detail-grid contribution-summary";
  summary.append(
    detailField("曲线来源",
      view.isFinal ? "服务器最终结果" : "已确认的客户端证据"),
    detailField("实际 FMax 档位", formatNumber(view.fmaxValues.length)),
    detailField("已确认曲线点", formatNumber(view.pointCount)),
    detailField("已观测覆盖率", analysis?.expectedPointCount
      ? `${(analysis.completenessRatio * 100).toFixed(1)}%`
      : "—"),
    detailField("数据异常", analysis?.issueCount
      ? `${formatNumber(analysis.issueCount)} 项`
      : "未发现"),
    detailField("CCD", view.ccdIndexes.length
      ? view.ccdIndexes.map(index => `CCD${index}`).join("、")
      : "—"),
    detailField("已取得阶段", view.phases.length
      ? view.phases.map(researchPhaseName).join("、")
      : "—")
  );

  const note = document.createElement("p");
  note.className = "scope-notice contribution-chart-note";
  note.textContent = view.isFinal
    ? "曲线直接使用服务器最终结果：横轴为 SMU 实际回读 FMax，纵轴为两个稳定采样窗口聚合后的代表电压；不同 CCD 与阶段不会混合平均。"
    : "会话尚未完成。下图只重建服务器已经确认的成对稳定采样窗口，未确认的数据不会进入曲线。";

  return [
    sectionHeading("主动送测进度与电压曲线"),
    summary,
    note,
    createContributionQualityPanel(view),
    createContributionChartExplorer(view, detail?.session?.id),
    sectionHeading(`已确认送测点（${formatNumber(view.pointCount)}）`),
    createCalculationContributionTable(view.points)
  ];
}

function contributionIssueSummary(issues) {
  const names = {
    missing_requested_fmax: "缺失请求档",
    unexpected_requested_fmax: "额外请求档",
    duplicate_requested_fmax: "重复请求档",
    missing_actual_fmax: "缺失频点",
    unexpected_actual_fmax: "额外频点",
    duplicate_actual_fmax: "重复回读",
    missing_zero_offset_match: "缺少 CO=0 基准",
    invalid_points: "无效数据",
    no_points: "无数据"
  };
  return [...new Set(issues.map(issue => names[issue.code] || issue.code))]
    .join("、");
}

function createCalculationContributionTable(points) {
  const wrapper = document.createElement("div");
  wrapper.className = "table-wrap embedded-table";
  const table = document.createElement("table");
  const head = document.createElement("thead");
  const headRow = document.createElement("tr");
  for (const title of [
    "请求 FMax", "实际 FMax", "阶段", "CCD", "实际 CO", "代表电压", "样本", "来源"
  ]) {
    const header = document.createElement("th");
    header.textContent = title;
    headRow.append(header);
  }
  head.append(headRow);
  const body = document.createElement("tbody");
  const ordered = [...points].sort((left, right) =>
    left.fmaxMhz - right.fmaxMhz ||
    researchPhaseOrder(left.phase) - researchPhaseOrder(right.phase) ||
    left.ccdIndex - right.ccdIndex);
  for (const point of ordered) {
    const row = document.createElement("tr");
    row.append(
      cell(formatFmax(numberOrNaN(point.requestedFmaxMhz))),
      cell(formatFmax(point.fmaxMhz)),
      cell(researchPhaseName(point.phase)),
      cell(`CCD${point.ccdIndex}`),
      cell(point.minimumCoValue === point.maximumCoValue
        ? String(point.minimumCoValue)
        : `${point.minimumCoValue}…${point.maximumCoValue}`),
      cell(voltage(point.representativeMicrovolts)),
      cell(formatNumber(point.sampleCount)),
      cell(point.source === "final_result" ? "最终结果" : "确认 evidence"));
    body.append(row);
  }
  if (!body.childElementCount)
    body.append(emptyRow(8, "尚未形成可绘制的稳定送测点", true));
  table.append(head, body);
  wrapper.append(table);
  return wrapper;
}

function calculationStatusName(status) {
  return {
    running: "运行中",
    completed: "已完成",
    aborted: "已中止",
    cancelled: "已取消"
  }[String(status ?? "").toLowerCase()] || status || "未知";
}

function calculationActionName(value) {
  return {
    measure_voltage_window: "写入参数并采集电压窗口",
    await_user_decision: "等待用户决定",
    complete: "计算完成并恢复",
    abort: "终止并恢复"
  }[value] || value || "未知动作";
}

function calculationEvidenceName(value) {
  return {
    voltage_window: "硬件回读与原始电压窗口",
    user_decision: "用户决定",
    cancel: "客户端取消"
  }[value] || value;
}

function calculationHashRow(label, value) {
  const row = document.createElement("div");
  const name = document.createElement("span");
  name.textContent = label;
  const code = document.createElement("code");
  code.textContent = value || "—";
  code.title = value || "";
  row.append(name, code);
  return row;
}
```
