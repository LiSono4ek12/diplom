using System.Net;
using System.Net.Mail;

namespace diplom.Services;

public class EmailService : IEmailService
{
    private readonly IConfiguration _configuration;

    public EmailService(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public async Task SendEmailAsync(string toEmail, string subject, string htmlBody)
    {
        var smtpSettings = _configuration.GetSection("SmtpSettings");
        var host = smtpSettings["Host"]!;
        var port = int.Parse(smtpSettings["Port"] ?? "587");
        var username = smtpSettings["Username"]!;
        var password = smtpSettings["Password"]!;
        var senderEmail = smtpSettings["SenderEmail"]!;
        var senderName = smtpSettings["SenderName"] ?? "Book Store API";

        using var client = new SmtpClient(host, port)
        {
            Credentials = new NetworkCredential(username, password),
            EnableSsl = true
        };

        using var message = new MailMessage
        {
            From = new MailAddress(senderEmail, senderName),
            Subject = subject,
            Body = htmlBody,
            IsBodyHtml = true
        };

        message.To.Add(toEmail);

        await client.SendMailAsync(message);
    }
}