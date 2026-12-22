#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Amazon;
using Amazon.Runtime;
using Amazon.Runtime.Internal;
using Amazon.SimpleEmail;
using Amazon.SimpleEmail.Model;
using MimeKit;
using WB.Core.BoundedContexts.Headquarters.Invitations;
using WB.Core.BoundedContexts.Headquarters.ValueObjects;
using WB.Core.BoundedContexts.Headquarters.Views;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.Infrastructure.PlainStorage;

namespace WB.Core.BoundedContexts.Headquarters.EmailProviders
{
    public class AmazonEmailService : IEmailService
    {
        private const int MaxThrottlingRetries = 3;
        private readonly IPlainKeyValueStorage<EmailProviderSettings> emailProviderSettingsStorage;

        public AmazonEmailService(IPlainKeyValueStorage<EmailProviderSettings> emailProviderSettingsStorage)
        {
            this.emailProviderSettingsStorage = emailProviderSettingsStorage;
        }
        
        public async Task<string> SendEmailAsync(string to, string subject, string htmlBody, string textBody, List<EmailAttachment>? attachments)
        {
            var sendStarted = false;
            try
            {
                var settings = emailProviderSettingsStorage.GetById(AppSetting.EmailProviderSettings);
                if (settings == null)
                    throw new Exception("Email provider was not set up properly");

                var credentials = new BasicAWSCredentials(settings.AwsAccessKeyId, settings.AwsSecretAccessKey);
                var regionEndpoint = RegionEndpoint.GetBySystemName(settings.AwsRegion);
                using var client = new AmazonSimpleEmailServiceClient(credentials, new AmazonSimpleEmailServiceConfig()
                {
                    RegionEndpoint = regionEndpoint,
                    RetryMode = RequestRetryMode.Adaptive,
                    ThrottleRetries = true,
                    // SDK retries could hide an earlier attempt with unknown outcome behind a later rejection.
                    MaxErrorRetry = 0,
                });

                var message = new MimeMessage();
                message.From.Add(new MailboxAddress(settings.SenderName ?? string.Empty, settings.SenderAddress));
                message.To.Add(new MailboxAddress(string.Empty, to));
                message.Subject = subject;

                var body = new BodyBuilder()
                {
                    HtmlBody = htmlBody,
                    TextBody = textBody,
                };
                if (attachments != null)
                {
                    foreach (var attachment in attachments)
                    {
                        var bytes = attachment.Content;
                        var attachmentEntity = body.Attachments.Add(attachment.Filename, bytes,
                            ContentType.Parse(attachment.ContentType));
                        attachmentEntity.ContentDisposition = attachment.Disposition == EmailAttachmentDisposition.Inline
                            ? new ContentDisposition(ContentDisposition.Inline)
                            : new ContentDisposition(ContentDisposition.Attachment);
                        attachmentEntity.ContentId = attachment.ContentId ?? Guid.NewGuid().ToString();
                    }
                }

                message.Body = body.ToMessageBody();

                await using var messageStream = new MemoryStream();
                await message.WriteToAsync(messageStream);

                var sendRequest = new SendRawEmailRequest
                {
                    RawMessage = new RawMessage(messageStream),
                };

                sendStarted = true;
                var response = await RetryThrottledAsync(() => client.SendRawEmailAsync(sendRequest))
                    .ConfigureAwait(false);
                return response.MessageId;
            }
            catch (AggregateException ae)
            {
                var providerException = ae.Flatten().InnerExceptions.OfType<AmazonServiceException>().FirstOrDefault();
                var statusCode = !sendStarted
                    ? HttpStatusCode.BadGateway
                    : providerException != null && (int)providerException.StatusCode >= 400 &&
                                 (int)providerException.StatusCode < 500
                    ? providerException.StatusCode
                    : HttpStatusCode.Accepted;
                throw new EmailServiceException(to, statusCode, sendStarted &&
                    statusCode == HttpStatusCode.Accepted, ae,
                    ae.UnwrapAllInnerExceptions().Select(x => x.Message).ToArray());
            }
            catch (AmazonServiceException ex)
            {
                var statusCode = !sendStarted
                    ? HttpStatusCode.BadGateway
                    : (int)ex.StatusCode >= 400 && (int)ex.StatusCode < 500
                    ? ex.StatusCode
                    : HttpStatusCode.Accepted;
                throw new EmailServiceException(to, statusCode, sendStarted &&
                    statusCode == HttpStatusCode.Accepted, ex, ex.Message);
            }
            catch (Exception ex)
            {
                var statusCode = sendStarted ? HttpStatusCode.Accepted : HttpStatusCode.BadGateway;
                throw new EmailServiceException(to, statusCode, sendStarted, ex, ex.Message);
            }
        }

        /// <summary>
        /// Retries only explicit throttling rejections: SES did not accept the message, so resending is safe.
        /// </summary>
        public static async Task<T> RetryThrottledAsync<T>(Func<Task<T>> send, Func<TimeSpan, Task>? delay = null)
        {
            delay ??= Task.Delay;
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    return await send().ConfigureAwait(false);
                }
                catch (AmazonServiceException exception)
                    when (exception.ErrorCode == "Throttling" && attempt < MaxThrottlingRetries)
                {
                    await delay(TimeSpan.FromSeconds(1 << attempt)).ConfigureAwait(false);
                }
            }
        }

        public bool IsConfigured()
        {
            var settings = emailProviderSettingsStorage.GetById(AppSetting.EmailProviderSettings);
            if (settings == null)
                return false;

            return !string.IsNullOrWhiteSpace(settings.AwsAccessKeyId) &&
                   !string.IsNullOrWhiteSpace(settings.AwsSecretAccessKey);
        }

        public ISenderInformation GetSenderInfo()
        {
            var settings = emailProviderSettingsStorage.GetById(AppSetting.EmailProviderSettings);
            if (settings == null)
                throw new Exception("Email provider was not set up properly");
            return settings;
        }
    }
}