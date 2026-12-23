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

8. 对比主分支和标签的 Windows 工作流产物。下载 `windows-release`，核对四个文件、运行日志的摘要与标签提交，再解压 Windows ZIP 进行校验。若与本机跨平台构建有差异，逐项检查并记录。发布时保留已验证的 Windows 构建，不要混用不同构建的校验文件。

On Windows, run `python scripts/check_windows_ui.py --packaged` after the package checks. Verify the release against the Windows job for its tag. The workflow retains the four files for five days. The release page provides the long-term downloads.

## 可选的 Windows 代码签名 / Optional Authenticode signing

v1.0.1 正式版使用常规构建产物，未签名。保留已发布的文件和 SHA-256。将来如需签名，请用新版本号。

The 1.0.1 release uses the unsigned build. Preserve its files and hashes. Use a new version for any future signed release.

`scripts/build_windows.py` 生成未签名构建，便于重建和比较。发布签名版时，先核对候选 ZIP 与已审查构建的 SHA-256，再在 Windows 上用 [Windows SDK SignTool](https://learn.microsoft.com/en-us/windows/win32/seccrypto/signtool) 签署外层 `AMD-Ryzen-CurveAlign.exe`。辅助组件随单文件一起封装，不单独签名。签名证明文件来源与完整性，实机验证范围见[验证记录](Verification.md)。

The local build is unsigned. Use an approved code-signing certificate accessible through the Windows `My` store. Keep the private key on its original device or signing provider. Review the unsigned ZIP hash independently and confirm the certificate thumbprint before running the commands from a matching source checkout. Use `--machine-store` for a LocalMachine certificate. The thumbprint selects the certificate. Both the file digest and the RFC 3161 timestamp digest use SHA-256.

在 Windows 的项目根目录运行。`$tool` 为可信 Windows SDK 中 `signtool.exe` 的完整路径。`$publisher` 为证书指纹，`$reviewed` 为独立核对的未签名 ZIP 摘要，`$tsa` 为证书服务商的 RFC 3161 时间戳地址。运行前确认这些值。仅在签名时需要访问证书私钥。仓库、日志与命令中都不应包含密钥或密码。

```powershell
Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
    Where-Object { $_.HasPrivateKey } |
    Select-Object Subject, Thumbprint, NotAfter
python scripts/sign_windows.py dist/AMD-Ryzen-CurveAlign-1.0.1-win-x64.zip --sha256 $reviewed --thumbprint $publisher --signtool $tool --timestamp-url $tsa
if ($LASTEXITCODE -ne 0) { throw "Signing failed" }
```

签名工具通过 [SignTool 验证](https://learn.microsoft.com/en-us/windows/win32/seccrypto/using-signtool-to-verify-a-file-signature)和 [Get-AuthenticodeSignature](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.security/get-authenticodesignature) 复核 Windows 信任状态、签名者及时间戳。请在无额外信任配置的 Windows 环境复核。请勿为通过检查而导入未知根证书。工具仅在成功后输出 `dist/signed/`，不会上传文件或覆盖原包。

For a signed release, use all four files from `dist/signed/`. The executable hash, manifest and Windows ZIP checksum change. The source ZIP stays byte-for-byte identical. Keep the unsigned archive separate. After downloading the signed ZIP, verify it with the published signed ZIP digest in `$published` and the expected publisher thumbprint from a trusted source. No signing key is needed for verification.

```powershell
python scripts/sign_windows.py dist/signed/AMD-Ryzen-CurveAlign-1.0.1-win-x64.zip --verify-only --sha256 $published --thumbprint $publisher --signtool $tool
if ($LASTEXITCODE -ne 0) { throw "Signature verification failed" }
```

## 问题与回退 / Reporting and rollback

遇到恢复读回失败、未知写入或不明网络活动时，停止进一步写入，保留中断标志并按[安全说明](SECURITY.md)私下报告。回退前先检查开机应用与旧任务，按[备份与回退指南](Migration.md)保留本机数据。

Stop further writes if recovery cannot be confirmed or unexpected activity appears. Preserve the recovery marker. Follow [security reporting](SECURITY.md) and keep machine-specific archives private. Verify startup tasks and preserve a separate backup before rolling back.
