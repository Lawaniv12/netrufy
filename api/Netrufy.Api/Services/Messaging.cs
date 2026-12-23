using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace Netrufy.Api.Services;

public class AppSettings
{
    /// <summary>Public URL of the Angular app, used in invitation, guarantor and email links.</summary>
    public string BaseUrl { get; set; } = "http://localhost:4200";
    /// <summary>Public URL of this API, used for photo links. Leave empty to use the request's own host.</summary>
    public string? ApiBaseUrl { get; set; }
    public bool RequireConfirmedEmail { get; set; } = true;
}

public class EmailSettings
{
    public string? From { get; set; }
    public string? ResendApiKey { get; set; }
    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public string? SmtpUser { get; set; }
    public string? SmtpPassword { get; set; }
    public bool SmtpEnableSsl { get; set; } = true;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(From)
        && (!string.IsNullOrWhiteSpace(ResendApiKey) || !string.IsNullOrWhiteSpace(SmtpHost));
}

public class SmsSettings
{
    public string? TermiiApiKey { get; set; }
    public string? TermiiSenderId { get; set; }
    /// <summary>Termii route. "dnd" (transactional) reaches numbers on Do-Not-Disturb; "generic" is promotional and does not.</summary>
    public string TermiiChannel { get; set; } = "dnd";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(TermiiApiKey) && !string.IsNullOrWhiteSpace(TermiiSenderId);
}

public interface IEmailSender
{
    /// <summary>Returns false when the email could not be sent. Never throws.</summary>
    Task<bool> SendAsync(string to, string subject, string text);
}

/// <summary>Sends through Resend when an API key is set, otherwise SMTP. With neither, it logs the email (handy in development).</summary>
public class EmailSender(HttpClient http, IOptions<EmailSettings> options, ILogger<EmailSender> logger) : IEmailSender
{
    private readonly EmailSettings settings = options.Value;

    public async Task<bool> SendAsync(string to, string subject, string text)
    {
        if (!settings.IsConfigured)
        {
            logger.LogWarning("Email is not configured. Would have sent to {To}: {Subject}\n{Text}", to, subject, text);
            return false;
        }
        try
        {
            if (!string.IsNullOrWhiteSpace(settings.ResendApiKey))
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails")
                {
                    Content = JsonContent.Create(new { from = settings.From, to = new[] { to }, subject, text }),
                };
                request.Headers.Authorization = new("Bearer", settings.ResendApiKey);
                var response = await http.SendAsync(request);
                if (!response.IsSuccessStatusCode) logger.LogError("Resend returned {Status}", response.StatusCode);
                return response.IsSuccessStatusCode;
            }

            using var smtp = new SmtpClient(settings.SmtpHost, settings.SmtpPort) { EnableSsl = settings.SmtpEnableSsl };
            if (!string.IsNullOrWhiteSpace(settings.SmtpUser))
                smtp.Credentials = new NetworkCredential(settings.SmtpUser, settings.SmtpPassword);
            await smtp.SendMailAsync(new MailMessage(settings.From!, to, subject, text));
            return true;
        }
        catch (Exception error)
        {
            logger.LogError(error, "Could not send email");
            return false;
        }
    }
}

public interface ISmsSender
{
    bool IsConfigured { get; }
    /// <summary>Throws when the provider rejects the message.</summary>
    Task SendAsync(string to, string message);
}

/// <summary>Termii SMS, on the transactional "dnd" route unless Sms:TermiiChannel says otherwise.</summary>
public class TermiiSmsSender(HttpClient http, IOptions<SmsSettings> options, ILogger<TermiiSmsSender> logger) : ISmsSender
{
    private readonly SmsSettings settings = options.Value;
    public bool IsConfigured => settings.IsConfigured;

    public async Task SendAsync(string to, string message)
    {
        if (!settings.IsConfigured)
        {
            logger.LogWarning("SMS is not configured. Would have sent to {To}: {Message}", to, message);
            throw new InvalidOperationException("SMS is not configured.");
        }
        var response = await http.PostAsJsonAsync("https://api.ng.termii.com/api/sms/send", new
        {
            api_key = settings.TermiiApiKey, to, from = settings.TermiiSenderId, sms = message, type = "plain", channel = string.IsNullOrWhiteSpace(settings.TermiiChannel) ? "dnd" : settings.TermiiChannel,
        });
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"SMS provider error {(int)response.StatusCode}");
    }
}
