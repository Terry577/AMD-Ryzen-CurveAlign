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
            ["measured_rank"] = ("按实测电压排名并加速", "Measured-voltage ranking and acceleration"),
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
            ["ranking_summary"] = ("金核心：核心 {0}　银核心：核心 {1}", "Gold: Core {0}    Silver: Core {1}"),
            ["sample_progress"] = ("采样 / 进度", "Samples / progress"),
            ["light_load"] = ("轻负载", "Light load"),
            ["test_fmax"] = ("测试 FMax", "Test FMax"),
            ["elapsed"] = ("运行时间", "Elapsed"),
            ["detect"] = ("检测环境", "Detect environment"),
            ["start"] = ("开始计算", "Start"),
            ["stop_restore"] = ("停止并恢复", "Stop and restore"),
            ["smoke_test"] = ("硬件冒烟测试", "Hardware smoke test"),
            ["open_results"] = ("打开结果", "Open results"),
            ["open_logs"] = ("打开日志", "Open logs"),
            ["result_order"] = ("结果排列", "Result order"),
            ["quality_order"] = ("按体质排名", "Quality rank"),
            ["core_order"] = ("按核心编号", "Core number"),
            ["software_settings"] = ("软件设置", "Settings"),
            ["dry_run"] = ("模拟运行", "Dry run"),
            ["hardware_mode"] = ("硬件模式", "Hardware mode"),
            ["fmax_label"] = ("测试 FMax", "Test FMax"),
            ["idle"] = ("空闲", "Idle"),
            ["completed"] = ("已完成", "Completed"),
            ["all"] = ("全部", "All"),
            ["stopped"] = ("已停止", "Stopped"),
            ["running"] = ("运行中", "Running"),
            ["rank"] = ("排名", "Rank"),
            ["core"] = ("核心", "Core"),
            ["type"] = ("类型", "Type"),
            ["test_co"] = ("测试 CO", "Test CO"),
            ["measured_voltage"] = ("测量电压", "Measured voltage"),
            ["status"] = ("状态", "Status"),
            ["normal"] = ("普通", "Normal"),
            ["reference_core"] = ("实测金核心 · 参考", "Measured gold · reference"),
            ["silver_core"] = ("实测银核心", "Measured silver core"),
            ["fast"] = ("快速", "Fast"),
            ["standard"] = ("标准（推荐）", "Standard (recommended)"),
            ["precise"] = ("精确", "Precise"),
            ["custom"] = ("自定义", "Custom"),
            ["low"] = ("低 (-30)", "Low (-30)"),
            ["medium"] = ("中 (-40)", "Medium (-40)"),
            ["high"] = ("高 (-50)", "High (-50)"),
            ["mode_search"] = ("本次搜索：0 到 {0} CO", "This run: 0 to {0} CO"),
            ["select_sensor"] = ("请选择电压传感器", "Select a voltage sensor"),
            ["simulated_sensor"] = ("CPU Core Voltage (SVI3 TFN)", "CPU Core Voltage (SVI3 TFN)"),
            ["simulated_cpu"] = ("AMD Ryzen 7 9800X3D 8-Core Processor", "AMD Ryzen 7 9800X3D 8-Core Processor"),
            ["confirm_title"] = ("风险确认", "Risk confirmation"),
            ["hardware_warning"] = (
                "Hardware Mode 会临时修改 CPU 的 Curve Optimizer 和 FMax。请先保存所有工作。是否继续？",
                "Hardware Mode temporarily changes Curve Optimizer and FMax. Save all work first. Continue?"),
            ["hardware_requirements"] = (
                "硬件模式要求受支持的 Windows x64、管理员权限、AMD Ryzen，以及已就绪的内置组件。",
                "Hardware Mode requires supported Windows x64, administrator rights, AMD Ryzen, and ready bundled components."),
            ["start_warning"] = (
                "本轮测试会执行真实硬件写入。程序可运行时会尝试恢复全核心 CO=0 和原始 FMax，但无法保证硬锁或断电后的恢复。是否开始？",
                "This run performs real hardware writes. CurveAlign attempts to restore all-core CO=0 and the original FMax while it can run, but cannot recover after a hard lock or power loss. Start?"),
            ["phrase_prompt"] = (
                "请输入 I UNDERSTAND 以继续：",
                "Type I UNDERSTAND to continue:"),
            ["ranking_valid"] = ("核心排名有效。", "Core ranking is valid."),
            ["ranking_invalid"] = ("排名必须包含每个核心且不能重复。", "Ranking must contain every core exactly once."),
            ["ranking_empty_prompt"] = (
                "核心排名为空。是否先按核心编号建立临时顺序，并在本轮按实测电压重新排名？",
                "Core ranking is empty. Create a temporary core-number order and rank by measured voltage for this run?"),
            ["smoke_confirm"] = (
                "冒烟测试只写入全核心 CO=0 并验证读回。是否继续？",
                "The smoke test writes only all-core CO=0 and verifies the read-back. Continue?"),
            ["smoke_complete"] = (
                "硬件冒烟测试完成；所有核心均已读回为 CO=0。",
                "Hardware smoke test completed; all cores read back as CO=0."),
            ["error"] = ("错误", "Error"),
            ["session_complete"] = ("计算完成，硬件状态已恢复。", "Alignment completed and hardware state was restored."),
            ["session_cancelled"] = ("已停止计算并完成恢复。", "Alignment stopped and restoration completed."),
            ["next_profile"] = (
                "已完成 {0:F4} V 档。继续测试更低的 {1:F4} V 档？",
                "Completed {0:F4} V. Continue with the lower {1:F4} V target?"),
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
