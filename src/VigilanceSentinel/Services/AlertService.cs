using System.Net;
using System.Net.Mail;
using VigilanceSentinel.Models;

namespace VigilanceSentinel.Services;

public sealed class AlertService
{
    private readonly LogService _log;

    public AlertService(LogService log)
    {
        _log = log;
    }

    public void EvaluateAndAlert(
        SiteConfig config,
        SiteState state,
        List<CheckResult> results)
    {
        var now = DateTime.UtcNow;

        foreach (var result in results)
        {
            if (!state.CheckStates.TryGetValue(result.CheckType, out var checkState))
            {
                checkState = new CheckState();
                state.CheckStates[result.CheckType] = checkState;
            }

            if (result.Success)
            {
                HandleSuccess(config, state, checkState, result, now);
            }
            else
            {
                HandleFailure(config, state, checkState, result, now);
            }
        }
    }

    private void HandleSuccess(
        SiteConfig config,
        SiteState state,
        CheckState checkState,
        CheckResult result,
        DateTime now)
    {
        checkState.LastSuccessUtc = now;

        if (checkState.InIncident)
        {
            checkState.InIncident = false;
            checkState.ConsecutiveFailures = 0;

            var subject = $"[Vigilance Sentinel] RECOVERED: {config.SiteName} - {result.CheckType}";
            var body = $"The {result.CheckType} check for {config.SiteName} has recovered.\n\n"
                + $"Time: {now:yyyy-MM-dd HH:mm:ss} UTC\n"
                + $"Message: {result.Message}\n"
                + $"Previous failure: {checkState.LastMessage}";

            SendAlert(config, subject, body);
            _log.Log(config.SiteName, "INFO", $"Recovery alert sent for {result.CheckType}");
        }
        else
        {
            checkState.ConsecutiveFailures = 0;
        }

        checkState.LastMessage = result.Message;
    }

    private void HandleFailure(
        SiteConfig config,
        SiteState state,
        CheckState checkState,
        CheckResult result,
        DateTime now)
    {
        checkState.ConsecutiveFailures++;
        checkState.LastFailureUtc = now;
        checkState.LastMessage = result.Message;

        if (checkState.ConsecutiveFailures < config.Alerts.ConsecutiveFailuresBeforeAlert)
        {
            return;
        }

        if (checkState.InIncident
            && checkState.LastAlertUtc.HasValue
            && (now - checkState.LastAlertUtc.Value).TotalMinutes < config.Alerts.CooldownMinutes)
        {
            return;
        }

        checkState.InIncident = true;
        checkState.LastAlertUtc = now;

        var subject = $"[Vigilance Sentinel] ALERT: {config.SiteName} - {result.CheckType}";
        var body = $"The {result.CheckType} check for {config.SiteName} has failed.\n\n"
            + $"Time: {now:yyyy-MM-dd HH:mm:ss} UTC\n"
            + $"Consecutive failures: {checkState.ConsecutiveFailures}\n"
            + $"Message: {result.Message}";

        SendAlert(config, subject, body);
        _log.Log(config.SiteName, "ALERT", $"Failure alert sent for {result.CheckType}: {result.Message}");
    }

    private void SendAlert(SiteConfig config, string subject, string body)
    {
        var smtp = config.Smtp;

        if (string.IsNullOrEmpty(smtp.Host))
        {
            _log.Log(config.SiteName, "WARN", "SMTP not configured; alert not sent");
            return;
        }

        try
        {
#pragma warning disable CS0618 // SmtpClient is obsolete but acceptable under zero-dependency constraint
            using var client = new SmtpClient(smtp.Host, smtp.Port)
            {
                EnableSsl = smtp.UseTls,
                Timeout = 30_000,
                Credentials = string.IsNullOrEmpty(smtp.Username)
                    ? null
                    : new NetworkCredential(smtp.Username, smtp.Password)
            };

            using var message = new MailMessage(smtp.From, smtp.To, subject, body);
            client.Send(message);
#pragma warning restore CS0618
        }
        catch (SmtpException ex)
        {
            _log.Log(config.SiteName, "ERROR", $"Failed to send alert email: {ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            _log.Log(config.SiteName, "ERROR", $"SMTP configuration error: {ex.Message}");
        }
    }
}
