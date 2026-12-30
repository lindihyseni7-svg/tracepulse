using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace TracePulse.Api.Alerts;

public sealed class Mailer(IConfiguration configuration)
{
    private readonly IConfigurationSection mail = configuration.GetSection("Mail");
    public bool IsReady => mail["Host"] is { Length: > 0 };

    public async Task SendAsync(string to, string subject, string text, CancellationToken cancel)
    {
        var message = new MimeMessage { Subject = subject, Body = new TextPart("plain") { Text = text } };
        message.From.Add(MailboxAddress.Parse(mail["From"] ?? "alerts@localhost"));
        message.To.Add(new MailboxAddress("", to));
        var host = mail["Host"] ?? throw new InvalidOperationException("Mail:Host is not set");
        using var client = new SmtpClient { Timeout = 15_000 };
        await client.ConnectAsync(host, mail.GetValue("Port", 587), SecureSocketOptions.Auto, cancel);
        if (mail["User"] is { Length: > 0 } user) await client.AuthenticateAsync(user, mail["Password"] ?? "", cancel);
        await client.SendAsync(new SendRequest(message), cancel);
        await client.DisconnectAsync(true, cancel);
    }
}
