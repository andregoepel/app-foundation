using AndreGoepel.Core;
using AndreGoepel.Marten.Configuration;
using Microsoft.AspNetCore.DataProtection;
using NSubstitute;

namespace AndreGoepel.AppFoundation.MailService.Tests;

public sealed class MartenEmailSettingsStoreTests
{
    private readonly ISettingsStore store = Substitute.For<ISettingsStore>();
    private readonly EphemeralDataProtectionProvider dataProtection = new();

    private MartenEmailSettingsStore BuildStore() => new(store, dataProtection);

    private static EmailSettingsDocument Document() =>
        new()
        {
            SenderName = "DB Sender",
            SenderEmail = "db@example.com",
            Server = "db.smtp.example.com",
            Port = 2525,
            UseSsl = true,
            Username = "db-user",
            ProtectedPassword = "protected",
            Html = false,
        };

    [Fact]
    public async Task LoadAsync_WithDatabaseRecord_ReturnsItWithoutPassword()
    {
        // Arrange
        store.LoadAsync<EmailSettingsDocument>(Arg.Any<CancellationToken>()).Returns(Document());

        // Act
        var settings = await BuildStore().LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("DB Sender", settings.SenderName);
        Assert.Equal(2525, settings.Port);
        Assert.True(settings.HasPassword);
        Assert.Equal(SmtpEncryption.SslOnConnect, settings.Encryption);
    }

    [Theory]
    [InlineData(true, SmtpEncryption.SslOnConnect)]
    [InlineData(false, SmtpEncryption.StartTls)]
    public async Task LoadAsync_LegacyRecordWithoutEncryption_MigratesFromUseSsl(
        bool useSsl,
        SmtpEncryption expected
    )
    {
        // Arrange — a record written before SmtpEncryption existed carries only UseSsl.
        store
            .LoadAsync<EmailSettingsDocument>(Arg.Any<CancellationToken>())
            .Returns(
                new EmailSettingsDocument
                {
                    SenderName = "S",
                    SenderEmail = "s@example.com",
                    Server = "smtp",
                    Username = "u",
                    ProtectedPassword = "protected",
                    UseSsl = useSsl,
                }
            );

        // Act
        var settings = await BuildStore().LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, settings.Encryption);
    }

    [Fact]
    public async Task LoadAsync_RecordWithEncryption_TakesPrecedenceOverLegacyFlag()
    {
        // Arrange — legacy flag and the new field deliberately disagree.
        store
            .LoadAsync<EmailSettingsDocument>(Arg.Any<CancellationToken>())
            .Returns(
                new EmailSettingsDocument
                {
                    SenderName = "S",
                    SenderEmail = "s@example.com",
                    Server = "smtp",
                    Username = "u",
                    ProtectedPassword = "protected",
                    UseSsl = true,
                    Encryption = SmtpEncryption.None,
                }
            );

        // Act
        var settings = await BuildStore().LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SmtpEncryption.None, settings.Encryption);
    }

    [Fact]
    public async Task LoadAsync_WithoutRecord_ReturnsBlankDefaults()
    {
        // Act
        var settings = await BuildStore().LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("", settings.SenderName);
        Assert.Equal(587, settings.Port);
        Assert.False(settings.HasPassword);
    }

    [Fact]
    public async Task SaveAsync_WithNewPassword_StoresProtectedPassword()
    {
        // Arrange
        var emailStore = BuildStore();
        EmailSettingsDocument? stored = null;
        // Substitute configuration call, not a real invocation — discard is intentional.
        _ = store.SaveAsync(
            Arg.Do<EmailSettingsDocument>(document => stored = document),
            Arg.Any<CancellationToken>()
        );

        // Act
        var result = await emailStore.SaveAsync(
            new EmailSettings
            {
                SenderName = "S",
                SenderEmail = "s@example.com",
                Server = "smtp",
                Username = "u",
            },
            "new-secret",
            TestContext.Current.CancellationToken
        );

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(stored);
        Assert.NotEqual("new-secret", stored.ProtectedPassword);
        Assert.Equal(
            "new-secret",
            dataProtection
                .CreateProtector(MartenEmailSettingsStore.ProtectorPurpose)
                .Unprotect(stored.ProtectedPassword)
        );
        await store
            .Received(1)
            .SaveAsync(Arg.Any<EmailSettingsDocument>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveAsync_PersistsEncryptionAndKeepsLegacyFlagCoherent()
    {
        // Arrange
        var emailStore = BuildStore();
        EmailSettingsDocument? stored = null;
        // Substitute configuration call, not a real invocation — discard is intentional.
        _ = store.SaveAsync(
            Arg.Do<EmailSettingsDocument>(document => stored = document),
            Arg.Any<CancellationToken>()
        );

        // Act
        await emailStore.SaveAsync(
            new EmailSettings
            {
                SenderName = "S",
                SenderEmail = "s@example.com",
                Server = "smtp",
                Username = "u",
                Encryption = SmtpEncryption.SslOnConnect,
            },
            "new-secret",
            TestContext.Current.CancellationToken
        );

        // Assert
        Assert.NotNull(stored);
        Assert.Equal(SmtpEncryption.SslOnConnect, stored.Encryption);
        Assert.True(stored.UseSsl);
    }

    [Fact]
    public async Task SaveAsync_WithoutPassword_KeepsExistingProtectedPassword()
    {
        // Arrange
        var existing = Document();
        store.LoadAsync<EmailSettingsDocument>(Arg.Any<CancellationToken>()).Returns(existing);
        EmailSettingsDocument? stored = null;
        // Substitute configuration call, not a real invocation — discard is intentional.
        _ = store.SaveAsync(
            Arg.Do<EmailSettingsDocument>(document => stored = document),
            Arg.Any<CancellationToken>()
        );

        // Act
        var result = await BuildStore()
            .SaveAsync(
                new EmailSettings
                {
                    SenderName = "S",
                    SenderEmail = "s@example.com",
                    Server = "smtp",
                    Username = "u",
                },
                newPassword: null,
                TestContext.Current.CancellationToken
            );

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(stored);
        Assert.Equal("protected", stored.ProtectedPassword);
    }

    [Fact]
    public async Task SaveAsync_FirstSaveWithoutAnyPassword_ReturnsFailure()
    {
        // Act
        var result = await BuildStore()
            .SaveAsync(
                new EmailSettings
                {
                    SenderName = "S",
                    SenderEmail = "s@example.com",
                    Server = "smtp",
                    Username = "u",
                },
                newPassword: null,
                TestContext.Current.CancellationToken
            );

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal("An SMTP password is required for the first save.", result.Error);
    }
}
