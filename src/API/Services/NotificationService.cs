using API.Data;
using HVO.Domain;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Net;
using System.Resources;
using HVO.Protocol;
using Microsoft.Extensions.Configuration;
using OpenSearch.Client;

namespace API.Services;

public class NotificationService
{
    private readonly ApplicationDbContext _dbContext;
    private readonly IEmailSender _emailSender;
    private readonly IConfiguration _configuration;
    private readonly IOpenSearchClient _osClient;

    public NotificationService(ApplicationDbContext dbContext, IEmailSender emailSender, IConfiguration configuration, IOpenSearchClient osClient)
    {
        _dbContext = dbContext;
        _emailSender = emailSender;
        _configuration = configuration;
        _osClient = osClient;
    }

    public async Task NotifyUsersWithTooManyDraftsAsync(int threshold = 3, CancellationToken ct = default)
    {
        var settings = await _dbContext.UserNotificationSettings
            .Where(s => s.SentEmailIfProtocolIsTooLongInStateDraft && !string.IsNullOrWhiteSpace(s.Email))
            .ToListAsync(ct);

        if (settings.Count == 0) return;

        foreach (var s in settings)
        {
            if (!Guid.TryParse(s.UserId.ToString(), out var userId))
            {
            }

            var userIdString = s.UserId.ToString();

            var search = await _osClient.SearchAsync<ProtocolOwner>(q => q
                .Index("protocols")
                .Size(0)
                .Query(dq => dq
                    .Bool(b => b
                        .Must(mu => mu.Term(t => t.Field(p => p.userID).Value(userIdString)),
                              mu => mu.Term(t => t.Field(p => p.ProtocolModel.markAsDraft).Value(true))))), ct);

            if (!search.IsValid)
            {
                continue;
            }

            long total = 0;
            try
            {
                total = search.Total;
            }
            catch
            {
                total = search.Documents.Count;
            }

            if (total >= threshold)
            {
                var to = s.Email;
                var culture = CultureInfo.InvariantCulture;
                if (!string.IsNullOrWhiteSpace(s.Language))
                {
                    try { culture = new CultureInfo(s.Language); } catch { culture = CultureInfo.InvariantCulture; }
                }

                var rm = new ResourceManager("HVO.Protocol.Protocol", typeof(ProtocolExport).Assembly);
                var subjectTemplate = rm.GetString("ProtocolDraftsThreshold_Subject", culture) ?? "You have drafts pending";
                var bodyTemplate = rm.GetString("ProtocolDraftsThreshold_HtmlBody", culture) ?? "Hello {0}, you have {1} drafts pending.";

                var user = await _dbContext.UserEntities.FirstOrDefaultAsync(u => u.Id == s.UserId, ct);
                var displayName = user is not null
                    ? (!string.IsNullOrWhiteSpace(user.FirstName) || !string.IsNullOrWhiteSpace(user.LastName)
                        ? $"{user.FirstName} {user.LastName}".Trim()
                        : user.Name ?? user.Email ?? string.Empty)
                    : string.Empty;

                var appButtonText = rm.GetString("Protocol_OpenButton", culture) ?? "HvO-Connect öffnen";
                var webButtonText = rm.GetString("Protocol_OpenWebButton", culture) ?? "Webapp öffnen";
                
                var deeplink = "hvo-connect-app://config";

                var apiUrl = _configuration?["CUSTOMER_WEBAPP_URL"]?.Trim();

                var subject = string.Format(culture, subjectTemplate, total);
                var body = FillHtml(culture, bodyTemplate, displayName, total, deeplink, appButtonText, apiUrl, webButtonText);

                await _emailSender.SendEmailAsync(to!, subject, body, ct);
            }
        }
    }

    public async Task NotifyProtocolStateChangeAsync(ProtocolOwner owner, ProtocolState newState, CancellationToken ct = default)
    {
        if (owner is null) return;
        if (!Guid.TryParse(owner.userID, out var userId)) return;

        var settings = await _dbContext.UserNotificationSettings.FirstOrDefaultAsync(s => s.UserId == userId, ct);
        var user = await _dbContext.UserEntities.FirstOrDefaultAsync(u => u.Id == userId, ct);

        var to = settings?.Email ?? user?.Email;
        var lang = settings?.Language;
        if (string.IsNullOrWhiteSpace(to)) return;

        var culture = CultureInfo.InvariantCulture;
        if (!string.IsNullOrWhiteSpace(lang))
        {
            try
            {
                culture = new CultureInfo(lang);
            }
            catch
            {
                culture = CultureInfo.InvariantCulture;
            }
        }

        string subjectKey;
        string bodyHtmlKey;

        switch (newState)
        {
            case ProtocolState.Approved:
                if (!(settings?.SentEmailIfProtocolWasAccepted ?? false)) return;
                subjectKey = "ProtocolApproved_Subject";
                bodyHtmlKey = "ProtocolApproved_HtmlBody";
                break;
            case ProtocolState.NotApproved:
                if (!(settings?.SentEmailIfProtocolWasDeclined ?? false)) return;
                subjectKey = "ProtocolDeclined_Subject";
                bodyHtmlKey = "ProtocolDeclined_HtmlBody";
                break;
            default:
                return;
        }

        var rm = new ResourceManager("HVO.Protocol.Protocol", typeof(ProtocolExport).Assembly);
        string subjectTemplate = rm.GetString(subjectKey, culture) ?? (newState == ProtocolState.Approved ? "Your protocol was approved" : "Your protocol was declined");

        var displayName = user is not null
            ? (!string.IsNullOrWhiteSpace(user.FirstName) || !string.IsNullOrWhiteSpace(user.LastName)
                ? $"{user.FirstName} {user.LastName}".Trim()
                : user.Name ?? user.Email ?? string.Empty)
            : string.Empty;

        var subject = string.Format(culture, subjectTemplate, owner.ProtocolModel?.templateName);

        var htmlTemplate = (!string.IsNullOrWhiteSpace(bodyHtmlKey)) ? rm.GetString(bodyHtmlKey, culture) : null;
        var appButtonText = rm.GetString("Protocol_OpenButton", culture) ?? "HvO-Connect öffnen";
        var webButtonText = rm.GetString("Protocol_OpenWebButton", culture) ?? "Webapp öffnen";

        var deeplink = "hvo-connect-app://config";

        var apiUrl = _configuration?["CUSTOMER_WEBAPP_URL"]?.Trim();

        // {0}=name, {1}=title, {2}=appDeepLink, {3}=appButtonText, {4}=webUrl, {5}=webButtonText
        if (string.IsNullOrWhiteSpace(htmlTemplate))
        {
            htmlTemplate = "Hello {0},\nYour protocol: {1} has a status update.";
        }

        string body = FillHtml(culture, htmlTemplate, displayName, owner.ProtocolModel?.templateName, deeplink, appButtonText, apiUrl, webButtonText);

        await _emailSender.SendEmailAsync(to, subject, body, ct);
    }

    public async Task SendTestEmailAsync(API.Data.UserEntity user, UserNotificationSetting? settings, CancellationToken ct = default)
    {
        var to = settings?.Email ?? user.Email;
        if (string.IsNullOrWhiteSpace(to))
            throw new InvalidOperationException("no_email_configured");

        var culture = CultureInfo.InvariantCulture;
        if (!string.IsNullOrWhiteSpace(settings?.Language))
        {
            try { culture = new CultureInfo(settings.Language); } catch { culture = CultureInfo.InvariantCulture; }
        }

        var displayName = !string.IsNullOrWhiteSpace(user.FirstName) || !string.IsNullOrWhiteSpace(user.LastName)
            ? $"{user.FirstName} {user.LastName}".Trim()
            : user.Name ?? user.Email ?? to;

        var rm = new ResourceManager("HVO.Protocol.Protocol", typeof(ProtocolExport).Assembly);
        var subject = rm.GetString("TestEmail_Subject", culture) ?? "HvO-Connect: Test Notification";
        var bodyTemplate = rm.GetString("TestEmail_HtmlBody", culture) ?? "<p>Hello {0},</p><p>This is a test notification from HvO-Connect.</p>";
        var body = FillHtml(culture, bodyTemplate, displayName);

        await _emailSender.SendEmailAsync(to, subject, body, ct);
    }

    // Sends the password of the ZIP to the owner. It is never logged or stored.
    public async Task NotifyExportReadyAsync(
        API.Data.UserEntity owner,
        string objectName,
        string aesKeyHex,
        string scope,
        CancellationToken ct = default)
    {
        if (owner is null) return;

        var settings = await _dbContext.UserNotificationSettings
            .FirstOrDefaultAsync(s => s.UserId == owner.Id, ct);

        var to = owner.Email;
        if (string.IsNullOrWhiteSpace(to))
            to = settings?.Email;

        if (string.IsNullOrWhiteSpace(to)) return;

        var culture = CultureInfo.InvariantCulture;
        if (!string.IsNullOrWhiteSpace(settings?.Language))
        {
            try { culture = new CultureInfo(settings.Language); }
            catch { culture = CultureInfo.InvariantCulture; }
        }

        var displayName = !string.IsNullOrWhiteSpace(owner.FirstName) || !string.IsNullOrWhiteSpace(owner.LastName)
            ? $"{owner.FirstName} {owner.LastName}".Trim()
            : owner.Name ?? to;

        var deeplink = "hvo-connect-app://config";
        var webUrl = _configuration?["CUSTOMER_WEBAPP_URL"]?.Trim();

        var rm = new ResourceManager("HVO.Protocol.Protocol", typeof(ProtocolExport).Assembly);
        var subject = rm.GetString("SystemExport_Subject", culture) ?? "HvO-Connect: Systemexport bereit";
        var bodyTemplate = rm.GetString("SystemExport_HtmlBody", culture) ?? "{0}: {1}";
        var appButtonText = rm.GetString("Protocol_OpenButton", culture) ?? "HvO-Connect öffnen";
        var webButtonText = rm.GetString("Protocol_OpenWebButton", culture) ?? "Webapp öffnen";

        // {0}=name, {1}=objectName, {2}=scope, {3}=password, {4}=appDeepLink, {5}=appButtonText, {6}=webUrl,
        // {7}=webButtonText
        var body = FillHtml(culture, bodyTemplate,
            displayName, objectName, scope, aesKeyHex,
            deeplink, appButtonText, webUrl, webButtonText);

        await _emailSender.SendEmailAsync(to, subject, body, ct);
    }

    // Fills the HTML template. The values are escaped, because names can contain HTML.
    private static string FillHtml(CultureInfo culture, string template, params object?[] values)
    {
        var escaped = values.Select(v => v is string text ? WebUtility.HtmlEncode(text) : v).ToArray();
        return string.Format(culture, template, escaped);
    }
}
