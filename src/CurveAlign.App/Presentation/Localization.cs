// SPDX-License-Identifier: GPL-3.0-only
using System.Globalization;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Presentation;

public sealed class Localizer
{
    private static readonly Dictionary<string, (string Zh, string En)> Text =
        new Dictionary<string, (string, string)>
        {
            ["import_report"] = ("导入报告", "Import report"),
            ["rename"] = ("重命名", "Rename"),
            ["delete_checkup"] = ("删除所选体检", "Delete selected checkup"),
            ["export_report"] = ("导出报告", "Export report"),
            ["quality_import"] = ("载入参考", "Open reference"),
            ["quality_export"] = ("导出最近一次", "Export latest"),
            ["close"] = ("关闭", "Close"),
            ["subtitle"] = ("AMD Ryzen 核心曲线电压对齐", "AMD Ryzen per-core voltage alignment"),
            ["system_overview"] = ("系统概览", "System overview"),
            ["processor"] = ("处理器", "Processor"),
            ["cores_threads"] = ("核心 / 线程", "Cores / Threads"),
            ["administrator"] = ("管理员权限", "Administrator"),
            ["yes"] = ("是", "Yes"),
            ["no"] = ("否", "No"),
            ["ready"] = ("已就绪", "Ready"),
            ["not_ready"] = ("未就绪", "Not ready"),
            ["pawnio_missing"] = ("未检测到 PawnIO", "PawnIO not detected"),
            ["smu_cli"] = ("SMU CLI", "SMU CLI"),
            ["voltage_source"] = ("电压来源", "Voltage source"),
            ["current_sensor"] = ("当前传感器", "Current sensor"),
            ["run_config"] = ("运行配置", "Run configuration"),
            ["voltage_sensor"] = ("电压传感器", "Voltage sensor"),
            ["refresh"] = ("刷新", "Refresh"),
            ["core_ranking"] = ("核心排名", "Core ranking"),
            ["validate_ranking"] = ("验证排名", "Validate ranking"),
            ["sampling_profile"] = ("采样档位", "Sampling"),
            ["co_floor"] = ("负压下限", "CO floor"),
            ["internal_load"] = ("内置全线程轻负载", "Built-in all-thread light load"),
            ["measured_rank"] = ("按实测电压排名加速", "Accelerate using measured-voltage ranking"),
            ["voltage_limit"] = ("负压极限测试", "Voltage-limit profiles"),
            ["core_results"] = ("核心结果", "Core results"),
            ["live_status"] = ("实时状态", "Live status"),
            ["phase"] = ("当前阶段", "Phase"),
            ["current_core"] = ("当前核心", "Current core"),
            ["current_co"] = ("当前 CO", "Current CO"),
            ["current_voltage"] = ("当前电压", "Current voltage"),
            ["reference_voltage"] = ("参考电压", "Reference voltage"),
            ["voltage_delta"] = ("电压差", "Voltage delta"),
            ["ranking_summary"] = ("金核心 {0}    银核心 {1}", "Gold core {0}    Silver core {1}"),
            ["sample_progress"] = ("采样 / 进度", "Samples"),
            ["light_load"] = ("轻负载", "Light load"),
            ["test_fmax"] = ("FMax", "FMax"),
            ["elapsed"] = ("运行时间", "Elapsed"),
            ["detect"] = ("检测环境", "Detect"),
            ["detecting"] = ("检测中…", "Detecting…"),
            ["start"] = ("开始计算", "Start"),
            ["stop_restore"] = ("停止并恢复", "Stop and restore"),
            ["smoke_test"] = ("实时硬件调节自检", "Live CO check"),
            ["open_results"] = ("打开结果", "Results"),
            ["open_logs"] = ("打开日志", "Logs"),
            ["application_open"] = ("应用结果", "Apply result"),
            ["tuning_checkup_open"] = ("调校体检", "Tuning checkup"),
            ["tuning_checkup_title"] = ("调校体检", "Tuning checkup"),
            ["tuning_checkup_start"] = ("开始完整体检", "Start full checkup"),
            ["tuning_checkup_stop"] = ("停止并清理", "Stop and clean up"),
            ["tuning_checkup_restart"] = ("重启遥测", "Restart telemetry"),
            ["tuning_checkup_temperature"] = ("Tctl/Tdie 温度", "Tctl/Tdie temperature"),
            ["tuning_checkup_frequency"] = ("物理核心有效频率", "Physical-core effective frequency"),
            ["tuning_checkup_power"] = ("CPU Package Power", "CPU package power"),
            ["tuning_checkup_vcore_co"] = ("实际 Vcore 与 CO", "Actual Vcore and CO"),
            ["tuning_checkup_per_core_co"] = ("逐核心 CO（只读）", "Per-core CO (read-only)"),
            ["tuning_checkup_core_boost"] = ("逐核心 Boost / Vcore 证据", "Per-core boost / Vcore evidence"),
            ["tuning_checkup_evidence"] = ("证据结论（无总分）", "Evidence conclusions (no overall score)"),
            ["tuning_checkup_open_curves"] = ("打开调校曲线", "Open tuning curves"),
            ["tuning_curve_open"] = ("调校曲线", "Tuning curves"),
            ["tuning_curve_title"] = ("设备调校曲线", "Device tuning curves"),
            ["tuning_curve_hint"] = (
                "选择同一次本机计算中的可视化 CO/FMax 预设；点击圆点只会选择，不会立即写入硬件",
                "Choose a visual CO/FMax preset from one valid run on this device; selecting a point never writes hardware"),
            ["tuning_curve_phase_zero"] = ("CO=0", "CO=0"),
            ["tuning_curve_phase_aligned"] = ("对齐", "Aligned"),
            ["tuning_curve_phase_aligned_minus8"] = ("对齐−8", "Aligned−8"),
            ["tuning_curve_phase_unknown"] = ("未知曲线", "Unknown curve"),
            ["tuning_curve_voltage_axis"] = ("实测电压 (V)", "Measured voltage (V)"),
            ["tuning_curve_voltage"] = ("聚合电压", "Aggregate voltage"),
            ["tuning_curve_loading"] = (
                "正在获取并严格验证本机调校曲线…",
                "Fetching and strictly verifying this device's tuning curves…"),
            ["tuning_curve_ready"] = (
                "曲线已验证。请选择一个可见圆点，再确认应用完整逐核心 CO 与 FMax。",
                "Curves verified. Select a visible marker, then confirm the complete per-core CO and FMax application."),
            ["tuning_curve_no_data"] = (
                "请启用额外曲线测量并完成一次计算。仅显示当前环境中同一次计算得到的完整曲线。",
                "Enable curve measurement and complete a run. All curves must come from one run in this environment."),
            ["tuning_curve_selected"] = (
                "已选择预设；硬件尚未改变。",
                "Preset selected; hardware has not changed."),
            ["tuning_curve_error"] = (
                "调校曲线暂不可用：{0}",
                "Tuning curves are temporarily unavailable: {0}"),
            ["tuning_curve_standard_fmax"] = (
                "标准 FMax  {0} MHz · 曲线范围  {1}–{2} MHz",
                "Standard FMax  {0} MHz · curve range  {1}–{2} MHz"),
            ["tuning_curve_selected_phase"] = ("选中曲线", "Selected curve"),
            ["tuning_curve_apply"] = ("应用选中配置", "Apply selected preset"),
            ["tuning_curve_apply_hint"] = (
                "一次确认并验证 CO + FMax",
                "One confirmation for verified CO + FMax"),
            ["tuning_curve_legacy_disabled"] = (
                "Legacy 后端可查看曲线，但不能组合应用；请在设置中切换到 Arca。",
                "Curves remain viewable with the Legacy backend, but combined apply requires Arca. Switch to Arca in Settings."),
            ["tuning_curve_fmax_unavailable"] = (
                "当前硬件环境尚未提供可验证的 FMax 应用能力。",
                "Verified FMax application is not available in the current hardware environment."),
            ["tuning_curve_apply_title"] = ("应用调校曲线预设", "Apply tuning-curve preset"),
            ["tuning_curve_apply_warning"] = (
                "即将一次性应用“{0}”预设。\n\n逐核心 CO：\n{1}\n\nFMax：{2} → {3} MHz\n\n写入后会同时读回验证 CO 与 FMax；任一硬件步骤失败都会恢复应用前的全部值。不会写入 BIOS/NVRAM。",
                "The “{0}” preset will be applied as one operation.\n\nPer-core CO:\n{1}\n\nFMax: {2} → {3} MHz\n\nBoth CO and FMax will be read back and verified; if any hardware step fails, every pre-apply value is restored. BIOS/NVRAM is not modified."),
            ["tuning_curve_apply_complete"] = (
                "选中预设的逐核心 CO 与 FMax 已一次性应用并通过读回校验。",
                "The selected preset's per-core CO and FMax were applied together and passed read-back verification."),
            ["tuning_curve_core_offsets"] = ("逐核心 CO（只读）", "Per-core CO (read-only)"),
            ["tuning_curve_stability_tests"] = ("稳定性测试", "Stability tests"),
            ["tuning_curve_close"] = ("关闭", "Close"),
            ["silicon_quality_open"] = ("体质曲线", "Quality curves"),
            ["silicon_quality_title"] = ("CPU 体质曲线", "CPU silicon quality curves"),
            ["silicon_quality_voltage_axis"] = ("实测电压 (V)", "Measured voltage (V)"),
            ["silicon_quality_hint"] = (
                "比较本机同一环境下的 CO=0 实测历史",
                "Compare measured CO=0 runs on this PC in the same environment"),
            ["silicon_quality_best"] = ("历史最低均压", "Lowest mean"),
            ["silicon_quality_worst"] = ("历史最高均压", "Highest mean"),
            ["silicon_quality_current"] = ("最近一次", "Latest"),
            ["silicon_quality_loading"] = (
                "正在获取并验证体质曲线…",
                "Fetching and verifying silicon-quality curves…"),
            ["silicon_quality_ready"] = (
                "本机 {0} 次完整测量，最近一次为 {1:g}。按 17 个频点的平均电压比较。",
                "{0} local runs, most recent at {1:g}. Comparison uses mean voltage across 17 points."),
            ["silicon_quality_no_population"] = (
                "尚无完整记录。请在软件设置中开启额外曲线测量并完成一次计算。",
                "Enable curve measurement in Settings and complete a run first."),
            ["silicon_quality_no_current"] = (
                "请在软件设置里启用额外曲线测量并完成一次计算，然后刷新。",
                "Enable curve measurement in Settings, complete a run and refresh."),
            ["silicon_quality_error"] = (
                "无法获取体质曲线：{0}",
                "Silicon-quality curves could not be loaded: {0}"),
            ["silicon_quality_standard_fmax"] = (
                "标准 FMax  {0} MHz · 曲线范围  {1}–{2} MHz",
                "Standard FMax  {0} MHz · curve range  {1}–{2} MHz"),
            ["silicon_quality_close"] = ("关闭", "Close"),
            ["show_details"] = ("展开详细界面", "Show details"),
            ["compact_view"] = ("返回精简界面", "Compact view"),
            ["application_title"] = ("应用计算结果", "Apply calculated result"),
            ["application_hint"] = (
                "获取本地配置，自定义并应用 Curve Optimizer 与 FMax",
                "Fetch local configurations, customize them, and apply Curve Optimizer and FMax"),
            ["application_result_source"] = ("计算结果", "Calculated result"),
            ["application_latest_result"] = (
                "自动使用当前机器最近一次成功结果",
                "Automatically uses the latest successful result for this machine"),
            ["application_no_results"] = (
                "尚无可应用的计算结果",
                "No applicable calculated result is available"),
            ["application_no_results_hint"] = (
                "请先完成一次本地计算；完成后配置会自动保存",
                "Complete a local calculation first; its configuration will be saved automatically"),
            ["application_results_found"] = (
                "已找到 {0} 个兼容结果",
                "Found {0} compatible results"),
            ["application_source_alignment"] = ("最终对齐", "Final alignment"),
            ["application_source_local"] = ("本地配置", "Local configuration"),
            ["application_source_default"] = ("默认电压档", "Default-voltage profile"),
            ["application_source_target"] = ("目标电压档", "Target-voltage profile"),
            ["application_source_user"] = ("用户自定义配置", "User-defined configuration"),
            ["application_user_modified"] = (
                "用户已修改配置",
                "User-modified configuration"),
            ["application_current_hardware"] = (
                "当前真实硬件值",
                "Current hardware values"),
            ["application_hardware_loaded"] = (
                "已读取并填入当前硬件值",
                "Current hardware values loaded"),
            ["application_apply_co"] = ("应用 CO", "Apply CO"),
            ["application_co_editor"] = ("CO 配置", "CO configuration"),
            ["application_ccd0_decrease_automation"] = (
                "CCD 0 全部 CO 减 1",
                "Decrease every CCD 0 CO value by 1"),
            ["application_ccd0_increase_automation"] = (
                "CCD 0 全部 CO 加 1",
                "Increase every CCD 0 CO value by 1"),
            ["application_ccd1_decrease_automation"] = (
                "CCD 1 全部 CO 减 1",
                "Decrease every CCD 1 CO value by 1"),
            ["application_ccd1_increase_automation"] = (
                "CCD 1 全部 CO 加 1",
                "Increase every CCD 1 CO value by 1"),
            ["application_core_decrease_automation"] = (
                "核心 {0} CO 减 1",
                "Decrease core {0} CO by 1"),
            ["application_core_increase_automation"] = (
                "核心 {0} CO 加 1",
                "Increase core {0} CO by 1"),
            ["application_read_hardware"] = ("读取当前硬件", "Read hardware"),
            ["application_save_config"] = ("设为当前配置", "Set as active"),
            ["application_load_config"] = ("获取本地配置", "Fetch local configuration"),
            ["application_delete_local_config"] = (
                "删除本地结果",
                "Delete local result"),
            ["application_delete_local_config_title"] = (
                "删除本地计算结果",
                "Delete local calculated result"),
            ["application_delete_local_config_confirm"] = (
                "确定删除本地保存的“{0}”吗？此操作不可撤销，但不会修改当前硬件值、本机开机配置或 Windows 开机任务。",
                "Delete the saved local result “{0}”? This cannot be undone, but it will not change current hardware values, the local startup configuration, or the Windows startup task."),
            ["application_delete_local_config_complete"] = (
                "本地计算结果已删除，已自动选择剩余 {0} 个结果中的第一个；当前硬件值和本机开机配置未修改",
                "The local result was deleted and the first of {0} remaining results was selected. Current hardware values and the local startup configuration were not changed"),
            ["application_delete_local_config_empty"] = (
                "本地计算结果已删除，当前没有其他保存结果；当前硬件值和本机开机配置未修改",
                "The local result was deleted and no saved results remain. Current hardware values and the local startup configuration were not changed"),
            ["application_offset_range"] = ("允许的 CO 范围", "Allowed CO range"),
            ["application_startup_settings"] = ("开机应用", "Startup apply"),
            ["application_fmax_settings"] = ("FMax 配置", "FMax configuration"),
            ["application_fmax_decrease_automation"] = (
                "FMax 减少 25 MHz",
                "Decrease FMax by 25 MHz"),
            ["application_fmax_increase_automation"] = (
                "FMax 增加 25 MHz",
                "Increase FMax by 25 MHz"),
            ["application_startup_apply"] = (
                "电脑开机时应用当前编辑的 CO",
                "Apply the currently edited CO values at Windows startup"),
            ["application_startup_fmax"] = (
                "电脑开机时同时应用 FMax",
                "Also apply FMax at Windows startup"),
            ["application_apply_fmax"] = ("应用 FMax", "Apply FMax"),
            ["application_config_saved"] = (
                "已设为当前本地配置；Windows 开机任务未启用",
                "Set as the active local configuration; the Windows startup task is disabled"),
            ["application_config_saved_boot"] = (
                "已设为当前本地配置；Windows 开机任务继续使用本机开机配置",
                "Set as the active local configuration; the Windows startup task continues to use the local startup configuration"),
            ["application_config_saved_voltage"] = (
                "配置已保存，并记录当前实测电压 {0:F4} V；Windows 开机任务未启用",
                "Configuration saved with the current observed voltage of {0:F4} V; the Windows startup task is disabled"),
            ["application_config_saved_voltage_boot"] = (
                "本地配置及当前实测电压 {0:F4} V 已保存；Windows 开机任务继续使用本机开机配置",
                "The local configuration and current observed voltage of {0:F4} V were saved; the Windows startup task continues to use the local startup configuration"),
            ["application_config_saved_voltage_mismatch"] = (
                "配置已保存，但未记录实时电压：编辑的 CO 或 FMax 与当前硬件读数不一致",
                "Configuration saved without the live voltage because the edited CO or FMax does not match the current hardware"),
            ["application_config_loaded"] = (
                "已从本机读取保存的配置；尚未写入硬件",
                "Fetched the saved local configuration; hardware has not been changed"),
            ["application_saved_config_source"] = (
                "用户自定义配置 · {0:g}",
                "User-defined configuration · {0:g}"),
            ["application_saved_config_missing"] = (
                "尚无已完成的本地配置",
                "No completed local configuration is available"),
            ["application_last_applied_missing"] = (
                "尚无有效的本机开机配置；请在此页面调整参数后重新勾选开机应用",
                "No valid local startup configuration exists. Adjust the values on this page and enable startup application again"),
            ["application_last_applied_save_failed"] = (
                "CO 已写入硬件并通过校验，但无法更新本地开机配置：{0}",
                "CO was applied and verified, but the local startup configuration could not be updated: {0}"),
            ["application_last_applied_fmax_save_failed"] = (
                "FMax 已写入硬件并通过校验，但无法更新本地开机配置：{0}",
                "FMax was applied and verified, but the local startup configuration could not be updated: {0}"),
            ["application_environment_unavailable"] = (
                "无法生成当前 Windows 与 CPU 的环境标识",
                "Could not create the current Windows and CPU environment identity"),
            ["application_config_incompatible"] = (
                "该配置不属于当前 Windows 安装、CPU 或 CCD/核心拓扑",
                "This configuration does not match the current Windows installation, CPU, or CCD/core topology"),
            ["application_fmax_startup_requires_value"] = (
                "启动时应用 FMax 需要当前页面中存在有效的 FMax 值",
                "Startup FMax application requires a valid FMax value in the current editor"),
            ["application_fmax_unavailable"] = (
                "当前 SMU 后端不支持 FMax 读取与写入",
                "The current SMU backend does not support FMax reads and writes"),
            ["application_startup_title"] = (
                "电脑开机时应用硬件配置",
                "Apply hardware configuration at Windows startup"),
            ["application_startup_phrase"] = (
                "将加密保存编辑器中的 CO 和选定的 FMax，注册以 SYSTEM 身份执行的 Windows 启动任务。未经验证的值可能导致系统无法正常启动。",
                "Encrypt the selected CO and optional FMax and register a Windows startup task running as SYSTEM. Untested values can prevent startup."),
            ["application_startup_warning"] = (
                "保存当前编辑值并在开机时应用。系统可能因未经稳定性测试的设置而冻结或重启。确定继续吗？",
                "Save these editor values and apply them at boot? Untested settings may cause a freeze or reboot."),
            ["application_startup_task_failed"] = (
                "无法更新 Windows 开机任务：{0}",
                "Could not update the Windows startup task: {0}"),
            ["language_restart_busy"] = (
                "请等待当前操作完成后再切换界面语言",
                "Wait for the current operation to finish before changing the interface language"),
            ["language_restart_failed"] = (
                "语言设置已保存，但自动重启失败：{0}\n请手动重新打开 CurveAlign。",
                "The language setting was saved, but CurveAlign could not restart automatically: {0}\nOpen CurveAlign again manually."),
            ["application_startup_task_missing"] = (
                "实际状态：未注册开机任务",
                "Actual status: startup task is not registered"),
            ["application_startup_task_ready"] = (
                "实际状态：开机任务已注册",
                "Actual status: startup task is registered"),
            ["application_startup_task_mismatch"] = (
                "任务或启用状态不匹配，请检查计划任务和开机设置。",
                "Task or startup setting mismatch. Check Windows Task Scheduler and startup settings."),
            ["application_startup_task_disabled"] = (
                "实际状态：计划任务存在但已禁用",
                "Actual status: scheduled task exists but is disabled"),
            ["application_startup_task_removed"] = (
                "Windows 开机任务已删除；本机开机配置未修改",
                "The Windows startup task was removed; the local startup configuration was not changed"),
            ["application_observed_voltage"] = (
                "实测 {0:F4} V",
                "Observed {0:F4} V"),
            ["application_apply_title"] = ("应用 Curve Optimizer", "Apply Curve Optimizer"),
            ["application_apply_phrase"] = (
                "此操作会通过 SMU 立即临时应用 CO，不会写入 BIOS/NVRAM，重启后失效；请输入 I UNDERSTAND 继续",
                "This temporarily applies CO through SMU without writing BIOS/NVRAM and resets after restart. Enter I UNDERSTAND to continue"),
            ["application_no_co_changes"] = (
                "目标 CO 与当前硬件读数相同；仍会执行完整写入和读回校验。",
                "Target CO values already match the hardware; full write and read-back verification will still run."),
            ["application_apply_warning"] = (
                "即将通过 SMU 临时应用以下完整 CO 配置：\n\n{0}\n\n失败时会尝试恢复应用前的完整配置。",
                "The following complete CO configuration will be applied temporarily through SMU:\n\n{0}\n\nOn failure, CurveAlign attempts to restore the complete previous configuration."),
            ["application_apply_complete"] = (
                "CO 已临时应用并通过逐核心读回校验，当前数值已保存为本机最后应用配置",
                "CO values were applied temporarily, passed per-core read-back verification, and were saved as the local last-applied configuration"),
            ["application_start_load"] = ("启动负载", "Start load"),
            ["application_load_test"] = ("负载测试", "Load testing"),
            ["application_load_not_running"] = ("负载未运行", "No load is running"),
            ["application_load_not_running_hint"] = (
                "选择轻负载进行 CO 调试，或使用重负载辅助检查稳定性",
                "Use the light load for CO tuning or the heavy load to help check stability"),
            ["application_light_load_running"] = (
                "轻负载运行中",
                "Light load running"),
            ["application_stop_load"] = ("停止负载", "Stop load"),
            ["application_load_transitioning"] = ("正在切换…", "Switching…"),
            ["application_load_warning_title"] = (
                "启动 CO 调试轻负载",
                "Start CO tuning light load"),
            ["application_load_warning"] = (
                "本负载为轻负载，用于 CO 调试。本负载稳定不代表系统稳定，不稳定的参数可能导致系统蓝屏或死机。",
                "This is a light load for CO tuning. Passing this load does not mean the system is stable. Unstable settings may cause a blue screen or system hang."),
            ["application_load_started"] = (
                "轻负载已启动；可继续应用 CO 并观察实时电压",
                "Light load started; CO can remain adjustable while live voltage is monitored"),
            ["application_load_stopped"] = (
                "轻负载已停止",
                "Light load stopped"),
            ["application_load_failed"] = (
                "轻负载或实时电压监控异常停止",
                "The light load or live-voltage monitor stopped unexpectedly"),
            ["application_live_voltage"] = ("实时电压", "Live voltage"),
            ["application_start_heavy_load"] = (
                "启动重负载",
                "Start heavy load"),
            ["application_stop_heavy_load"] = (
                "停止重负载",
                "Stop heavy load"),
            ["application_heavy_load_warning_title"] = (
                "启动稳定性重负载",
                "Start stability heavy load"),
            ["application_heavy_load_warning"] = (
                "重负载会持续占用全部逻辑处理器，并可能显著提高 CPU 温度和整机功耗。不稳定的 CO/FMax 可能导致蓝屏、冻结、意外重启或数据丢失。它用于辅助检查接近 Cinebench R23 多核压力水平下的稳定性，但通过测试不代表任何场景绝对稳定。请确认散热正常并持续观察温度；异常时立即停止。",
                "The heavy load continuously uses all logical processors and can significantly increase CPU temperature and system power. Unstable CO/FMax settings may cause a BSOD, freeze, unexpected restart, or data loss. It helps check stability at a pressure level comparable to Cinebench R23 multi-core, but passing does not guarantee stability in every workload. Confirm cooling is working, monitor temperature, and stop immediately if anything is abnormal."),
            ["application_heavy_load_warming"] = (
                "重负载正在预热；计时将在进入稳定阶段后开始",
                "Heavy load is warming up; timing starts after the steady phase begins"),
            ["application_heavy_load_started"] = (
                "重负载已进入稳定阶段；可继续应用 CO 或 FMax，成功读回后计时重新开始",
                "Heavy load is in the steady phase; CO or FMax can still be applied, and verified application restarts the timer"),
            ["application_heavy_load_stopped"] = (
                "重负载已停止；已保留本次稳定阶段时长",
                "Heavy load stopped; the steady-phase duration has been retained"),
            ["application_heavy_load_failed"] = (
                "重负载或 Arca Vcore/Tctl-Tdie 遥测异常停止",
                "The heavy load or Arca Vcore/Tctl-Tdie telemetry stopped unexpectedly"),
            ["application_load_mode_conflict"] = (
                "轻负载与重负载不能同时运行",
                "Light and heavy loads cannot run at the same time"),
            ["application_heavy_elapsed"] = (
                "稳定阶段计时",
                "Steady-phase time"),
            ["application_load_phase"] = ("运行状态", "Load status"),
            ["application_heavy_vcore"] = (
                "Vcore（运行中/最后读数）",
                "Vcore (current/last reading)"),
            ["application_heavy_temperature"] = (
                "CPU 温度（Tctl/Tdie，运行中/最后读数）",
                "CPU temperature (Tctl/Tdie, current/last reading)"),
            ["application_heavy_phase_starting"] = (
                "正在启动重负载",
                "Starting heavy load"),
            ["application_heavy_phase_warming"] = (
                "重负载预热中",
                "Heavy load warming up"),
            ["application_heavy_phase_steady"] = (
                "重负载稳定阶段",
                "Heavy load steady phase"),
            ["application_heavy_phase_stopped"] = (
                "重负载已停止",
                "Heavy load stopped"),
            ["application_fmax_title"] = ("应用 FMax", "Apply FMax"),
            ["application_fmax_warning"] = (
                "即将通过 SMU 把当前 FMax 从 {0} MHz 临时改为 {1} MHz；不会写入 BIOS/NVRAM，失败时会恢复原值。",
                "SMU will temporarily change FMax from {0} MHz to {1} MHz without writing BIOS/NVRAM. The previous value is restored on failure."),
            ["application_fmax_complete"] = (
                "FMax 已临时应用并通过读回校验",
                "FMax was applied temporarily and passed read-back verification"),
            ["result_order"] = ("结果排列", "Result order"),
            ["quality_order"] = ("按体质排名", "Quality rank"),
            ["core_order"] = ("按核心编号", "Core number"),
            ["software_settings"] = ("软件设置", "Settings"),
            ["hardware_info"] = ("硬件信息", "Hardware information"),
            ["hardware_summary"] = ("硬件摘要", "Hardware summary"),
            ["hardware_summary_hint"] = (
                "处理器、主板、固件与 SMU 版本信息",
                "Processor, motherboard, firmware, and SMU version information"),
            ["hardware_cpu"] = ("CPU", "CPU"),
            ["hardware_cpuid"] = ("CPUID", "CPUID"),
            ["hardware_model"] = ("型号", "Model"),
            ["hardware_package"] = ("封装", "Package"),
            ["hardware_configuration"] = ("配置", "Configuration"),
            ["hardware_mb_vendor"] = ("主板厂商", "Motherboard vendor"),
            ["hardware_mb_model"] = ("主板型号", "Motherboard model"),
            ["hardware_bios"] = ("BIOS", "BIOS"),
            ["hardware_firmware"] = ("固件", "Firmware"),
            ["hardware_smu"] = ("SMU", "SMU"),
            ["hardware_info_source"] = (
                "信息来源：Arca SMU CLI 0.5.0 · 只读检测",
                "Source: Arca SMU CLI 0.5.0 · read-only probe"),
            ["hardware_info_captured"] = (
                "采集时间：{0}",
                "Captured: {0}"),
            ["hardware_info_unavailable"] = (
                "尚未成功采集硬件信息。请确认 PawnIO 已安装，然后重新检测。",
                "Hardware information has not been captured. Confirm that PawnIO is installed, then retry."),
            ["hardware_info_cached_error"] = (
                "正在显示上一次成功结果；本次检测失败：{0}",
                "Showing the last successful result; this probe failed: {0}"),
            ["hardware_info_refresh"] = ("重新检测并更新", "Refresh and update"),
            ["hardware_info_copy"] = ("复制硬件报告", "Copy hardware report"),
            ["hardware_info_close"] = ("关闭", "Close"),
            ["hardware_info_refreshing"] = ("正在进行只读硬件检测…", "Running the read-only hardware probe…"),
            ["hardware_info_copied"] = ("硬件报告已复制", "Hardware report copied"),
            ["hardware_info_busy"] = (
                "请等待当前操作完成后再检测硬件信息",
                "Wait for the current operation to finish before probing hardware information"),
            ["fmax_label"] = ("FMax", "FMax"),
            ["fmax_standard"] = ("标准 FMax", "Std. FMax"),
            ["fmax_at_detection"] = ("检测时 {0} MHz", "Detected {0} MHz"),
            ["idle"] = ("空闲", "Idle"),
            ["completed"] = ("已完成", "Completed"),
            ["all"] = ("全部", "All"),
            ["stopped"] = ("已停止", "Stopped"),
            ["running"] = ("运行中", "Running"),
            ["waiting"] = ("等待", "Waiting"),
            ["testing"] = ("测试中", "Testing"),
            ["baseline_complete"] = ("基线完成", "Baseline complete"),
            ["zero_offset_baseline"] = (
                "正在测量全核 CO=0 基准",
                "Measuring the all-core CO=0 baseline"),
            ["zero_offset_baseline_ccd"] = (
                "正在测量 CCD{0} 的 CO=0 基准",
                "Measuring the CCD{0} CO=0 baseline"),
            ["zero_offset_baseline_complete"] = (
                "全核 CO=0 基准测量完成",
                "All-core CO=0 baseline complete"),
            ["aligned_profile_complete"] = (
                "最终对齐档完成：{0:F4} V",
                "Final-alignment profile complete: {0:F4} V"),
            ["reverse_search"] = ("向 0 回溯", "Searching back toward 0"),
            ["inherited_start"] = ("继承加速", "Inherited acceleration"),
            ["start_too_deep"] = ("起点过深  向 0 回溯", "Starting point too deep  searching back toward 0"),
            ["restoring"] = ("恢复中", "Restoring"),
            ["rank"] = ("排名", "Rank"),
            ["core"] = ("核心", "Core"),
            ["type"] = ("类型", "Type"),
            ["test_co"] = ("测试 CO", "Test CO"),
            ["measured_voltage"] = ("测量电压", "Measured voltage"),
            ["status"] = ("状态", "Status"),
            ["normal"] = ("普通", "Normal"),
            ["gold_core"] = ("金核心", "Gold core"),
            ["silver_core"] = ("银核心", "Silver core"),
            ["measured_gold"] = ("实测金核心", "Measured gold core"),
            ["measured_silver"] = ("实测银核心", "Measured silver core"),
            ["reference"] = ("参考", "Reference"),
            ["pending_core"] = ("待测", "Pending"),
            ["fast"] = ("推荐", "Recommended"),
            ["standard"] = ("标准", "Standard"),
            ["precise"] = ("精确", "Precise"),
            ["custom"] = ("自定义", "Custom"),
            ["low"] = ("低  -30", "Low  -30"),
            ["medium"] = ("中  -40", "Medium  -40"),
            ["high"] = ("高  -50", "High  -50"),
            ["mode_search"] = ("CO 范围 {0} 至 0", "CO range {0} to 0"),
            ["select_sensor"] = ("请先选择电压传感器", "Select a voltage sensor first"),
            ["ccd_topology_unavailable"] = (
                "无法根据本地 CPU 档案与当前紧凑 CO 数量确定 CCD 布局，请重新检测环境",
                "The local CPU profile and current compact CO count do not define a usable CCD layout. Detect the environment again."),
            ["confirm_title"] = ("请确认", "Confirmation"),
            ["run_confirm_title"] = ("开始实时硬件调节计算", "Start live hardware tuning"),
            ["phrase_title"] = ("安全验证", "Safety check"),
            ["ranking_confirm_title"] = ("自动测量核心排名", "Measure core ranking automatically"),
            ["profile_confirm_title"] = ("继续下一档", "Continue to the next profile"),
            ["smoke_confirm_title"] = ("实时硬件调节自检", "Live hardware tuning check"),
            ["hardware_requirements"] = (
                "实时硬件调节需要 Windows 10 或 11 x64、管理员权限、AMD Ryzen 处理器以及已就绪的内置组件",
                "Live hardware tuning requires Windows 10 or 11 x64, administrator rights, an AMD Ryzen processor, and ready bundled components"),
            ["already_running"] = (
                "CurveAlign 已经在运行 请先关闭现有窗口",
                "CurveAlign is already running. Close the existing window first"),
            ["start_warning"] = (
                "计算会临时改动 CO 和 FMax，不写入 BIOS。结束时尝试恢复原值。请先保存工作，死机或断电可能导致恢复失败。",
                "This run temporarily changes CO and FMax. CurveAlign will try to restore both. Save your work first. A crash or power loss can prevent recovery."),
            ["fmax_initial"] = ("本次启动前 FMax 为 {0} MHz。", "Pre-run FMax is {0} MHz."),
            ["fmax_standard_choice"] = (
                "仅当本次结果有效时，改用型号标准 FMax {0} MHz 收尾。",
                "Finish at the catalog FMax of {0} MHz only if this run produces a valid result."),
            ["fmax_changed"] = (
                "确认后 FMax 从 {0} 变为 {1} MHz，已在写入前停止。请重新检测。",
                "FMax changed from {0} to {1} MHz after confirmation. Stopped before writing. Run detection again."),
            ["sweep_preview"] = (
                "追加扫频（{0} 个窗口，采样约 {1} 分钟，另需等待稳定和切换频率）。跳过仍保留对齐和已有曲线。",
                "Add a sweep ({0} windows, ~{1} min plus settling and switching). Skipping it keeps alignment and prior curves."),
            ["phrase_prompt"] = (
                "请完整输入 I UNDERSTAND",
                "Enter I UNDERSTAND exactly"),
            ["ranking_valid"] = ("核心排名可用", "Core ranking is valid"),
            ["ranking_invalid"] = ("排名必须包含每个核心且不能重复", "Ranking must contain every core exactly once"),
            ["ranking_empty"] = (
                "未填写  开始计算时可使用实测电压自动排名",
                "Not entered  measured-voltage ranking is available at start"),
            ["ranking_empty_help"] = (
                "核心排名尚未填写。点击“开始计算”后，可选择使用实测电压自动排名。",
                "Core ranking has not been entered. After clicking Start, you can choose measured-voltage automatic ranking."),
            ["ranking_incomplete"] = ("请检查核心排名", "Check the core ranking"),
            ["ranking_measuring"] = (
                "等待实测排名  当前按核心编号扫描",
                "Waiting for measured ranking  scanning in core-number order"),
            ["ranking_empty_prompt"] = (
                "未填入核心体质排名。\n\nCurveAlign 将先按核心编号完成基线测量，然后自动启用“按实测电压排名并加速”。获得实测排名后会自动回填并保存。\n\n是否继续运行？",
                "No core-quality ranking has been entered.\n\nCurveAlign will measure the baseline in core-number order, then enable measured-voltage ranking and acceleration. The measured ranking will be filled in and saved automatically.\n\nContinue?"),
            ["ranking_save_failed"] = (
                "实测排名已回填，但配置保存失败  {0}",
                "Measured ranking was filled in, but saving failed  {0}"),
            ["smoke_confirm"] = (
                "当前 CO  {0}\n\n自检会将全部核心写入 CO=0 并验证读回\n两秒后重复验证，随后恢复并验证当前每核 CO 原值",
                "Current CO  {0}\n\nThis check writes CO=0 to every core and verifies the read-back\nIt repeats the check after two seconds, then restores and verifies every original per-core CO value"),
            ["smoke_complete"] = (
                "实时硬件调节自检通过\n初始 CO  {0}\n全部核心已恢复并验证为自检前原值",
                "Live hardware tuning check passed\nInitial CO  {0}\nEvery core was restored and verified at its original value"),
            ["smoke_close_wait"] = (
                "正在完成 CO 写入验证并恢复原值\n恢复结束后窗口会自动关闭",
                "Completing the CO write check and restoring original values\nThe window will close automatically afterward"),
            ["run_close_wait"] = (
                "正在停止计算并恢复硬件设置\n恢复结束后窗口会自动关闭",
                "Stopping the run and restoring hardware settings\nThe window will close automatically afterward"),
            ["error"] = ("错误", "Error"),
            ["session_complete"] = (
                "计算已完成并导出结果，CO 已恢复{0}。",
                "Run complete. Results were exported and CO was restored{0}."),
            ["report_export_failed"] = (
                "计算已完成，CO 已恢复{0}。本机历史已保存，但报告未完整导出。请检查目录权限和剩余空间，再从历史记录导出，无需重新计算。\n\n{1}",
                "Run complete. CO was restored{0}. History was saved locally, but report export failed. Check folder permissions and free space, then export from history without rerunning the calculation.\n\n{1}"),
            ["lite_session_complete"] = (
                "计算已完成，CO 已恢复{1}。以下是本机计算出的完整逐核心 CO 值（仅显示，未应用）：\n\n{0}",
                "Run complete and CO was restored{1}. These are the complete per-core CO values calculated locally (shown only; not applied):\n\n{0}"),
            ["session_cancelled"] = (
                "计算已停止，全部核心 CO 已恢复为运行前原值{0}。",
                "Run stopped; every core CO was restored to its pre-run value{0}."),
            ["fmax_restored_suffix"] = (
                "，FMax 已读回核实为 {0} MHz",
                ". FMax was verified at {0} MHz"),
            ["session_complete_title"] = ("计算完成", "Alignment complete"),
            ["session_cancelled_title"] = ("计算已停止", "Alignment stopped"),
            ["next_profile"] = (
                "全部 CCD 已完成 {0:F4} V 档。继续将进入 {1:F4} V 档，使用更深的负压。",
                "All CCDs completed the {0:F4} V profile. Continuing targets {1:F4} V with deeper negative offsets."),
            ["baseline_progress"] = ("基线扫描  {0} / {1}", "Baseline scan  {0} / {1}"),
            ["measured_ranking_summary"] = (
                "实测排名  低电压优先  {0}",
                "Measured ranking  lower voltage first  {0}"),
            ["reference_locked"] = (
                "参考已锁定  核心 {0}  原排名 {1}",
                "Reference locked  core {0}  original rank {1}"),
            ["core_progress"] = ("{0} / {1} 个核心", "{0} / {1} cores"),
            ["measuring_default_reference"] = (
                "回填结果 CO  测量第一档参考电压",
                "Applying result CO values  measuring the first profile reference"),
            ["building_target_profile"] = (
                "负压极限测试  生成 {0:F2} V 配置",
                "Voltage-limit test  building the {0:F2} V profile"),
            ["testing_target_core"] = (
                "目标 {0:F2} V  测试核心 {1}",
                "Target {0:F2} V  testing core {1}"),
            ["default_reference_voltage"] = (
                "第一档参考电压  {0:F4} V",
                "First profile reference  {0:F4} V"),
            ["target_profile_complete"] = (
                "{0:F2} V 配置已完成",
                "{0:F2} V profile complete"),
            ["original_fmax_recorded"] = (
                "已记录运行前 FMax {0} MHz",
                "Pre-run FMax recorded  {0} MHz"),
            ["test_fmax_applied"] = (
                "测试 FMax 已应用并读回  {0} MHz",
                "Test FMax applied and verified  {0} MHz"),
            ["restoring_target_fmax"] = (
                "正在恢复指定 FMax {0} MHz",
                "Restoring designated FMax {0} MHz"),
            ["restore_failed"] = ("恢复失败", "Restore failed"),
            ["restored_to_fmax"] = ("已恢复至 {0} MHz", "Restored to {0} MHz"),
            ["original_value_confirmed"] = ("已确认原值", "Original value confirmed"),
            ["restoring_all"] = (
                "正在恢复全部核心 CO 和指定 FMax",
                "Restoring every core CO and the designated FMax"),
            ["all_cores_zero"] = (
                "全部核心 CO 已恢复为运行前原值",
                "Every core CO was restored to its pre-run value"),
            ["run_failed_restore"] = (
                "运行失败  已尝试恢复 CO 和 FMax",
                "Run failed  CO and FMax restoration was attempted"),
            ["matched"] = ("已匹配", "Matched"),
            ["nearest_match"] = ("最接近", "Nearest match"),
            ["limit_reached"] = ("达到下限", "Limit reached"),
            ["measurement_unstable"] = ("测量不稳定", "Measurement unstable"),
            ["sensor_failure"] = ("传感器失败", "Sensor failure"),
            ["cancelled"] = ("已停止", "Cancelled"),
            ["failed"] = ("失败", "Failed"),
        };

    public Localizer(UiLanguage language)
    {
        Language = language == UiLanguage.System
            ? CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
                ? UiLanguage.ZhCn
                : UiLanguage.English
            : language;
    }

    public UiLanguage Language { get; }
    public string this[string key] =>
        Text.TryGetValue(key, out var value)
            ? Language == UiLanguage.ZhCn ? value.Zh : value.En
            : key;

    public string Format(string key, params object?[] values) =>
        string.Format(CultureInfo.CurrentCulture, this[key], values);
}
