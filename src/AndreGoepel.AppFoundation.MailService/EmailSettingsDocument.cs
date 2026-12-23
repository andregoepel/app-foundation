using AndreGoepel.Marten.Configuration;

namespace AndreGoepel.AppFoundation.MailService;

/// <summary>
/// Marten document holding the single email settings record — a <see cref="SettingsDocument"/>
/// subclass, so it shares a table with any other admin-configured settings record a consuming app
/// registers the same way (see <c>AndreGoepel.AppFoundation.Hosting</c>'s <c>AddAppFoundation</c>).
/// The SMTP password is stored DataProtection-protected (<see cref="ProtectedPassword"/>), never
/// in plain text.
/// </summary>
public sealed class EmailSettingsDocument
    : SettingsDocument,
        ISettingsDocument<EmailSettingsDocument>
{
    public static string DocumentId => "email-settings";

    public required string SenderName { get; init; }

    public required string SenderEmail { get; init; }

    public required string Server { get; init; }

    public int Port { get; init; } = 587;

    /// <summary>
    /// Transport security. Nullable so a record written before <see cref="SmtpEncryption"/>
    /// existed (which carried only <see cref="UseSsl"/>) is migrated on load rather than
    /// defaulting silently (APF-5, #372).
    /// </summary>
    public SmtpEncryption? Encryption { get; init; }

    /// <summary>
    /// Legacy flag retained only to migrate pre-<see cref="Encryption"/> records on load:
    /// <c>true</c> → <see cref="SmtpEncryption.SslOnConnect"/>, <c>false</c> →
    /// <see cref="SmtpEncryption.StartTls"/>. New saves keep it coherent with
    /// <see cref="Encryption"/>.
    /// </summary>
    public bool UseSsl { get; init; }

    public required string Username { get; init; }

    public required string ProtectedPassword { get; init; }

    public bool Html { get; init; } = true;

    /// <summary>
    /// The effective encryption, migrating a legacy record that predates
    /// <see cref="Encryption"/> (<c>null</c>) from its <see cref="UseSsl"/> flag.
    /// </summary>
    internal SmtpEncryption ResolveEncryption() =>
        Encryption ?? (UseSsl ? SmtpEncryption.SslOnConnect : SmtpEncryption.StartTls);
}
