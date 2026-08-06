// FMax / measured-voltage curve chart (SVG) shared by the research
// submission detail and the contribution chart explorer.

import { voltage } from "./format.mjs";

export function createResearchCurveChart(curvePoints) {
  const shell = document.createElement("div");
  shell.className = "research-chart-shell";
  const valid = curvePoints.filter(point =>
    Number.isFinite(point.fmaxMhz) &&
    Number.isFinite(point.representativeMicrovolts) &&
    Number.isInteger(point.ccdIndex));
  if (!valid.length) {
    const empty = document.createElement("div");
    empty.className = "chart-empty";
    empty.textContent = "尚未收到可绘制的电压数据";
    shell.append(empty);
    return shell;
  }

  const ccdIndexes = [...new Set(valid.map(point => point.ccdIndex))]
    .sort((left, right) => left - right);
  for (const ccdIndex of ccdIndexes) {
    const ccdPoints = valid.filter(point => point.ccdIndex === ccdIndex);
    const series = groupResearchCurveSeries(ccdPoints);
    const group = document.createElement("section");
    group.className = "research-chart-ccd";
    if (ccdIndexes.length > 1) {
      const title = document.createElement("h4");
      title.textContent = `CCD${ccdIndex}`;
      group.append(title);
    }
    const legend = document.createElement("div");
    legend.className = "research-chart-legend";
    for (const item of series) {
      const entry = document.createElement("span");
      entry.className = "legend-item";
      const swatch = document.createElement("span");
      swatch.className =
        `legend-swatch series-color-${item.colorIndex} ` +
        `series-phase-${normalizeResearchPhase(item.phase)
          .replaceAll("_", "-")}`;
      const label = document.createElement("span");
      label.textContent =
        `${researchPhaseName(item.phase)} · ${researchSeriesCoLabel(item)}`;
      entry.append(swatch, label);
      legend.append(entry);
    }
    group.append(legend, renderResearchCurveSvg(ccdPoints, series));
    shell.append(group);
  }
  return shell;
}

export function groupResearchCurveSeries(points) {
  const groups = new Map();
  const ccdIndexes = [...new Set(points.map(point => point.ccdIndex))]
    .sort((left, right) => left - right);
  for (const point of points) {
    const phase = normalizeResearchPhase(point.phase);
    const key = `${phase}:${point.ccdIndex}`;
    if (!groups.has(key)) {
      groups.set(key, {
        phase,
        ccdIndex: point.ccdIndex,
        colorIndex: researchSeriesColorIndex(
          phase, point.ccdIndex, ccdIndexes),
        points: []
      });
    }
    groups.get(key).points.push(point);
  }
  return [...groups.values()]
    .sort((left, right) =>
      researchPhaseOrder(left.phase) - researchPhaseOrder(right.phase) ||
      left.ccdIndex - right.ccdIndex)
    .map(series => ({
      ...series,
      points: series.points.sort(
        (left, right) => left.fmaxMhz - right.fmaxMhz)
    }));
}

export function researchPhaseOrder(phase) {
  return {
    zero_offset: 0,
    aligned: 1,
    aligned_minus_4: 2,
    aligned_minus_8: 3
  }[normalizeResearchPhase(phase)] ?? 99;
}

export function researchSeriesColorIndex(phase) {
  return {
    zero_offset: 0,
    aligned: 4,
    aligned_minus_4: 2,
    aligned_minus_8: 6
  }[normalizeResearchPhase(phase)] ?? 7;
}

export function researchSeriesCoLabel(series) {
  const minimum = Math.min(...series.points.map(point =>
    Number.isFinite(point.minimumCoValue) ? point.minimumCoValue : 0));
  const maximum = Math.max(...series.points.map(point =>
    Number.isFinite(point.maximumCoValue) ? point.maximumCoValue : 0));
  return minimum === maximum
    ? `实际 CO ${minimum}`
    : `实际 CO ${minimum}…${maximum}`;
}

export function renderResearchCurveSvg(points, series) {
  const namespace = "http://www.w3.org/2000/svg";
  const width = 920;
  const height = 430;
  const margin = { top: 24, right: 26, bottom: 58, left: 78 };
  const plotWidth = width - margin.left - margin.right;
  const plotHeight = height - margin.top - margin.bottom;
  const xValues = points.map(point => point.fmaxMhz);
  const yValues = points.map(point => point.representativeMicrovolts / 1_000_000);
  let xMinimum = Math.min(...xValues);
  let xMaximum = Math.max(...xValues);
  let yMinimum = Math.min(...yValues);
  let yMaximum = Math.max(...yValues);
  if (xMinimum === xMaximum) {
    xMinimum -= 25;
    xMaximum += 25;
  }
  const yPadding = Math.max(0.002, (yMaximum - yMinimum) * 0.08);
  yMinimum -= yPadding;
  yMaximum += yPadding;

  const scaleX = value =>
    margin.left + (value - xMinimum) / (xMaximum - xMinimum) * plotWidth;
  const scaleY = value =>
    margin.top + (yMaximum - value) / (yMaximum - yMinimum) * plotHeight;

  const svg = document.createElementNS(namespace, "svg");
  svg.classList.add("research-chart");
  svg.setAttribute("viewBox", `0 0 ${width} ${height}`);
  svg.setAttribute("role", "img");
  svg.setAttribute(
    "aria-label",
    "横轴为 FMax MHz、纵轴为实测电压 V 的四阶段送测曲线");

  const xTicks = createLinearTicks(xMinimum, xMaximum, 8);
  const yTicks = createLinearTicks(yMinimum, yMaximum, 6);
  for (const tick of xTicks) {
    const x = scaleX(tick);
    svg.append(
      svgLine(x, margin.top, x, margin.top + plotHeight, "chart-grid-line"),
      svgText(x, margin.top + plotHeight + 20, String(Math.round(tick)),
        "chart-label", "middle"));
  }
  for (const tick of yTicks) {
    const y = scaleY(tick);
    svg.append(
      svgLine(margin.left, y, margin.left + plotWidth, y, "chart-grid-line"),
      svgText(margin.left - 10, y + 4, tick.toFixed(4),
        "chart-label", "end"));
  }
  svg.append(
    svgLine(
      margin.left, margin.top + plotHeight,
      margin.left + plotWidth, margin.top + plotHeight,
      "chart-axis"),
    svgLine(
      margin.left, margin.top,
      margin.left, margin.top + plotHeight,
      "chart-axis"),
    svgText(
      margin.left + plotWidth / 2, height - 14,
      "FMax（MHz）", "chart-axis-title", "middle")
  );
  const yTitle = svgText(18, margin.top + plotHeight / 2,
    "实测电压（V）", "chart-axis-title", "middle");
  yTitle.setAttribute(
    "transform",
    `rotate(-90 18 ${margin.top + plotHeight / 2})`);
  svg.append(yTitle);

  for (const item of series) {
    const polyline = document.createElementNS(namespace, "polyline");
    polyline.classList.add("chart-line");
    polyline.classList.add(`series-color-${item.colorIndex}`);
    polyline.classList.add(
      `series-phase-${normalizeResearchPhase(item.phase).replaceAll("_", "-")}`);
    polyline.setAttribute(
      "points",
      item.points.map(point =>
        `${scaleX(point.fmaxMhz).toFixed(2)},` +
        `${scaleY(point.representativeMicrovolts / 1_000_000).toFixed(2)}`)
        .join(" "));
    svg.append(polyline);
    for (const point of item.points) {
      const circle = document.createElementNS(namespace, "circle");
      circle.classList.add("chart-point");
      circle.classList.add(`series-color-${item.colorIndex}`);
      circle.classList.add(
        `series-phase-${normalizeResearchPhase(item.phase).replaceAll("_", "-")}`);
      circle.setAttribute("cx", scaleX(point.fmaxMhz).toFixed(2));
      circle.setAttribute(
        "cy",
        scaleY(point.representativeMicrovolts / 1_000_000).toFixed(2));
      circle.setAttribute("r", "4");
      const title = document.createElementNS(namespace, "title");
      title.textContent =
        `${researchPhaseName(item.phase)} · CCD${item.ccdIndex} · ` +
        `${point.fmaxMhz} MHz · ${voltage(point.representativeMicrovolts)}`;
      circle.append(title);
      svg.append(circle);
    }
  }
  return svg;
}

export function svgLine(x1, y1, x2, y2, className) {
  const line = document.createElementNS(
    "http://www.w3.org/2000/svg", "line");
  line.setAttribute("x1", x1);
  line.setAttribute("y1", y1);
  line.setAttribute("x2", x2);
  line.setAttribute("y2", y2);
  line.classList.add(className);
  return line;
}

export function svgText(x, y, value, className, anchor) {
  const text = document.createElementNS(
    "http://www.w3.org/2000/svg", "text");
  text.setAttribute("x", x);
  text.setAttribute("y", y);
  text.setAttribute("text-anchor", anchor);
  text.classList.add(className);
  text.textContent = value;
  return text;
}

export function createLinearTicks(minimum, maximum, divisions) {
  return Array.from(
    { length: divisions + 1 },
    (_, index) => minimum + (maximum - minimum) * index / divisions);
}

export function normalizeResearchPhase(phase) {
  return phase === "baseline_zero" ? "zero_offset" : phase;
}

export function researchPhaseName(phase) {
  return {
    zero_offset: "CO=0",
    baseline_zero: "CO=0",
    aligned: "对齐后",
    aligned_minus_4: "对齐后 -4",
    aligned_minus_8: "对齐后 -8"
  }[phase] || phase || "未知阶段";
}

