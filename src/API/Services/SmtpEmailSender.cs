using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace API.Services;

public class SmtpEmailSender : IEmailSender
{
    private readonly EmailSettings _settings;

    public SmtpEmailSender(IOptions<EmailSettings> options)
    {
        _settings = options.Value;
    }

    public async Task SendEmailAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_settings.Host) ||
            string.IsNullOrWhiteSpace(_settings.FromAddress))
            throw new InvalidOperationException("SMTP is not configured");

        var message = new MimeMessage();

        message.From.Add(new MailboxAddress(_settings.FromName ?? string.Empty, _settings.FromAddress));
        message.To.Add(MailboxAddress.Parse(to));

        message.Subject = subject ?? string.Empty;

        var builder = new BodyBuilder
        {
            HtmlBody = body,
            TextBody = body
        };
        message.Body = builder.ToMessageBody();

        using var client = new SmtpClient();

        client.Timeout = 20_000;

        await client.ConnectAsync(_settings.Host, _settings.Port, _settings.Security, ct);

        if (!string.IsNullOrWhiteSpace(_settings.Username))
        {
            await client.AuthenticateAsync(_settings.Username, _settings.Password ?? string.Empty, ct);
        }

        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
    }

}