using System;
using System.Threading.Tasks;
using Amazon.Runtime;
using Moq;
using NUnit.Framework;
using WB.Core.BoundedContexts.Headquarters.EmailProviders;
using WB.Core.BoundedContexts.Headquarters.ValueObjects;
using WB.Core.BoundedContexts.Headquarters.Views;
using WB.Core.GenericSubdomains.Portable.Services;
using WB.Core.Infrastructure.Domain;
using WB.Core.Infrastructure.PlainStorage;

namespace WB.Tests.Unit.BoundedContexts.Headquarters.Invitations
{
    [TestFixture]
    public class EmailServiceScopeTests
    {
        [Test]
        public void provider_configuration_should_only_read_database_inside_short_scope()
        {
            var active = false;
            var settings = new EmailProviderSettings
            {
                Provider = EmailProvider.Smtp, SmtpHost = "localhost", SmtpAuthentication = false,
                SenderAddress = "sender@example.com"
            };
            var storage = new Mock<IPlainKeyValueStorage<EmailProviderSettings>>();
            storage.Setup(s => s.GetById(AppSetting.EmailProviderSettings)).Returns(() =>
            {
                Assert.That(active, Is.True);
                return settings;
            });
            var executor = new Mock<IInScopeExecutor<IPlainKeyValueStorage<EmailProviderSettings>>>();
            executor.Setup(e => e.Execute(It.IsAny<Func<IPlainKeyValueStorage<EmailProviderSettings>, EmailProviderSettings>>(), null))
                .Returns((Func<IPlainKeyValueStorage<EmailProviderSettings>, EmailProviderSettings> action, string workspace) =>
                {
                    active = true;
                    try { return action(storage.Object); }
                    finally { active = false; }
                });
            var service = new EmailService(executor.Object, Mock.Of<ISerializer>());

            Assert.That(service.IsConfigured(), Is.True);
            Assert.That(active, Is.False);
            storage.Verify(s => s.GetById(AppSetting.EmailProviderSettings), Times.Once);

            Assert.That(service.GetSenderInfo().SenderAddress, Is.EqualTo("sender@example.com"));
            storage.Verify(s => s.GetById(AppSetting.EmailProviderSettings), Times.Exactly(2));

            // Configuration changes must be seen on the next operation, not cached in the sender.
            settings = new EmailProviderSettings { Provider = EmailProvider.None };
            Assert.That(service.IsConfigured(), Is.False);
            Assert.That(active, Is.False);
            var exception = Assert.Throws<EmailServiceException>(() =>
                service.SendEmailAsync("recipient@example.com", "subject", "html", "text", null));
            Assert.That(exception.DeliveryIsAmbiguous, Is.False);
            Assert.That(active, Is.False);
            storage.Verify(s => s.GetById(AppSetting.EmailProviderSettings), Times.Exactly(4));
        }

        [Test]
        public void when_reading_provider_settings_fails_should_not_report_ambiguous_delivery()
        {
            var executor = new Mock<IInScopeExecutor<IPlainKeyValueStorage<EmailProviderSettings>>>();
            executor.Setup(e => e.Execute(It.IsAny<Func<IPlainKeyValueStorage<EmailProviderSettings>, EmailProviderSettings>>(), null))
                .Throws(new InvalidOperationException());
            var service = new EmailService(executor.Object, Mock.Of<ISerializer>());

            var exception = Assert.Throws<EmailServiceException>(() =>
                service.SendEmailAsync("recipient@example.com", "subject", "html", "text", null));

            Assert.That(exception.DeliveryIsAmbiguous, Is.False);
        }

        [TestCase("Throttling", 4)]
        [TestCase("InternalFailure", 1)]
        public void ses_send_should_retry_only_throttling_rejections(string errorCode, int expectedAttempts)
        {
            var attempts = 0;

            Assert.ThrowsAsync<AmazonServiceException>(() => AmazonEmailService.RetryThrottledAsync<string>(() =>
            {
                attempts++;
                throw new AmazonServiceException("error") { ErrorCode = errorCode };
            }, _ => Task.CompletedTask));

            Assert.That(attempts, Is.EqualTo(expectedAttempts));
        }
    }
}
