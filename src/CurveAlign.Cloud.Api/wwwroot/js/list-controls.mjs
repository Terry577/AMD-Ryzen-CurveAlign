// Client-side list controls: sort/filter helpers shared by the admin list
// views. Everything here operates on rows already loaded in the browser;
// the server-provided order stays the default until a header is clicked.
// The pure functions are unit-tested in web/tests/list-controls.test.mjs.

export function compareValues(left, right) {
  const a = left ?? "";
  const b = right ?? "";
  if (typeof a === "number" && typeof b === "number" &&
      Number.isFinite(a) && Number.isFinite(b))
    return a - b;
  return String(a).localeCompare(String(b), "zh-Hans-CN", {
    numeric: true,
    sensitivity: "base"
  });
}

// Stable sort; returns a copy and never mutates the input array.
export function sortItems(items, key, direction, accessor = null) {
  const read = accessor ?? (item => item?.[key]);
  const sign = direction === "desc" ? -1 : 1;
  return items
    .map((item, index) => ({ item, index }))
    .sort((left, right) =>
      sign * (compareValues(read(left.item), read(right.item)) ||
        (left.index - right.index)))
    .map(entry => entry.item);
}

// Clicking the active column flips its direction; clicking another column
// starts ascending on that column.
export function nextSort(current, key) {
  if (current?.key === key)
    return { key, direction: current.direction === "asc" ? "desc" : "asc" };
  return { key, direction: "asc" };
}

// Case-insensitive substring match across the given accessors.
export function filterItems(items, query, accessors) {
  const text = String(query ?? "").trim().toLowerCase();
  if (!text)
    return [...items];
  return items.filter(item =>
    accessors.some(read =>
      String(read(item) ?? "").toLowerCase().includes(text)));
}

// Wires <th data-sort="key"> headers inside one table: wraps the header
// content in a button, appends the arrow slot, and reports clicks through
// onSort(key). Returns an update(state) that syncs aria-sort indicators;
// pass null to clear (server default order).
export function bindSortableHeaders(table, onSort) {
  const headers = [...table.querySelectorAll("thead th[data-sort]")];
  for (const header of headers) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "sort-header";
    button.append(...[...header.childNodes]);
    const arrow = document.createElement("span");
    arrow.className = "sort-arrow";
    arrow.setAttribute("aria-hidden", "true");
    button.append(arrow);
    header.append(button);
    button.addEventListener("click", () => onSort(header.dataset.sort));
  }
  return {
    update(sort) {
      for (const header of headers) {
        if (sort?.key === header.dataset.sort) {
          header.setAttribute(
            "aria-sort",
            sort.direction === "desc" ? "descending" : "ascending");
        } else {
          header.removeAttribute("aria-sort");
        }
      }
    }
  };
}
