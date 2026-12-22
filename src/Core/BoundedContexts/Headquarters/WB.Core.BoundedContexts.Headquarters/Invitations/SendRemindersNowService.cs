using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Quartz;
using WB.Core.BoundedContexts.Headquarters.QuartzIntegration;
using WB.Core.BoundedContexts.Headquarters.WebInterview;
using WB.Core.GenericSubdomains.Portable.ServiceLocation;
using WB.Core.Infrastructure.Domain;
using WB.Core.Infrastructure.PlainStorage;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Infrastructure.Native.Workspaces;
using WB.Infrastructure.Native.Storage.Postgre;

namespace WB.Core.BoundedContexts.Headquarters.Invitations
{
    public interface ISendRemindersNowService
    {
        Task<SendRemindersNowStatus> SendAsync(QuestionnaireIdentity questionnaireIdentity, string questionnaireTitle,
            EmailTextTemplateType type, Guid requestId, CancellationToken cancellationToken = default);
        Task<SendRemindersNowStatus> GetStatusAsync(QuestionnaireIdentity questionnaireIdentity, Guid requestId,
            CancellationToken cancellationToken = default);
        Task RecoverPendingAsync(CancellationToken cancellationToken = default);
    }

    public class ReminderRequestIdConflictException : Exception
    {
        public ReminderRequestIdConflictException()
            : base("The request ID has already been used for a different reminder request.")
        {
        }
    }

    public class SendRemindersNowService : ISendRemindersNowService
    {
        private readonly IRootScopeExecutor rootScopeExecutor;
        private readonly IScheduledTask<SendRemindersNowJob, SendRemindersNowRequest> sendRemindersTask;
        private readonly ISchedulerFactory schedulerFactory;
        private readonly IWorkspaceContextAccessor workspaceContextAccessor;
        private readonly ILogger<SendRemindersNowService> logger;

        public SendRemindersNowService(
            IRootScopeExecutor rootScopeExecutor,
            IScheduledTask<SendRemindersNowJob, SendRemindersNowRequest> sendRemindersTask,
            ISchedulerFactory schedulerFactory,
            IWorkspaceContextAccessor workspaceContextAccessor,
            ILogger<SendRemindersNowService> logger)
        {
            this.rootScopeExecutor = rootScopeExecutor;
            this.sendRemindersTask = sendRemindersTask;
            this.schedulerFactory = schedulerFactory;
            this.workspaceContextAccessor = workspaceContextAccessor;
            this.logger = logger;
        }

        public async Task<SendRemindersNowStatus> SendAsync(QuestionnaireIdentity questionnaireIdentity,
            string questionnaireTitle, EmailTextTemplateType type, Guid requestId,
            CancellationToken cancellationToken = default)
        {
            if (requestId == Guid.Empty)
                throw new ArgumentException("A request ID is required.", nameof(requestId));

            var status = await rootScopeExecutor.ExecuteAsync(async locator =>
            {
                var unitOfWork = locator.GetInstance<IUnitOfWork>();
                await ReminderEmailSendLock.AcquireRequestAsync(unitOfWork, questionnaireIdentity, requestId,
                        cancellationToken)
                    .ConfigureAwait(false);

                var storage = locator.GetInstance<IPlainKeyValueStorage<SendRemindersNowStatus>>();
                var requestStatusKey = SendRemindersNowRequest.GetStatusStorageKey(requestId);
                var requestStatus = storage.GetByIdUncached(requestStatusKey);
                if (requestStatus != null)
                {
                    if (requestStatus.QuestionnaireIdentity != questionnaireIdentity || requestStatus.Type != type)
                        throw new ReminderRequestIdConflictException();

                    if (IsPending(requestStatus))
                        await AddPendingRequestAsync(locator, requestStatus.RequestId, cancellationToken)
                            .ConfigureAwait(false);
                    return requestStatus;
                }

                var aliases = locator.GetInstance<IPlainKeyValueStorage<SendRemindersNowRequestIdAlias>>();
                var aliasKey = SendRemindersNowRequestIdAlias.GetStorageKey(requestId);
                var alias = aliases.GetByIdUncached(aliasKey);
                if (alias != null)
                {
                    if (alias.QuestionnaireIdentity != questionnaireIdentity || alias.Type != type)
                        throw new ReminderRequestIdConflictException();

                    var aliasedStatus = storage.GetByIdUncached(
                        SendRemindersNowRequest.GetStatusStorageKey(alias.RequestId));
                    return aliasedStatus ?? throw new ReminderRequestIdConflictException();
                }

                var activeStatusKey = SendRemindersNowRequest.GetStorageKey(questionnaireIdentity, type);
                var activeStatus = storage.GetByIdUncached(activeStatusKey);
                if (activeStatus?.State is SendRemindersNowState.Queued or SendRemindersNowState.InProgress)
                {
                    if (activeStatus.RequestId != requestId)
                    {
                        aliases.Store(new SendRemindersNowRequestIdAlias
                        {
                            RequestId = activeStatus.RequestId,
                            QuestionnaireIdentity = questionnaireIdentity,
                            Type = type
                        }, aliasKey);
                    }

                    await AddPendingRequestAsync(locator, activeStatus.RequestId, cancellationToken)
                        .ConfigureAwait(false);
                    return activeStatus;
                }

                var status = new SendRemindersNowStatus
                {
                    RequestId = requestId,
                    QuestionnaireIdentity = questionnaireIdentity,
                    QuestionnaireTitle = questionnaireTitle,
                    Type = type,
                    State = SendRemindersNowState.Queued
                };
                storage.Store(status, activeStatusKey);
                storage.Store(status, requestStatusKey);
                await AddPendingRequestAsync(locator, requestId, cancellationToken).ConfigureAwait(false);
                return status;
            }).ConfigureAwait(false);

            await EnsureScheduledAsync(status, cancellationToken).ConfigureAwait(false);
            return status;
        }

        public async Task<SendRemindersNowStatus> GetStatusAsync(QuestionnaireIdentity questionnaireIdentity,
            Guid requestId, CancellationToken cancellationToken = default)
        {
            var status = await rootScopeExecutor.ExecuteAsync(locator =>
            {
                var storage = locator.GetInstance<IPlainKeyValueStorage<SendRemindersNowStatus>>();
                var status = storage.GetByIdUncached(SendRemindersNowRequest.GetStatusStorageKey(requestId));
                if (status == null)
                {
                    var alias = locator.GetInstance<IPlainKeyValueStorage<SendRemindersNowRequestIdAlias>>()
                        .GetByIdUncached(SendRemindersNowRequestIdAlias.GetStorageKey(requestId));
                    if (alias?.QuestionnaireIdentity == questionnaireIdentity)
                        status = storage.GetByIdUncached(
                            SendRemindersNowRequest.GetStatusStorageKey(alias.RequestId));
                }

                return Task.FromResult(status);
            }).ConfigureAwait(false);

            if (status?.QuestionnaireIdentity != questionnaireIdentity)
                return null;

            return status;
        }

        public async Task RecoverPendingAsync(CancellationToken cancellationToken = default)
        {
            var requestIds = await rootScopeExecutor.ExecuteAsync(locator =>
            {
                var index = locator.GetInstance<IPlainKeyValueStorage<SendRemindersNowQueueIndex>>()
                    .GetByIdUncached(SendRemindersNowQueueIndex.StorageKey);
                return Task.FromResult(index?.RequestIds.ToArray() ?? Array.Empty<Guid>());
            }).ConfigureAwait(false);

            foreach (var requestId in requestIds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var status = await rootScopeExecutor.ExecuteAsync(locator =>
                    {
                        var storage = locator.GetInstance<IPlainKeyValueStorage<SendRemindersNowStatus>>();
                        return Task.FromResult(storage.GetByIdUncached(
                            SendRemindersNowRequest.GetStatusStorageKey(requestId)));
                    }).ConfigureAwait(false);

                    if (IsPending(status))
                        await EnsureScheduledAsync(status, cancellationToken).ConfigureAwait(false);
                    else if (IsTerminal(status))
                        await EnsureScheduledAsync(status, cancellationToken, allowTerminalCleanup: true)
                            .ConfigureAwait(false);
                    else
                        await RemovePendingRequestAsync(requestId, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    logger.LogError(exception,
                        "Could not recover immediate reminder request {RequestId}; recovery will retry later.",
                        requestId);
                }
            }
        }

        private async Task EnsureScheduledAsync(SendRemindersNowStatus status, CancellationToken cancellationToken,
            bool allowTerminalCleanup = false)
        {
            if (status == null)
                return;

            await rootScopeExecutor.ExecuteAsync(async locator =>
            {
                var unitOfWork = locator.GetInstance<IUnitOfWork>();
                await ReminderEmailSendLock.AcquireSchedulingAsync(unitOfWork, status.RequestId, cancellationToken)
                    .ConfigureAwait(false);

                var storage = locator.GetInstance<IPlainKeyValueStorage<SendRemindersNowStatus>>();
                var statusStorageKey = SendRemindersNowRequest.GetStatusStorageKey(status.RequestId);
                var currentStatus = storage.GetByIdUncached(statusStorageKey);
                if (!IsPending(currentStatus) && !(allowTerminalCleanup && IsTerminal(currentStatus)))
                    return true;

                var request = new SendRemindersNowRequest
                {
                    RequestId = currentStatus.RequestId,
                    QuestionnaireIdentity = currentStatus.QuestionnaireIdentity,
                    QuestionnaireTitle = currentStatus.QuestionnaireTitle,
                    Type = currentStatus.Type
                };

                if (await IsScheduledOrRunningAsync(request, cancellationToken).ConfigureAwait(false))
                    return true;

                try
                {
                    await sendRemindersTask.Schedule(request).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    await ReminderEmailSendLock.AcquireExecutionAsync(unitOfWork, status.RequestId,
                        cancellationToken).ConfigureAwait(false);
                    var latestStatus = storage.GetByIdUncached(statusStorageKey);
                    if (latestStatus?.State != SendRemindersNowState.Queued
                        || await IsScheduledOrRunningAsync(request, cancellationToken).ConfigureAwait(false))
                    {
                        CopyStatus(latestStatus, status);
                        return true;
                    }

                    latestStatus.State = SendRemindersNowState.Failed;
                    latestStatus.Error = "The reminder emails could not be scheduled.";
                    latestStatus.ErrorCode = ReminderSendErrorCodes.SchedulingFailed;
                    status.State = latestStatus.State;
                    status.Error = latestStatus.Error;
                    status.ErrorCode = latestStatus.ErrorCode;
                    storage.Store(latestStatus,
                        SendRemindersNowRequest.GetStorageKey(latestStatus.QuestionnaireIdentity, latestStatus.Type));
                    storage.Store(latestStatus, statusStorageKey);
                    await RemovePendingRequestAsync(locator, latestStatus.RequestId, cancellationToken)
                        .ConfigureAwait(false);
                }

                return true;
            }).ConfigureAwait(false);
        }

        private async Task<bool> IsScheduledOrRunningAsync(SendRemindersNowRequest request,
            CancellationToken cancellationToken)
        {
            var scheduler = await schedulerFactory.GetScheduler(cancellationToken).ConfigureAwait(false);
            var jobKey = ScheduledTask<SendRemindersNowJob, SendRemindersNowRequest>.Key;
            var workspaceName = workspaceContextAccessor.CurrentWorkspace()?.Name;
            var triggerKey = request.GetTriggerKey(workspaceName ?? string.Empty);
            var executingJobs = await scheduler.QueryFireInstances(new FireInstanceQuery { Job = jobKey },
                cancellationToken).ConfigureAwait(false);
            if (executingJobs.Items.Any(executingJob => executingJob.TriggerKey.Equals(triggerKey)))
                return true;

            return await scheduler.GetTrigger(triggerKey, cancellationToken).ConfigureAwait(false) != null;
        }

        private async Task AddPendingRequestAsync(IServiceLocator locator, Guid requestId,
            CancellationToken cancellationToken)
        {
            await ReminderEmailSendLock.AcquireQueueIndexAsync(locator.GetInstance<IUnitOfWork>(), cancellationToken)
                .ConfigureAwait(false);
            var storage = locator.GetInstance<IPlainKeyValueStorage<SendRemindersNowQueueIndex>>();
            var index = storage.GetByIdUncached(SendRemindersNowQueueIndex.StorageKey) ??
                        new SendRemindersNowQueueIndex();
            index.Add(requestId);
            storage.Store(index, SendRemindersNowQueueIndex.StorageKey);
        }

        private Task RemovePendingRequestAsync(Guid requestId, CancellationToken cancellationToken) =>
            rootScopeExecutor.ExecuteAsync(async locator =>
            {
                await RemovePendingRequestAsync(locator, requestId, cancellationToken).ConfigureAwait(false);
                return true;
            });

        private async Task RemovePendingRequestAsync(IServiceLocator locator, Guid requestId,
            CancellationToken cancellationToken)
        {
            await ReminderEmailSendLock.AcquireQueueIndexAsync(locator.GetInstance<IUnitOfWork>(), cancellationToken)
                .ConfigureAwait(false);
            var storage = locator.GetInstance<IPlainKeyValueStorage<SendRemindersNowQueueIndex>>();
            var index = storage.GetByIdUncached(SendRemindersNowQueueIndex.StorageKey);
            if (index == null)
                return;

            index.Remove(requestId);
            if (index.RequestIds.Count == 0)
                storage.Remove(SendRemindersNowQueueIndex.StorageKey);
            else
                storage.Store(index, SendRemindersNowQueueIndex.StorageKey);
        }

        private static bool IsPending(SendRemindersNowStatus status) =>
            status?.State is SendRemindersNowState.Queued or SendRemindersNowState.InProgress;

        private static bool IsTerminal(SendRemindersNowStatus status) =>
            status?.State is SendRemindersNowState.Completed or SendRemindersNowState.Failed
                or SendRemindersNowState.PartiallyFailed;

        private static void CopyStatus(SendRemindersNowStatus source, SendRemindersNowStatus destination)
        {
            if (source == null || destination == null)
                return;

            destination.State = source.State;
            destination.Error = source.Error;
            destination.ErrorCode = source.ErrorCode;
            destination.SentCount = source.SentCount;
            destination.FailedCount = source.FailedCount;
            destination.UnconfirmedCount = source.UnconfirmedCount;
            destination.StartedAtUtc = source.StartedAtUtc;
        }
    }
}
