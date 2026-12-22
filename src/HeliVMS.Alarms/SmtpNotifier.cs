using System.IO;
using System.Net;
using System.Net.Mail;
using HeliVMS.Shared.Models;

namespace HeliVMS.Alarms;

/// <summary>
/// SMTP 寄送器（§18.5 P1）：事件郵件文字主旨含事件明細。
/// 使用 BCL 的 <see cref="SmtpClient"/>（csproj 已 NoWarn CS0618，避免新增 MailKit 相依破壞 lock 檔）。
/// 單次送達判定（重試在 <see cref="NotificationService"/> 層執行）。快照附件＋多筆合併 M24：
/// 單封郵件可含多筆事件（`int` 多載），並針對存在的快照檔加入附件（`.png`→image/png、
/// `.jpg/.jpeg`→image/jpeg）。
/// </summary>
public sealed class SmtpNotifier
{
    public Task<bool> SendAsync(NotificationSettings cfg, AlarmEventRecord record)
        => SendAsync(cfg, new[] { record });

    public async Task<bool> SendAsync(NotificationSettings cfg, IReadOnlyList<AlarmEventRecord> records)
    {
        if (!cfg.SmtpEnabled ||
            string.IsNullOrWhiteSpace(cfg.SmtpHost) ||
            string.IsNullOrWhiteSpace(cfg.SmtpFrom) ||
            records.Count == 0)
        {
            return false;
        }

        // §43：事件規則可覆寫收件者（AlarmEventRecord.NotifyTo）；沒有覆寫就沿用全域 notify.smtp.to。
        var recipients = ResolveRecipients(cfg, records);
        if (recipients.Count == 0)
        {
            return false;
        }

        try
        {
            using var client = new SmtpClient(cfg.SmtpHost, cfg.SmtpPort)
            {
                EnableSsl = cfg.SmtpPort == 465,
                Timeout = 10_000,
            };

            if (!string.IsNullOrWhiteSpace(cfg.SmtpUser))
            {
                client.Credentials = new NetworkCredential(cfg.SmtpUser, cfg.SmtpPassword ?? string.Empty);
            }

            var subject = records.Count == 1
                ? $"HeliVMS 事件（頻道 {records[0].ChannelId}）：{records[0].EventType}"
                : $"HeliVMS 事件（{records.Count} 則）";

            var body = new System.Text.StringBuilder();
            foreach (var record in records)
            {
                body.Append($"事件類型：{record.EventType}\n");
                body.Append($"頻道：{record.ChannelId}\n");
                body.Append($"發生時間：{record.StartUtc:yyyy-MM-dd HH:mm:ss} UTC\n");
                if (record.EndUtc.HasValue)
                {
                    body.Append($"結束時間：{record.EndUtc:yyyy-MM-dd HH:mm:ss} UTC\n");
                }

                if (!string.IsNullOrWhiteSpace(record.Detail))
                {
                    body.Append($"明細：{record.Detail}\n");
                }

                if (!string.IsNullOrWhiteSpace(record.SnapshotPath))
                {
                    body.Append($"快照：{record.SnapshotPath}\n");
                }

                body.Append('\n');
            }

            using var msg = new MailMessage(
                cfg.SmtpFrom,
                string.Join(",", recipients),
                subject,
                body.ToString());

            foreach (var record in records)
            {
                if (string.IsNullOrWhiteSpace(record.SnapshotPath) || !File.Exists(record.SnapshotPath))
                {
                    continue;
                }

                var ext = Path.GetExtension(record.SnapshotPath).ToLowerInvariant();
                var mime = ext switch
                {
                    ".png" => "image/png",
                    ".jpg" => "image/jpeg",
                    ".jpeg" => "image/jpeg",
                    _ => System.Net.Mime.MediaTypeNames.Application.Octet,
                };
                msg.Attachments.Add(new Attachment(record.SnapshotPath, mime));
            }

            await client.SendMailAsync(msg);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// 寄送既有報表檔（§14.1 #9）：主旨與內文由呼叫端決定，附件為完整檔案路徑（例如 CSV）。
    /// 沿用事件通知的 SMTP 組態（<c>notify.smtp.*</c>），因此報表寄送與警報共用同一組帳密與收件者，
    /// 不需要第二套設定。任何未設定（未啟用／無主機／無寄件者／無收件者／無主旨）一律回 false，
    /// 由呼叫端顯示訊息，不丟例外（寄信失敗不該讓 UI 崩潰）。
    /// </summary>
    public async Task<bool> SendReportAsync(NotificationSettings cfg, string subject, string body, string? attachmentPath)
    {
        if (!cfg.SmtpEnabled ||
            string.IsNullOrWhiteSpace(cfg.SmtpHost) ||
            string.IsNullOrWhiteSpace(cfg.SmtpFrom) ||
            cfg.SmtpTo.Count == 0 ||
            string.IsNullOrWhiteSpace(subject))
        {
            return false;
        }

        try
        {
            using var client = new SmtpClient(cfg.SmtpHost, cfg.SmtpPort)
            {
                EnableSsl = cfg.SmtpPort == 465,
                Timeout = 10_000,
            };

            if (!string.IsNullOrWhiteSpace(cfg.SmtpUser))
            {
                client.Credentials = new NetworkCredential(cfg.SmtpUser, cfg.SmtpPassword ?? string.Empty);
            }

            using var msg = new MailMessage(cfg.SmtpFrom, string.Join(",", cfg.SmtpTo), subject, body);
            if (!string.IsNullOrWhiteSpace(attachmentPath) && File.Exists(attachmentPath))
            {
                msg.Attachments.Add(new Attachment(attachmentPath));
            }

            await client.SendMailAsync(msg);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// 收件者（§43）：有任何一筆事件帶 <see cref="AlarmEventRecord.NotifyTo"/>（事件規則覆寫）
    /// 就只寄那些；都沒帶就沿用全域 <c>cfg.SmtpTo</c>。覆寫是逗號（或分號）分隔的 email，
    /// 空白略過、重複去除（不分大小寫）。
    /// </summary>
    internal static IReadOnlyList<string> ResolveRecipients(
        NotificationSettings cfg,
        IReadOnlyList<AlarmEventRecord> records)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(records);

        var overrides = records
            .Select(r => r.NotifyTo)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .SelectMany(t => t!.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return overrides.Count > 0 ? overrides : cfg.SmtpTo;
    }
}