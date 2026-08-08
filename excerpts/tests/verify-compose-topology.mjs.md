# `tests/verify-compose-topology.mjs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```javascript
function assertServiceNetworks(service, expected, label) {
  assert.deepEqual(sortedKeys(service.networks), [...expected].sort(), label);
}
```
