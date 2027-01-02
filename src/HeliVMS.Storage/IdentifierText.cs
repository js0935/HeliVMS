using System.Text;
using System.Text.RegularExpressions;

namespace HeliVMS.Storage;

/// <summary>
/// §469 程式內部識別碼的在地化：稽核動作代碼（<c>recording.start</c>、<c>settings.set</c>、
/// <c>access.card.expiry_check</c>…）、設定鍵（<c>ntp.request_utc</c>…）與詳情鍵名
/// （<c>source=… mode=…</c> 的 <c>source</c>／<c>mode</c>）逐段翻成看得懂的語言。
///
/// <para>
/// 儲存層的識別碼完全不動（篩選、查詢、匯出與稽核對照都靠它）；只在顯示時轉換。
/// 任一段認不出來就整串原樣回傳（<see cref="TryLabel"/> 回 false），
/// 避免把自訂事件類型或設定鍵翻成半中半英的怪字。
/// </para>
/// </summary>
public static class IdentifierText
{
    /// <summary>單一段代碼的三語對照表（鍵一律小寫）。</summary>
    private static readonly Dictionary<string, (string ZhHant, string ZhHans, string En)> Tokens = new(StringComparer.OrdinalIgnoreCase)
    {
        ["access"] = ("門禁", "门禁", "Access"),
        ["account"] = ("帳號", "账号", "Account"),
        ["ack"] = ("確認", "确认", "Acknowledge"),
        ["acquired"] = ("取得", "取得", "Acquired"),
        ["action"] = ("動作", "动作", "Action"),
        ["activate"] = ("啟用", "启用", "Activate"),
        ["add"] = ("新增", "新增", "Add"),
        ["adddoor"] = ("加入門", "加入门", "Add door"),
        ["addzone"] = ("加入時段", "加入时段", "Add zone"),
        ["alarm"] = ("警報", "警报", "Alarm"),
        ["alert"] = ("告警", "告警", "Alert"),
        ["all"] = ("全部", "全部", "All"),
        ["allow"] = ("允許", "允许", "Allow"),
        ["app"] = ("應用程式", "应用程式", "App"),
        ["apply"] = ("套用", "套用", "Apply"),
        ["assign"] = ("指派", "指派", "Assign"),
        ["audio"] = ("音訊", "音频", "Audio"),
        ["auth"] = ("認證", "认证", "Auth"),
        ["auto"] = ("自動", "自动", "Auto"),
        ["backup"] = ("備份", "备份", "Backup"),
        ["batch"] = ("批次", "批次", "Batch"),
        ["block"] = ("封鎖", "封锁", "Block"),
        ["blocked"] = ("已封鎖", "已封锁", "Blocked"),
        ["by"] = ("依", "依", "By"),
        ["bytes"] = ("位元組", "字节", "Bytes"),
        ["camera"] = ("攝影機", "摄影机", "Camera"),
        ["cancel"] = ("取消", "取消", "Cancel"),
        ["card"] = ("卡片", "卡片", "Card"),
        ["central"] = ("中央", "中央", "Central"),
        ["channel"] = ("頻道", "频道", "Channel"),
        ["check"] = ("檢查", "检查", "Check"),
        ["checkin"] = ("簽到", "签到", "Check-in"),
        ["checkout"] = ("簽離", "签离", "Check-out"),
        ["class"] = ("類別", "类别", "Class"),
        ["clear"] = ("清除", "清除", "Clear"),
        ["code"] = ("代碼", "代码", "Code"),
        ["command"] = ("命令", "命令", "Command"),
        ["config"] = ("設定", "设置", "Config"),
        ["controller"] = ("控制器", "控制器", "Controller"),
        ["count"] = ("數量", "数量", "Count"),
        ["create"] = ("建立", "建立", "Create"),
        ["credentials"] = ("憑證", "凭证", "Credentials"),
        ["days"] = ("天", "天", "Days"),
        ["db"] = ("資料庫", "数据库", "Database"),
        ["delete"] = ("刪除", "删除", "Delete"),
        ["department"] = ("部門", "部门", "Department"),
        ["device"] = ("設備", "设备", "Device"),
        ["di"] = ("DI", "DI", "DI"),
        ["disable"] = ("停用", "停用", "Disable"),
        ["disk"] = ("磁碟", "磁盘", "Disk"),
        ["disposition"] = ("處置", "处置", "Disposition"),
        ["done"] = ("完成", "完成", "Done"),
        ["door"] = ("門", "门", "Door"),
        ["doorlink"] = ("門連動", "门联动", "Door link"),
        ["download"] = ("下載", "下载", "Download"),
        ["draft"] = ("草稿", "草稿", "Draft"),
        ["dt"] = ("時間", "时间", "Timestamp"),
        ["duration"] = ("時長", "时长", "Duration"),
        ["duress"] = ("脅迫", "胁迫", "Duress"),
        ["elevator"] = ("電梯", "电梯", "Elevator"),
        ["employee"] = ("人員", "人员", "Employee"),
        ["enable"] = ("啟用", "启用", "Enable"),
        ["enabled"] = ("開關", "开关", "Enabled"),
        ["enqueue"] = ("排入佇列", "排入队列", "Enqueue"),
        ["error"] = ("錯誤", "错误", "Error"),
        ["events"] = ("事件", "事件", "Events"),
        ["evidence"] = ("證據", "证据", "Evidence"),
        ["expire"] = ("到期", "到期", "Expire"),
        ["expired"] = ("已過期", "已过期", "Expired"),
        ["expiring"] = ("即將到期", "即将到期", "Expiring"),
        ["expiry"] = ("到期", "到期", "Expiry"),
        ["export"] = ("匯出", "导出", "Export"),
        ["fail"] = ("失敗", "失败", "Fail"),
        ["failed"] = ("失敗", "失败", "Failed"),
        ["file"] = ("檔案", "档案", "File"),
        ["floor"] = ("樓層", "楼层", "Floor"),
        ["folder"] = ("資料夾", "文件夹", "Folder"),
        ["format"] = ("格式", "格式", "Format"),
        ["fps"] = ("FPS", "FPS", "FPS"),
        ["full"] = ("已滿", "已满", "Full"),
        ["group"] = ("群組", "群组", "Group"),
        ["heartbeat"] = ("心跳", "心跳", "Heartbeat"),
        ["height"] = ("高度", "高度", "Height"),
        ["history"] = ("歷史", "历史", "History"),
        ["hold"] = ("鎖定", "锁定", "Hold"),
        ["holiday"] = ("假日", "假日", "Holiday"),
        ["host"] = ("主機", "主机", "Host"),
        ["hours"] = ("小時", "小时", "Hours"),
        ["id"] = ("編號", "编号", "ID"),
        ["import"] = ("匯入", "导入", "Import"),
        ["integrity"] = ("完整性", "完整性", "Integrity"),
        ["interlock"] = ("互鎖", "互锁", "Interlock"),
        ["interval"] = ("間隔", "间隔", "Interval"),
        ["io"] = ("IO", "IO", "IO"),
        ["job"] = ("工作", "工作", "Job"),
        ["key"] = ("金鑰", "金钥", "Key"),
        ["kind"] = ("種類", "种类", "Kind"),
        ["lang"] = ("語言", "语言", "Language"),
        ["last"] = ("上次", "上次", "Last"),
        ["legacy"] = ("舊版", "旧版", "Legacy"),
        ["legal"] = ("法定", "法定", "Legal"),
        ["level"] = ("等級", "等级", "Level"),
        ["license"] = ("授權", "授权", "License"),
        ["limit"] = ("上限", "上限", "Limit"),
        ["link"] = ("關聯", "关联", "Link"),
        ["links"] = ("關聯", "关联", "Links"),
        ["live"] = ("即時", "即时", "Live"),
        ["lockout"] = ("鎖定", "锁定", "Lockout"),
        ["login"] = ("登入", "登入", "Login"),
        ["maintenance"] = ("維護", "维护", "Maintenance"),
        ["map"] = ("地圖", "地图", "Map"),
        ["matrix"] = ("矩陣", "矩阵", "Matrix"),
        ["max"] = ("最高", "最高", "Max"),
        ["member"] = ("成員", "成员", "Member"),
        ["migrate"] = ("搬移", "搬移", "Migrate"),
        ["min"] = ("最低", "最低", "Min"),
        ["missing"] = ("缺少", "缺少", "Missing"),
        ["mode"] = ("模式", "模式", "Mode"),
        ["modes"] = ("模式", "模式", "Modes"),
        ["monitor"] = ("監看", "监看", "Monitor"),
        ["move"] = ("移動", "移动", "Move"),
        ["name"] = ("名稱", "名称", "Name"),
        ["node"] = ("節點", "节点", "Node"),
        ["ntp"] = ("NTP", "NTP", "NTP"),
        ["ok"] = ("成功", "成功", "OK"),
        ["online"] = ("上線", "上线", "Online"),
        ["open"] = ("開門", "开门", "Open"),
        ["operation"] = ("操作", "操作", "Operation"),
        ["orphan"] = ("孤立", "孤立", "Orphan"),
        ["output"] = ("輸出", "输出", "Output"),
        ["ownership"] = ("擁有權", "拥有权", "Ownership"),
        ["parameter"] = ("參數", "参数", "Parameter"),
        ["password"] = ("密碼", "密码", "Password"),
        ["path"] = ("路徑", "路径", "Path"),
        ["patrol"] = ("巡航", "巡航", "Patrol"),
        ["permission"] = ("權限", "权限", "Permission"),
        ["person"] = ("人員", "人员", "Person"),
        ["pins"] = ("密碼", "密码", "PINs"),
        ["plan"] = ("計畫", "计划", "Plan"),
        ["port"] = ("連接埠", "连接埠", "Port"),
        ["priority"] = ("優先", "优先", "Priority"),
        ["provider"] = ("供應商", "供应商", "Provider"),
        ["rate"] = ("速率", "速率", "Rate"),
        ["reason"] = ("原因", "原因", "Reason"),
        ["reboot"] = ("重新開機", "重新开机", "Reboot"),
        ["reconnect"] = ("重新連線", "重新连线", "Reconnect"),
        ["record"] = ("記錄", "记录", "Record"),
        ["recording"] = ("錄影", "录像", "Recording"),
        ["redaction"] = ("遮蔽", "遮蔽", "Redaction"),
        ["relay"] = ("繼電器", "继电器", "Relay"),
        ["remove"] = ("移除", "移除", "Remove"),
        ["removedoor"] = ("移除門", "移除门", "Remove door"),
        ["removezone"] = ("移除時段", "移除时段", "Remove zone"),
        ["rename"] = ("重新命名", "重新命名", "Rename"),
        ["repair"] = ("修復", "修复", "Repair"),
        ["request"] = ("請求", "请求", "Request"),
        ["reservation"] = ("預約", "预约", "Reservation"),
        ["restart"] = ("重新啟動", "重新启动", "Restart"),
        ["result"] = ("結果", "结果", "Result"),
        ["retry"] = ("重試", "重试", "Retry"),
        ["revoke"] = ("撤銷", "撤销", "Revoke"),
        ["role"] = ("角色", "角色", "Role"),
        ["rollback"] = ("回滾", "回滚", "Rollback"),
        ["rotate"] = ("輪替", "轮替", "Rotate"),
        ["rule"] = ("規則", "规则", "Rule"),
        ["run"] = ("執行", "执行", "Run"),
        ["save"] = ("儲存", "储存", "Save"),
        ["schedule"] = ("排程", "排程", "Schedule"),
        ["sd"] = ("SD", "SD", "SD"),
        ["seen"] = ("驗證", "验证", "Seen"),
        ["segments"] = ("分段", "分段", "Segments"),
        ["sensitivity"] = ("靈敏度", "灵敏度", "Sensitivity"),
        ["server"] = ("伺服器", "服务器", "Server"),
        ["set"] = ("變更", "变更", "Set"),
        ["settings"] = ("設定", "设置", "Settings"),
        ["severity"] = ("嚴重度", "严重度", "Severity"),
        ["share"] = ("分享", "分享", "Share"),
        ["show"] = ("顯示", "显示", "Show"),
        ["signing"] = ("簽章", "签章", "Signing"),
        ["size"] = ("大小", "大小", "Size"),
        ["snapshot"] = ("快照", "快照", "Snapshot"),
        ["source"] = ("來源", "来源", "Source"),
        ["stalled"] = ("停滯", "停滞", "Stalled"),
        ["start"] = ("開始", "开始", "Start"),
        ["state"] = ("狀態", "状态", "State"),
        ["status"] = ("狀態", "状态", "Status"),
        ["stop"] = ("停止", "停止", "Stop"),
        ["stream"] = ("串流", "串流", "Stream"),
        ["streams"] = ("串流", "串流", "Streams"),
        ["switch"] = ("切換", "切换", "Switch"),
        ["target"] = ("目標", "目标", "Target"),
        ["task"] = ("任務", "任务", "Task"),
        ["threshold"] = ("門檻", "门槛", "Threshold"),
        ["time"] = ("時間", "时间", "Time"),
        ["timegroup"] = ("時段群組", "时段群组", "Time group"),
        ["timesync"] = ("對時", "对时", "Time sync"),
        ["timezone"] = ("時區", "时区", "Time zone"),
        ["toggle"] = ("切換", "切换", "Toggle"),
        ["triage"] = ("分診", "分诊", "Triage"),
        ["trigger"] = ("觸發", "触发", "Trigger"),
        ["type"] = ("類型", "类型", "Type"),
        ["ui"] = ("介面", "介面", "UI"),
        ["unknown"] = ("未知", "未知", "Unknown"),
        ["update"] = ("更新", "更新", "Update"),
        ["upgrade"] = ("升級", "升级", "Upgrade"),
        ["upload"] = ("上傳", "上传", "Upload"),
        ["url"] = ("網址", "网址", "URL"),
        ["user"] = ("使用者", "使用者", "User"),
        ["utc"] = ("UTC", "UTC", "UTC"),
        ["vacuum"] = ("清理", "清理", "Vacuum"),
        ["value"] = ("值", "值", "Value"),
        ["version"] = ("版本", "版本", "Version"),
        ["visitor"] = ("訪客", "访客", "Visitor"),
        ["vmd"] = ("移動偵測", "移动侦测", "VMD"),
        ["warn"] = ("提醒", "提醒", "Warn"),
        ["width"] = ("寬度", "宽度", "Width"),
        ["zone"] = ("區域", "区域", "Zone"),
    };

    /// <summary>把整串識別碼（<c>recording.start</c>、<c>access.card.expiry_check</c>、<c>ntp.request_utc</c>）逐段翻譯。</summary>
    public static string Label(string lang, string? identifier)
        => TryLabel(lang, identifier, out var label) ? label : identifier ?? string.Empty;

    /// <summary>
    /// 逐段翻譯識別碼；任一段查不到對照就回 false（呼叫端應原樣顯示）。
    /// </summary>
    public static bool TryLabel(string lang, string? identifier, out string label)
    {
        label = identifier ?? string.Empty;
        if (string.IsNullOrWhiteSpace(identifier))
        {
            return false;
        }

        var parts = Split(identifier);
        if (parts.Count == 0)
        {
            return false;
        }

        var words = new List<string>(parts.Count);
        foreach (var part in parts)
        {
            if (!Tokens.TryGetValue(part, out var entry))
            {
                return false;
            }

            words.Add(Pick(lang, entry));
        }

        label = Join(lang, words);
        return true;
    }

    /// <summary>
    /// 詳情鍵名（例如 <c>source</c>／<c>mode</c>／<c>warnDays</c>）的翻譯；規則與 <see cref="TryLabel"/> 相同，認不出回 false。
    /// </summary>
    public static bool TryTokenLabel(string lang, string? token, out string label)
        => TryLabel(lang, token, out label);

    private static List<string> Split(string identifier)
    {
        var parts = new List<string>();
        foreach (var chunk in identifier.Split(['.', '_', '/', '-', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (Match match in Regex.Matches(chunk, "[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+"))
            {
                parts.Add(match.Value.ToLowerInvariant());
            }
        }

        return parts;
    }

    private static string Pick(string lang, (string ZhHant, string ZhHans, string En) entry)
        => I18n.Normalize(lang) switch
        {
            "zh-Hans" => entry.ZhHans,
            "en" => entry.En,
            _ => entry.ZhHant,
        };

    private static string Join(string lang, List<string> words)
    {
        if (string.Equals(I18n.Normalize(lang), "en", StringComparison.Ordinal))
        {
            var text = string.Join(' ', words);
            return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
        }

        var sb = new StringBuilder();
        foreach (var word in words)
        {
            sb.Append(word);
        }

        return sb.ToString();
    }
}
