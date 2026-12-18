# 安全与问题报告 / Safety and reporting

本项目执行临时 CPU 调整。先备份，避免在生产主机上测试。保持 Windows 安全策略、驱动签名和内存完整性开启。驱动被阻止时停止使用相关功能。意外中断后先检查恢复状态、CO 与 FMax。电脑仍不稳定时不要启用登录任务。

Use a trusted installation directory and verify the distribution checksums before launching an elevated process. A checksum from the same untrusted download alone cannot authenticate its publisher. Do not run modified drivers or lower Windows protections to force a load. Report suspected security issues privately to the maintainer through an available verified contact channel. Do not post device identifiers, personal paths, memory dumps, private keys, history databases or backup archives in a public issue. Include the version, relevant file digest, Windows build and a redacted reproducer.
