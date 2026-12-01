using System.Text.Encodings.Web;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

public sealed class SmtpOptions
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string FromAddress { get; set; } = "";
    public string FromName { get; set; } = "Reco Duero";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Host)
        && Port is > 0 and <= 65535
        && !string.IsNullOrWhiteSpace(Username)
        && !string.IsNullOrWhiteSpace(Password);
}

public interface IEmailSender
{
    bool IsConfigured { get; }
    Task SendPasswordResetAsync(string recipient, string resetUrl, CancellationToken cancellationToken);
}

public sealed class SmtpEmailSender(IOptions<SmtpOptions> options) : IEmailSender
{
    private readonly SmtpOptions settings = options.Value;

    public bool IsConfigured => settings.IsConfigured;

    public async Task SendPasswordResetAsync(string recipient, string resetUrl, CancellationToken cancellationToken)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("Configura las variables SMTP antes de enviar correo.");

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(
            settings.FromName,
            string.IsNullOrWhiteSpace(settings.FromAddress) ? settings.Username : settings.FromAddress));
        message.To.Add(MailboxAddress.Parse(recipient));
        message.Subject = "Restablece tu contraseña de Reco Duero";

        var safeUrl = HtmlEncoder.Default.Encode(resetUrl);
        message.Body = new BodyBuilder
        {
            TextBody = $"Hemos recibido una solicitud para restablecer la contraseña de tu cuenta. Abre este enlace en la próxima hora para elegir una nueva: {resetUrl}\n\nSi no lo has solicitado, puedes ignorar este mensaje.",
            HtmlBody = $"<p>Hemos recibido una solicitud para restablecer la contraseña de tu cuenta.</p><p><a href=\"{safeUrl}\">Elegir una nueva contraseña</a></p><p>El enlace caduca en una hora. Si no lo has solicitado, puedes ignorar este mensaje.</p>"
        }.ToMessageBody();

        using var client = new SmtpClient();
        await client.ConnectAsync(settings.Host, settings.Port, SecureSocketOptions.StartTls, cancellationToken);
        await client.AuthenticateAsync(settings.Username, settings.Password, cancellationToken);
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}
