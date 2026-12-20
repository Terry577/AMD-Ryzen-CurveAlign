# 发布前检查 / Release checklist

[文档目录 / Docs](README.md) · [验证记录](Verification.md) · [Test results](Verification.en.md) · [Source map](../SOURCE-ACCESS.md)

## 公开仓库前 / Before making a repository public

- [ ] 核对所有可见分支、标签、历史提交、发布说明、附件及工作流日志。保留可追溯的开发记录。排除密钥、用户数据、本机路径、备份、原始硬件报告和未获准公开的材料。
- [ ] Review the provenance of code, documentation, artwork and CPU data. Check contributor permissions, the [project license](../LICENSE) and [third-party terms](../THIRD_PARTY_NOTICES.md). Preserve attribution, upstream licenses and modification notes.
- [ ] 检查旧标签及预发布附件。旧版 local.3 在检测时可能安装 InpOut，当前下载入口应指向已去掉该路径的版本。仓库可见性与二进制发布是两个独立决定。
- [ ] Check historical snapshots and prereleases separately. Review every public download and make the driver warning visible. Test access to the published sources and notices from an account with the intended access level.

## 构建与分发 / Build and distribution

1. 从待发布的提交单独检出干净副本，核对项目、界面、脚本、更新日志与标签版本。检查中英文入口和截图。执行[构建与测试](Development.md)，包括依赖审计和 Windows 回归测试。
2. Run the [Windows checklist](Windows-checklist.md) for the candidate. Keep the test scope, hardware limitations and recovery targets visible. Keep private traces outside the repository.
3. 解压对应源码 ZIP，在独立目录重新构建。用同版本 `scripts/check_offline.py` 检查成品，并核对源码包、程序及附件摘要。确认程序包内的源码 ZIP 与单独提供的 ZIP 相同。
4. Preserve access to the full corresponding source for recipients. Keep the Windows ZIP, matching source ZIP and both SHA-256 files together. Check that the component inventory, dependency hashes, licenses and source instructions are present. See the [GPLv3 distribution terms](https://spdx.org/licenses/GPL-3.0-only.html) and [source access notes](../SOURCE-ACCESS.md).
5. 独立安装的 .NET Desktop Runtime、PawnIO 驱动及用户自备的 Legacy 文件不进入分发包。嵌入的模块版本、源文件和哈希见 `scripts/inputs.json` 和[第三方声明](../THIRD_PARTY_NOTICES.md)。
6. Keep the separately installed runtime and driver outside the archive. Verify the sensor and Arca modules independently. Follow the [PawnIO integration guidance](https://github.com/namazso/PawnIO.Modules/wiki/Using-PawnIO-Modules) and preserve the module sources and licenses.
7. 确认标签、发布说明与四个附件对应同一个候选版本。发布后重新下载并验证。已发布版本有修复时请使用新版本号，保留原有校验值。

## 问题与回退 / Reporting and rollback

遇到恢复读回失败、未知写入或不明网络活动时，停止进一步写入，保留中断标志并按[安全说明](SECURITY.md)私下报告。回退前先检查开机应用与旧任务，按[备份与回退指南](Migration.md)保留本机数据。

Stop further writes if recovery cannot be confirmed or unexpected activity appears. Preserve the recovery marker. Follow [security reporting](SECURITY.md) and keep machine-specific archives private. Verify startup tasks and preserve a separate backup before rolling back.
