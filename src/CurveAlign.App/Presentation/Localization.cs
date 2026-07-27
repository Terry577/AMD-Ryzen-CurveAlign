using System.Globalization;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Presentation;

public sealed class Localizer
{
    private static readonly Dictionary<string, (string Zh, string En)> Text =
        new Dictionary<string, (string, string)>
        {
            ["subtitle"] = ("AMD Ryzen 核心曲线电压对齐", "AMD Ryzen per-core voltage alignment"),
            ["system_overview"] = ("系统概览", "System overview"),
            ["processor"] = ("处理器", "Processor"),
            ["cores_threads"] = ("核心 / 线程", "Cores / Threads"),
            ["administrator"] = ("管理员权限", "Administrator"),
            ["yes"] = ("是", "Yes"),
            ["no"] = ("否", "No"),
            ["ready"] = ("已就绪", "Ready"),
            ["not_ready"] = ("未就绪", "Not ready"),
            ["smu_cli"] = ("SMU CLI", "SMU CLI"),
            ["sensor_helper"] = ("传感器助手", "Sensor Helper"),
            ["current_sensor"] = ("当前传感器", "Current sensor"),
            ["run_config"] = ("运行配置", "Run configuration"),
            ["voltage_sensor"] = ("电压传感器", "Voltage sensor"),
            ["refresh"] = ("刷新", "Refresh"),
            ["core_ranking"] = ("核心排名", "Core ranking"),
            ["validate_ranking"] = ("验证排名", "Validate ranking"),
            ["sampling_profile"] = ("采样档位", "Sampling profile"),
            ["co_floor"] = ("负压下限", "CO floor"),
            ["internal_load"] = ("内置全线程轻负载", "Built-in all-thread light load"),
            ["measured_rank"] = ("按实测电压排名加速", "Accelerate using measured-voltage ranking"),
            ["voltage_limit"] = ("负压极限测试", "Voltage-limit profiles"),
            ["hardware_write"] = ("启用真实硬件写入", "Enable real hardware writes"),
            ["core_results"] = ("核心结果", "Core results"),
            ["live_status"] = ("实时状态", "Live status"),
            ["phase"] = ("当前阶段", "Phase"),
            ["current_core"] = ("当前核心", "Current core"),
            ["current_co"] = ("当前 CO", "Current CO"),
            ["current_voltage"] = ("当前电压", "Current voltage"),
            ["reference_voltage"] = ("参考电压", "Reference voltage"),
            ["voltage_delta"] = ("电压差", "Voltage delta"),
            ["ranking_summary"] = ("金核心 {0}    银核心 {1}", "Gold core {0}    Silver core {1}"),
            ["sample_progress"] = ("采样 / 进度", "Samples / progress"),
            ["light_load"] = ("轻负载", "Light load"),
            ["test_fmax"] = ("FMax", "FMax"),
            ["elapsed"] = ("运行时间", "Elapsed"),
            ["detect"] = ("检测环境", "Detect environment"),
            ["start"] = ("开始计算", "Start"),
            ["stop_restore"] = ("停止并恢复", "Stop and restore"),
            ["smoke_test"] = ("硬件写入自检", "Hardware write check"),
            ["open_results"] = ("打开结果", "Open results"),
            ["open_logs"] = ("打开日志", "Open logs"),
            ["result_order"] = ("结果排列", "Result order"),
            ["quality_order"] = ("按体质排名", "Quality rank"),
            ["core_order"] = ("按核心编号", "Core number"),
            ["software_settings"] = ("软件设置", "Settings"),
            ["dry_run"] = ("模拟运行", "Dry run"),
            ["hardware_mode"] = ("硬件模式", "Hardware mode"),
            ["fmax_label"] = ("FMax", "FMax"),
            ["idle"] = ("空闲", "Idle"),
            ["completed"] = ("已完成", "Completed"),
            ["all"] = ("全部", "All"),
            ["stopped"] = ("已停止", "Stopped"),
            ["running"] = ("运行中", "Running"),
            ["waiting"] = ("等待", "Waiting"),
            ["testing"] = ("测试中", "Testing"),
            ["baseline_complete"] = ("基线完成", "Baseline complete"),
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
            ["fast"] = ("快速", "Fast"),
            ["standard"] = ("标准（推荐）", "Standard (recommended)"),
            ["precise"] = ("精确", "Precise"),
            ["custom"] = ("自定义", "Custom"),
            ["low"] = ("低  -30", "Low  -30"),
            ["medium"] = ("中  -40", "Medium  -40"),
            ["high"] = ("高  -50", "High  -50"),
            ["mode_search"] = ("CO 范围 {0} 至 0", "CO range {0} to 0"),
            ["select_sensor"] = ("请先选择电压传感器", "Select a voltage sensor first"),
            ["simulated_sensor"] = ("CPU Core Voltage (SVI3 TFN)", "CPU Core Voltage (SVI3 TFN)"),
            ["simulated_cpu"] = ("AMD Ryzen 模拟 8 核处理器", "Simulated 8-core AMD Ryzen processor"),
            ["confirm_title"] = ("请确认", "Confirmation"),
            ["hardware_confirm_title"] = ("启用硬件模式", "Enable Hardware Mode"),
            ["run_confirm_title"] = ("开始硬件计算", "Start hardware alignment"),
            ["phrase_title"] = ("安全验证", "Safety check"),
            ["ranking_confirm_title"] = ("自动测量核心排名", "Measure core ranking automatically"),
            ["profile_confirm_title"] = ("继续下一档", "Continue to the next profile"),
            ["smoke_confirm_title"] = ("硬件写入自检", "Hardware write check"),
            ["hardware_warning"] = (
                "硬件模式会临时写入真实的 Curve Optimizer 和 FMax\n请先保存所有工作",
                "Hardware Mode temporarily writes real Curve Optimizer and FMax values\nSave all work before continuing"),
            ["hardware_requirements"] = (
                "硬件模式需要 Windows 10 或 11 x64 管理员权限 AMD Ryzen 处理器以及已就绪的内置组件",
                "Hardware Mode requires Windows 10 or 11 x64, administrator rights, an AMD Ryzen processor, and ready bundled components"),
            ["already_running"] = (
                "CurveAlign 已经在运行 请先关闭现有窗口",
                "CurveAlign is already running. Close the existing window first"),
            ["start_warning"] = (
                "本轮会写入真实的 Curve Optimizer 和 FMax\n结束或停止时会尝试恢复原值\n系统冻结或断电后无法保证恢复  请先保存所有工作",
                "This run writes real Curve Optimizer and FMax values\nCurveAlign attempts to restore the original values when the run ends or stops\nRecovery is not guaranteed after a hard lock or power loss"),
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
                "当前 CO  {0}\n\n自检只会将全部核心写入 CO=0 并验证读回\n两秒后会再次写入并验证 CO=0",
                "Current CO  {0}\n\nThis check writes CO=0 to every core and verifies the read-back\nIt repeats the write and verification after two seconds"),
            ["smoke_complete"] = (
                "硬件写入自检通过\n初始 CO  {0}\n全部核心已两次确认恢复为 CO=0",
                "Hardware write check passed\nInitial CO  {0}\nAll cores were confirmed at CO=0 twice"),
            ["smoke_close_wait"] = (
                "正在完成全核心 CO=0 验证\n验证结束后窗口会自动关闭",
                "Completing the all-core CO=0 verification\nThe window will close automatically afterward"),
            ["run_close_wait"] = (
                "正在停止计算并恢复硬件设置\n恢复结束后窗口会自动关闭",
                "Stopping the run and restoring hardware settings\nThe window will close automatically afterward"),
            ["error"] = ("错误", "Error"),
            ["session_complete"] = (
                "计算已完成并导出结果，CO 已恢复{0}。",
                "Run complete and results exported; CO was restored{0}."),
            ["session_cancelled"] = (
                "计算已停止，全部核心已恢复为 CO=0{0}。",
                "Run stopped; every core was restored to CO=0{0}."),
            ["fmax_restored_suffix"] = (
                "，FMax 已恢复为原值",
                ", and FMax was restored to its original value"),
            ["session_complete_title"] = ("计算完成", "Alignment complete"),
            ["session_cancelled_title"] = ("计算已停止", "Alignment stopped"),
            ["next_profile"] = (
                "{0:F2} V 配置已完成\n继续生成 {1:F2} V 配置会使用更深的负压",
                "The {0:F2} V profile is complete\nContinuing to {1:F2} V requires deeper negative offsets"),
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
                "已记录原始 FMax {0} MHz",
                "Original FMax recorded  {0} MHz"),
            ["test_fmax_applied"] = (
                "测试 FMax 已应用并读回  {0} MHz",
                "Test FMax applied and verified  {0} MHz"),
            ["restoring_original_fmax"] = (
                "正在恢复原始 FMax {0} MHz",
                "Restoring original FMax {0} MHz"),
            ["restore_failed"] = ("恢复失败", "Restore failed"),
            ["restored_to_fmax"] = ("已恢复至 {0} MHz", "Restored to {0} MHz"),
            ["original_value_confirmed"] = ("已确认原值", "Original value confirmed"),
            ["restoring_all"] = (
                "正在恢复全部核心 CO 和原始 FMax",
                "Restoring every core CO and the original FMax"),
            ["all_cores_zero"] = ("全部核心已恢复为 CO=0", "Every core was restored to CO=0"),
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
