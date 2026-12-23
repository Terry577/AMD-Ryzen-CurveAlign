# 处理器目录 / CPU catalog

[使用指南](Guide.md) · [User guide](Guide.en.md) · [Windows 实机验收](Windows-checklist.md)

当前引擎内置 **35 个型号**。程序根据型号匹配标准 FMax，核对实际可用的核心和 CCD 布局。表中的频率是程序使用的参考值。请勿将它当作超频建议。型号未知、拓扑异常或传感器读数缺失时，请停在环境检测阶段。

The engine recognizes **35 model names**. The nominal topology and standard FMax below come from the app's catalog. Physical validation remains limited to [selected tests](Windows-checklist.md) on one single-CCD system. Stop at environment detection if the model, topology or sensor readings are unexpected.

版本 / Revision `2026-08-12.1` · [cpu-profiles.v1.json](https://github.com/Terry577/AMD-Ryzen-CurveAlign/blob/main/data/cpu-profiles.v1.json)

## Ryzen 9000

| 型号 / Model | 核心 / Cores | CCD | 标准 FMax / MHz |
|---|---:|---:|---:|
| Ryzen 9 9950X | 16 | 2 | 5725 |
| Ryzen 9 9950X3D | 16 | 2 | 5725 |
| Ryzen 9 9950X3D2 Dual Edition | 16 | 2 | 5625 |
| Ryzen 9 9900X | 12 | 2 | 5625 |
| Ryzen 9 9900X3D | 12 | 2 | 5525 |
| Ryzen 7 9850X3D | 8 | 1 | 5625 |
| Ryzen 7 9800X3D | 8 | 1 | 5225 |
| Ryzen 7 9700X | 8 | 1 | 5525 |
| Ryzen 5 9600X | 6 | 1 | 5425 |
| Ryzen 5 9600X3D | 6 | 1 | 5425 |
| Ryzen 5 9600 | 6 | 1 | 5225 |
| Ryzen 9 9955HX3D | 16 | 2 | 5425 |
| Ryzen 9 9955HX | 16 | 2 | 5425 |
| Ryzen 9 9850HX | 12 | 2 | 5225 |

## Ryzen 7000

| 型号 / Model | 核心 / Cores | CCD | 标准 FMax / MHz |
|---|---:|---:|---:|
| Ryzen 9 7950X | 16 | 2 | 5725 |
| Ryzen 9 7950X3D | 16 | 2 | 5725 |
| Ryzen 9 7900X | 12 | 2 | 5625 |
| Ryzen 9 7900X3D | 12 | 2 | 5625 |
| Ryzen 9 7900 | 12 | 2 | 5425 |
| Ryzen 7 7800X3D | 8 | 1 | 5025 |
| Ryzen 7 7700X | 8 | 1 | 5425 |
| Ryzen 7 7700 | 8 | 1 | 5325 |
| Ryzen 7 7700X3D | 8 | 1 | 4525 |
| Ryzen 5 7600X | 6 | 1 | 5325 |
| Ryzen 5 7600 | 6 | 1 | 5125 |
| Ryzen 5 7600X3D | 6 | 1 | 4725 |
| Ryzen 5 7500F | 6 | 1 | 5025 |
| Ryzen 5 7400F | 6 | 1 | 4725 |
| Ryzen 9 7945HX3D | 16 | 2 | 5425 |
| Ryzen 9 7945HX | 16 | 2 | 5425 |
| Ryzen 9 7940HX | 16 | 2 | 5225 |
| Ryzen 9 7845HX | 12 | 2 | 5225 |
| Ryzen 7 7840HX | 12 | 2 | 5125 |
| Ryzen 7 7745HX | 8 | 1 | 5125 |
| Ryzen 5 7645HX | 6 | 1 | 5025 |

## 调校体检 / Tuning checkup

体检使用的温度参考单独维护。目前仅含 Ryzen 7 9800X3D、Ryzen 9 9950X 与 Ryzen 7 7800X3D。缺少合适的参考时，体检仍可展示观测值，但没有足够证据建立温度基线。

Checkup temperature references are maintained separately for the Ryzen 7 9800X3D, Ryzen 9 9950X and Ryzen 7 7800X3D. Without a matching reference, temperature readings alone cannot establish a baseline.
