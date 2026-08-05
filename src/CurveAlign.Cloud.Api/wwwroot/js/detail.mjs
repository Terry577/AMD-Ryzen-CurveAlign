// Detail drawer: open/close semantics, focus trap and error rendering.
// The back button target is injected via setBackDetailHandler so this
// module never imports the view modules (no circular imports).

import { state } from "./state.mjs";
import { scheduleTableAccessibilityUpdate } from "./tables.mjs";

const appFrame = document.querySelector(".app-frame");
const appSidebar = document.querySelector(".app-sidebar");
const detailPanel = document.querySelector("#detailPanel");
const detailTitle = document.querySelector("#detailTitle");
const detailBody = document.querySelector("#detailBody");
const backDetailButton = document.querySelector("#backDetailButton");
const closeDetailButton = document.querySelector("#closeDetailButton");
const scrim = document.querySelector("#scrim");

let backDetailHandler = null;

export function setBackDetailHandler(handler) {
  backDetailHandler = handler;
}

export function renderDetailError(error) {
  detailTitle.textContent = "载入失败";
  detailBody.textContent = error.message;
}

export function openDetail() {
  const alreadyOpen = detailPanel.classList.contains("open");
  if (!alreadyOpen) {
    state.detailReturnFocus = document.activeElement instanceof HTMLElement
      ? document.activeElement
      : null;
  }
  appFrame.inert = true;
  appSidebar.inert = true;
  detailPanel.inert = false;
  detailPanel.classList.add("open");
  detailPanel.setAttribute("aria-hidden", "false");
  scrim.hidden = false;
  document.body.classList.add("detail-open");
  window.requestAnimationFrame(() => {
    closeDetailButton.focus();
    scheduleTableAccessibilityUpdate();
  });
}

export function closeDetail() {
  const wasOpen = detailPanel.classList.contains("open");
  detailPanel.classList.remove("open");
  detailPanel.setAttribute("aria-hidden", "true");
  detailPanel.inert = true;
  appFrame.inert = false;
  appSidebar.inert = false;
  scrim.hidden = true;
  document.body.classList.remove("detail-open");
  state.currentDeviceId = null;
  state.currentVersionDeviceScope = null;
  if (wasOpen && state.detailReturnFocus?.isConnected)
    state.detailReturnFocus.focus({ preventScroll: true });
  state.detailReturnFocus = null;
}

export function trapDetailFocus(event) {
  if (!detailPanel.classList.contains("open"))
    return;
  if (event.key === "Escape") {
    event.preventDefault();
    closeDetail();
    return;
  }
  if (event.key !== "Tab")
    return;

  const focusable = [...detailPanel.querySelectorAll(
    "button:not([disabled]), a[href], input:not([disabled]), " +
    "select:not([disabled]), textarea:not([disabled]), " +
    "[tabindex]:not([tabindex='-1'])")]
    .filter(element => !element.hidden && element.getClientRects().length > 0);
  if (!focusable.length) {
    event.preventDefault();
    detailPanel.focus();
    return;
  }
  const first = focusable[0];
  const last = focusable.at(-1);
  if (event.shiftKey && document.activeElement === first) {
    event.preventDefault();
    last.focus();
  } else if (!event.shiftKey && document.activeElement === last) {
    event.preventDefault();
    first.focus();
  }
}

backDetailButton.addEventListener("click", () => backDetailHandler?.());
closeDetailButton.addEventListener("click", closeDetail);
scrim.addEventListener("click", closeDetail);
document.addEventListener("keydown", trapDetailFocus);
