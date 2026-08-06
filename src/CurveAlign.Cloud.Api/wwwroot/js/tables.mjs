// Table accessibility helpers: keep <th> scopes and horizontal-scroll
// semantics in sync with the live DOM.

import { state } from "./state.mjs";

const detailTitle = document.querySelector("#detailTitle");

export function scheduleTableAccessibilityUpdate() {
  if (state.tableAccessibilityFrame !== null)
    window.cancelAnimationFrame(state.tableAccessibilityFrame);
  state.tableAccessibilityFrame = window.requestAnimationFrame(() => {
    state.tableAccessibilityFrame = null;
    for (const table of document.querySelectorAll("table")) {
      const headers = [...table.querySelectorAll("thead th")];
      for (const header of headers)
        header.scope = "col";
      const actionHeader = headers.at(-1);
      if (actionHeader && !actionHeader.textContent.trim())
        actionHeader.textContent = "操作";

      const wrapper = table.closest(".table-wrap");
      if (!wrapper)
        continue;
      const scrollable = wrapper.scrollWidth > wrapper.clientWidth + 1;
      if (scrollable) {
        const title = wrapper.closest("section")?.querySelector("h2")?.textContent ??
          detailTitle.textContent ?? "数据表格";
        wrapper.tabIndex = 0;
        wrapper.setAttribute("role", "region");
        wrapper.setAttribute("aria-label", `${title}，可横向滚动`);
      } else {
        wrapper.removeAttribute("tabindex");
        wrapper.removeAttribute("role");
        wrapper.removeAttribute("aria-label");
      }
    }
  });
}

window.addEventListener("resize", scheduleTableAccessibilityUpdate);
new MutationObserver(scheduleTableAccessibilityUpdate).observe(document.body, {
  childList: true,
  subtree: true
});
