using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Quartz;
using WB.Core.BoundedContexts.Headquarters.QuartzIntegration;
using WB.Core.BoundedContexts.Headquarters.WebInterview;
using WB.Core.GenericSubdomains.Portable.ServiceLocation;
using WB.Core.Infrastructure.PlainStorage;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Core.BoundedContexts.Headquarters.Views;
using WB.Core.Infrastructure.Domain;
using WB.Infrastructure.Native.Storage.Postgre;

namespace WB.Core.BoundedContexts.Headquarters.Invitations
{
    public class SendRemindersNowRequest : IScheduledTaskDataWithTriggerKey
    {
        public Guid RequestId { get; set; }
        public QuestionnaireIdentity QuestionnaireIdentity { get; set; }
        public string QuestionnaireTitle { get; set; }
        public EmailTextTemplateType Type { get; set; }

        public string StorageKey => GetStorageKey(QuestionnaireIdentity, Type);

        public string StatusStorageKey => GetStatusStorageKey(RequestId);

        public static string GetStorageKey(QuestionnaireIdentity questionnaireIdentity, EmailTextTemplateType type) =>
            $"SendRemindersNow-{questionnaireIdentity}-{type}";

        public static string GetStatusStorageKey(Guid requestId) => $"SendRemindersNow-{requestId}";

        public TriggerKey GetTriggerKey(string workspaceName)
        {
            var jobKey = ScheduledTask<SendRemindersNowJob, SendRemindersNowRequest>.Key;
            return new TriggerKey(RequestId.ToString("N"),
                $"{jobKey.Group}.{jobKey.Name}.{workspaceName}");
        }
    }

    public class SendRemindersNowStatus : AppSetting
    {
        private string errorCode;

        public Guid RequestId { get; set; }
        public QuestionnaireIdentity QuestionnaireIdentity { get; set; }
        public EmailTextTemplateType Type { get; set; }
        public SendRemindersNowState State { get; set; }
        public string Error { get; set; }
        public string ErrorCode
        {
            get => errorCode ?? (Error switch
            {
                "Another reminder email batch is currently being sent." => ReminderSendErrorCodes.DeliveryInProgress,
                "The reminder emails could not be scheduled." => ReminderSendErrorCodes.SchedulingFailed,
                "Delivery of some reminder emails could not be confirmed; they were not retried." => ReminderSendErrorCodes.DeliveryUnconfirmed,
                "The reminder emails could not be sent." or "Some reminder emails could not be sent." => ReminderSendErrorCodes.DeliveryFailed,
                _ => null
            });
            set => errorCode = value;
        }
        public int SentCount { get; set; }
        public int FailedCount { get; set; }
        public int UnconfirmedCount { get; set; }
        public string QuestionnaireTitle { get; set; }
        public DateTime? StartedAtUtc { get; set; }
    }

    public static class ReminderSendErrorCodes
    {
        public const string DeliveryFailed = "DeliveryFailed";
        public const string DeliveryUnconfirmed = "DeliveryUnconfirmed";
        public const string DeliveryInProgress = "DeliveryInProgress";
        public const string SchedulingFailed = "SchedulingFailed";
    }

    public class SendRemindersNowRequestIdAlias : AppSetting
    {
        public Guid RequestId { get; set; }
        public QuestionnaireIdentity QuestionnaireIdentity { get; set; }
        public EmailTextTemplateType Type { get; set; }

        public static string GetStorageKey(Guid operationId) => $"SendRemindersNowOperation-{operationId:N}";
    }

    public class SendRemindersNowQueueIndex : AppSetting
    {
        public const string StorageKey = "SendRemindersNowQueueIndex";
        public List<Guid> RequestIds { get; set; } = new List<Guid>();

        public void Add(Guid requestId)
        {
            if (!RequestIds.Contains(requestId))
                RequestIds.Add(requestId);
        }

        public void Remove(Guid requestId) => RequestIds.Remove(requestId);
    }

    public enum SendRemindersNowState
    {
        Queued,
        InProgress,
        Completed,
        Failed,
        PartiallyFailed
    }

    public class ReminderEmailDeliveryOutcomes : AppSetting
    {
        public const int InvitationChunkSize = 100;

        public int SentCount { get; set; }
        public int FailedCount { get; set; }
        public int UnconfirmedCount { get; set; }
        public int InvitationCount { get; set; }
        public int InvitationChunkCount { get; set; }
        public int? InFlightInvitationId { get; set; }

        public static string GetStorageKey(Guid requestId) => $"ReminderDeliveryOutcomes-{requestId:N}";

        public ReminderEmailSendResult GetResult() => new ReminderEmailSendResult
        {
            SentCount = SentCount,
            FailedCount = FailedCount,
            UnconfirmedCount = UnconfirmedCount
        };
    }

    public class ReminderEmailDeliveryInvitationChunk : AppSetting
    {
        public List<int> InvitationIds { get; set; } = new List<int>();

        public static string GetStorageKey(Guid requestId, int chunkIndex) =>
            $"ReminderDeliveryInvitationChunk-{requestId:N}-{chunkIndex}";
    }

    public class ReminderEmailDeliveryCheckpoint : AppSetting
    {
        public bool Sent { get; set; }
        public bool AttemptInProgress { get; set; }
        public bool Unconfirmed { get; set; }

        public static string GetStorageKey(Guid requestId, int invitationId) =>
            $"ReminderDeliveryCheckpoint-{requestId:N}-{invitationId}";
    }

    public class ReminderEmailUnresolvedDelivery : AppSetting
    {
        public EmailTextTemplateType Type { get; set; }
        public Guid? RequestId { get; set; }
        public Guid AttemptId { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        [DefaultValue(-1)]
        public int IndexChunk { get; set; } = -1;
        public QuestionnaireIdentity QuestionnaireIdentity { get; set; }
        public int? RejectedStatusPosition { get; set; }

        public static string GetStorageKey(int invitationId) =>
            $"ReminderUnresolvedDelivery-{invitationId}";

        public static string GetLegacyStorageKey(QuestionnaireIdentity questionnaireIdentity, int invitationId) =>
            $"ReminderUnresolvedDelivery-{questionnaireIdentity}-{invitationId}";
    }

    public class ReminderEmailUnresolvedDeliveryIndex : AppSetting
    {
        public const int InvitationChunkSize = 100;

        public int Count { get; set; }
        public int ChunkCount { get; set; }
        public Dictionary<Guid, int> RequestCounts { get; set; } = new Dictionary<Guid, int>();

        public static string GetStorageKey(QuestionnaireIdentity questionnaireIdentity) =>
            $"ReminderUnresolvedDeliveryIndex-{questionnaireIdentity.QuestionnaireId}";
    }

    public class ReminderEmailUnresolvedDeliveryChunk : AppSetting
    {
        public List<int> InvitationIds { get; set; } = new List<int>();

        public static string GetStorageKey(QuestionnaireIdentity questionnaireIdentity, int chunkIndex) =>
            $"ReminderUnresolvedDeliveryChunk-{questionnaireIdentity.QuestionnaireId}-{chunkIndex}";
    }

    public class SendRemindersNowJob : IJobWithData<SendRemindersNowRequest>
    {
        private readonly IRootScopeExecutor rootScopeExecutor;
        private readonly ILogger<SendRemindersNowJob> logger;

        public SendRemindersNowJob(
            IRootScopeExecutor rootScopeExecutor,
            ILogger<SendRemindersNowJob> logger)
        {
            this.rootScopeExecutor = rootScopeExecutor;
            this.logger = logger;
        }

        public async Task Execute(SendRemindersNowRequest request, IJobExecutionContext context)
        {
            await rootScopeExecutor.ExecuteAsync(async locator =>
            {
                // Keep the request lock until the final status commits, not just until delivery completes.
                if (!await ReminderEmailSendLock.TryAcquireExecutionAsync(locator.GetInstance<IUnitOfWork>(),
                        request.RequestId).ConfigureAwait(false))
                    return false;

                await ExecuteRequestAsync(request).ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);
        }

        private async Task ExecuteRequestAsync(SendRemindersNowRequest request)
        {
            var previousStatus = await GetStatusAsync(request.RequestId).ConfigureAwait(false);
            if (previousStatus?.State is SendRemindersNowState.Completed
                or SendRemindersNowState.Failed
                or SendRemindersNowState.PartiallyFailed)
            {
                await CleanupDeliveryRecordsAsync(request.RequestId).ConfigureAwait(false);
                await RemovePendingRequestAsync(request.RequestId).ConfigureAwait(false);
                return;
            }

            var status = previousStatus ?? new SendRemindersNowStatus
            {
                RequestId = request.RequestId,
                QuestionnaireIdentity = request.QuestionnaireIdentity,
                Type = request.Type,
                QuestionnaireTitle = request.QuestionnaireTitle
            };
            status.State = SendRemindersNowState.InProgress;
            status.StartedAtUtc ??= DateTime.UtcNow;
            await StoreStatusAsync(status, request.StorageKey).ConfigureAwait(false);

            try
            {
                var result = await rootScopeExecutor.ExecuteAsync(locator =>
                    locator.GetInstance<IReminderEmailSender>().SendRemindersAsync(request.QuestionnaireIdentity,
                        request.QuestionnaireTitle, request.Type, 0, request.RequestId)).ConfigureAwait(false);
                result = await GetDeliveryResultAsync(request.RequestId, request.QuestionnaireIdentity, request.Type, result)
                    .ConfigureAwait(false);
                status.SentCount = result.SentCount;
                status.FailedCount = result.FailedCount;
                status.UnconfirmedCount = result.UnconfirmedCount;
                status.State = result.FailedCount == 0 && result.UnconfirmedCount == 0
                    ? SendRemindersNowState.Completed
                    : result.SentCount == 0
                        ? SendRemindersNowState.Failed
                        : SendRemindersNowState.PartiallyFailed;
                if (result.UnconfirmedCount > 0)
                {
                    status.ErrorCode = ReminderSendErrorCodes.DeliveryUnconfirmed;
                    status.Error = "Delivery of some reminder emails could not be confirmed; they were not retried.";
                }
                else if (result.FailedCount > 0)
                {
                    status.ErrorCode = ReminderSendErrorCodes.DeliveryFailed;
                    status.Error = result.SentCount == 0
                        ? "The reminder emails could not be sent."
                        : "Some reminder emails could not be sent.";
                }
            }
            catch (Exception exception)
            {
                if (exception is ReminderDeliveryInProgressException)
                {
                    status.State = SendRemindersNowState.Queued;
                    status.Error = null;
                    status.ErrorCode = null;
                    await StoreStatusAsync(status, request.StorageKey).ConfigureAwait(false);
                    return;
                }

                var result = await GetDeliveryResultAsync(request.RequestId, request.QuestionnaireIdentity, request.Type,
                        new ReminderEmailSendResult())
                    .ConfigureAwait(false);
                status.SentCount = result.SentCount;
                status.FailedCount = result.FailedCount;
                status.UnconfirmedCount = result.UnconfirmedCount;
                status.State = result.SentCount == 0
                    ? SendRemindersNowState.Failed
                    : SendRemindersNowState.PartiallyFailed;
                status.ErrorCode = exception is ReminderDeliveryInProgressException
                    ? ReminderSendErrorCodes.DeliveryInProgress
                    : result.UnconfirmedCount > 0
                        ? ReminderSendErrorCodes.DeliveryUnconfirmed
                        : ReminderSendErrorCodes.DeliveryFailed;
                status.Error = exception is ReminderDeliveryInProgressException
                    ? exception.Message
                    : result.UnconfirmedCount > 0
                        ? "Delivery of some reminder emails could not be confirmed; they were not retried."
                    : result.SentCount == 0
                        ? "The reminder emails could not be sent."
                        : "Some reminder emails could not be sent.";
                logger.LogError(exception, "Immediate reminder email sending failed for request {RequestId}.",
                    request.RequestId);
            }

            await StoreStatusAsync(status, request.StorageKey).ConfigureAwait(false);
            await CleanupDeliveryRecordsAsync(request.RequestId).ConfigureAwait(false);
            await RemovePendingRequestAsync(request.RequestId).ConfigureAwait(false);
        }

        private async Task<ReminderEmailSendResult> GetDeliveryResultAsync(Guid requestId,
            QuestionnaireIdentity questionnaireIdentity, EmailTextTemplateType type,
            ReminderEmailSendResult currentResult)
        {
            return await rootScopeExecutor.ExecuteAsync(async locator =>
            {
                var outcomesStorage = locator.GetInstance<IPlainKeyValueStorage<ReminderEmailDeliveryOutcomes>>();
                var outcomesKey = ReminderEmailDeliveryOutcomes.GetStorageKey(requestId);
                var outcomes = outcomesStorage.GetByIdUncached(outcomesKey);
                if (outcomes == null)
                    return currentResult;

                if (outcomes.InFlightInvitationId.HasValue)
                {
                    await ReminderEmailSendLock.AcquireDeliveryAsync(locator.GetInstance<IUnitOfWork>(),
                        questionnaireIdentity).ConfigureAwait(false);
                    var checkpoints = locator.GetInstance<IPlainKeyValueStorage<ReminderEmailDeliveryCheckpoint>>();
                    var unresolvedDeliveries =
                        locator.GetInstance<IPlainKeyValueStorage<ReminderEmailUnresolvedDelivery>>();
                    var unresolvedIndexes =
                        locator.GetInstance<IPlainKeyValueStorage<ReminderEmailUnresolvedDeliveryIndex>>();
                    var unresolvedChunks =
                        locator.GetInstance<IPlainKeyValueStorage<ReminderEmailUnresolvedDeliveryChunk>>();
                    var invitationId = outcomes.InFlightInvitationId.Value;
                    var checkpointKey = ReminderEmailDeliveryCheckpoint.GetStorageKey(requestId, invitationId);
                    var checkpoint = checkpoints.GetByIdUncached(checkpointKey) ??
                                     new ReminderEmailDeliveryCheckpoint();
                    checkpoint.AttemptInProgress = false;
                    checkpoint.Unconfirmed = true;
                    checkpoints.Store(checkpoint, checkpointKey);
                    if (locator.GetInstance<IInvitationService>().GetInvitation(invitationId) != null)
                    {
                        ReminderEmailUnresolvedDeliveryStorage.Store(unresolvedDeliveries, unresolvedIndexes,
                            unresolvedChunks, questionnaireIdentity, invitationId, type, requestId);
                    }
                    outcomes.UnconfirmedCount++;

                    outcomes.InFlightInvitationId = null;
                    outcomesStorage.Store(outcomes, outcomesKey);
                }

                var result = outcomes.GetResult();
                result.SentCount = Math.Max(result.SentCount, currentResult.SentCount);
                result.FailedCount = Math.Max(result.FailedCount, currentResult.FailedCount);
                result.UnconfirmedCount = Math.Max(result.UnconfirmedCount, currentResult.UnconfirmedCount);
                return result;
            }).ConfigureAwait(false);
        }

        private async Task CleanupDeliveryRecordsAsync(Guid requestId)
        {
            await rootScopeExecutor.ExecuteAsync(locator =>
            {
                var outcomesStorage = locator.GetInstance<IPlainKeyValueStorage<ReminderEmailDeliveryOutcomes>>();
                var outcomesKey = ReminderEmailDeliveryOutcomes.GetStorageKey(requestId);
                var outcomes = outcomesStorage.GetByIdUncached(outcomesKey);
                if (outcomes?.InvitationChunkCount > 0)
                {
                    var checkpoints = locator.GetInstance<IPlainKeyValueStorage<ReminderEmailDeliveryCheckpoint>>();
                    var chunks = locator.GetInstance<IPlainKeyValueStorage<ReminderEmailDeliveryInvitationChunk>>();
                    for (var chunkIndex = 0; chunkIndex < outcomes.InvitationChunkCount; chunkIndex++)
                    {
                        var chunkKey = ReminderEmailDeliveryInvitationChunk.GetStorageKey(requestId, chunkIndex);
                        var chunk = chunks.GetByIdUncached(chunkKey);
                        if (chunk?.InvitationIds != null)
                            checkpoints.Remove(chunk.InvitationIds.Select(invitationId =>
                                ReminderEmailDeliveryCheckpoint.GetStorageKey(requestId, invitationId)));

                        chunks.Remove(chunkKey);
                    }
                }

                outcomesStorage.Remove(outcomesKey);
                return Task.FromResult(true);
            }).ConfigureAwait(false);
        }

        private async Task<SendRemindersNowStatus> GetStatusAsync(Guid requestId) =>
            await rootScopeExecutor.ExecuteAsync(locator =>
            {
                var storage = locator.GetInstance<IPlainKeyValueStorage<SendRemindersNowStatus>>();
                return Task.FromResult(storage.GetByIdUncached(SendRemindersNowRequest.GetStatusStorageKey(requestId)));
            }).ConfigureAwait(false);

        private async Task StoreStatusAsync(SendRemindersNowStatus status, string storageKey)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await rootScopeExecutor.ExecuteAsync(locator =>
                    {
                        var storage = locator.GetInstance<IPlainKeyValueStorage<SendRemindersNowStatus>>();
                        storage.Store(status, SendRemindersNowRequest.GetStatusStorageKey(status.RequestId));
                        storage.Store(status, storageKey);
                        return Task.FromResult(true);
                    }).ConfigureAwait(false);
                    return;
                }
                catch (Exception exception) when (attempt == 0)
                {
                    logger.LogWarning(exception, "Retrying reminder request status persistence for request {RequestId}.",
                        status.RequestId);
                }
            }
        }

        private async Task<bool> RemovePendingRequestAsync(IServiceLocator locator, Guid requestId,
            IUnitOfWork unitOfWork)
        {
            await ReminderEmailSendLock.AcquireQueueIndexAsync(unitOfWork).ConfigureAwait(false);
            var storage = locator.GetInstance<IPlainKeyValueStorage<SendRemindersNowQueueIndex>>();
            var index = storage.GetByIdUncached(SendRemindersNowQueueIndex.StorageKey);
            if (index == null)
                return true;

            index.Remove(requestId);
            if (index.RequestIds.Count == 0)
                storage.Remove(SendRemindersNowQueueIndex.StorageKey);
            else
                storage.Store(index, SendRemindersNowQueueIndex.StorageKey);
            return true;
        }

        private Task<bool> RemovePendingRequestAsync(Guid requestId) =>
            rootScopeExecutor.ExecuteAsync(locator =>
                RemovePendingRequestAsync(locator, requestId, locator.GetInstance<IUnitOfWork>()));
    }

    public class SendRemindersNowRecoveryJob : IJob
    {
        private readonly ISendRemindersNowService sendRemindersNowService;

        public SendRemindersNowRecoveryJob(ISendRemindersNowService sendRemindersNowService)
        {
            this.sendRemindersNowService = sendRemindersNowService;
        }

        public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
        {
            await sendRemindersNowService.RecoverPendingAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public class SendRemindersNowRecoveryTask : BaseTask
    {
        public SendRemindersNowRecoveryTask(ISchedulerFactory schedulerFactory)
            : base(schedulerFactory, "Send reminders now recovery", typeof(SendRemindersNowRecoveryJob))
        {
        }
    }
}
