namespace AndreGoepel.AppFoundation.MailService;

/// <summary>
/// Transport security for the SMTP connection. Every mode is explicit and fails closed —
/// there is deliberately no "opportunistic" option that would silently fall back to a
/// plaintext connection when the server does not advertise STARTTLS (APF-5, #372).
/// </summary>
public enum SmtpEncryption
{
    /// <summary>
    /// Connect in the clear, then upgrade with STARTTLS. The connection fails if the server
    /// does not offer STARTTLS, so credentials are never sent unencrypted. The default
    /// (typically port 587).
    /// </summary>
    StartTls,

    /// <summary>Implicit TLS negotiated at connect time (SMTPS, typically port 465).</summary>
    SslOnConnect,

    /// <summary>
    /// No transport encryption. Only for trusted local relays (e.g. MailHog on localhost); a
    /// deliberate opt-in, never a silent fallback.
    /// </summary>
    None,
}
