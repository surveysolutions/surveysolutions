using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WB.Core.Infrastructure.PlainStorage;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Infrastructure.Native.Storage.Postgre;

namespace WB.Core.BoundedContexts.Headquarters.Invitations
{
    public class ReminderEmailUnresolvedDeliveryView
    {
        public int InvitationId { get; set; }
        public Guid AttemptId { get; set; }
        public WB.Core.BoundedContexts.Headquarters.WebInterview.EmailTextTemplateType Type { get; set; }
        public DateTime CreatedAtUtc { get; set; }
    }

    public class ReminderEmailUnresolvedDeliveryPage
    {
        public int TotalCount { get; set; }
        public List<ReminderEmailUnresolvedDeliveryView> Items { get; set; } =
            new List<ReminderEmailUnresolvedDeliveryView>();
    }

    public class ReminderDeliveryReconciliationInProgressException : Exception
    {
        public ReminderDeliveryReconciliationInProgressException()
            : base("An active reminder request cannot be reconciled.")
        {
        }
    }

    public class ReminderDeliveryRejectionPositionMissingException : Exception
    {
        public ReminderDeliveryRejectionPositionMissingException()
            : base("The targeted rejection is unknown. Release the claim only if it is safe to resend.")
        {
        }
    }

    public class ReminderDeliveryAttemptConflictException : Exception
    {
        public ReminderDeliveryAttemptConflictException()
            : base("The reminder delivery changed after it was listed. Refresh the list and try again.")
        {
        }
    }

    public interface IReminderEmailDeliveryReconciliationService
    {
        Task<ReminderEmailUnresolvedDeliveryPage> GetUnresolvedAsync(QuestionnaireIdentity questionnaireIdentity,
            int offset, int limit);
        Task<bool> ReconcileAsync(QuestionnaireIdentity questionnaireIdentity, int invitationId, Guid attemptId,
            bool delivered);
    }

    public class ReminderEmailDeliveryReconciliationService : IReminderEmailDeliveryReconciliationService
    {
        private readonly IPlainKeyValueStorage<ReminderEmailUnresolvedDelivery> deliveries;
        private readonly IPlainKeyValueStorage<ReminderEmailUnresolvedDeliveryIndex> indexes;
        private readonly IPlainKeyValueStorage<ReminderEmailUnresolvedDeliveryChunk> chunks;
        private readonly IPlainKeyValueStorage<SendRemindersNowStatus> requestStatuses;
        private readonly IInvitationService invitationService;
        private readonly IUnitOfWork unitOfWork;

        public ReminderEmailDeliveryReconciliationService(
            IPlainKeyValueStorage<ReminderEmailUnresolvedDelivery> deliveries,
            IPlainKeyValueStorage<ReminderEmailUnresolvedDeliveryIndex> indexes,
            IPlainKeyValueStorage<ReminderEmailUnresolvedDeliveryChunk> chunks,
            IPlainKeyValueStorage<SendRemindersNowStatus> requestStatuses,
            IInvitationService invitationService,
            IUnitOfWork unitOfWork)
        {
            this.deliveries = deliveries;
            this.indexes = indexes;
            this.chunks = chunks;
            this.requestStatuses = requestStatuses;
            this.invitationService = invitationService;
            this.unitOfWork = unitOfWork;
        }

        public async Task<ReminderEmailUnresolvedDeliveryPage> GetUnresolvedAsync(
            QuestionnaireIdentity questionnaireIdentity, int offset, int limit)
        {
            var index = indexes.GetByIdUncached(
                ReminderEmailUnresolvedDeliveryIndex.GetStorageKey(questionnaireIdentity));
            var page = new ReminderEmailUnresolvedDeliveryPage { TotalCount = index?.Count ?? 0 };
            if (index == null || limit == 0)
                return page;

            var skipped = 0;
            foreach (var invitationId in GetInvitationIds(questionnaireIdentity, index))
            {
                if (skipped++ < offset)
                    continue;

                await ReminderEmailSendLock.AcquireInvitationDeliveryAsync(unitOfWork, invitationId)
                    .ConfigureAwait(false);
                var delivery = ReminderEmailUnresolvedDeliveryStorage.Get(deliveries, questionnaireIdentity,
                    invitationId);
                if (delivery == null)
                    continue;

                page.Items.Add(new ReminderEmailUnresolvedDeliveryView
                {
                    InvitationId = invitationId,
                    AttemptId = delivery.AttemptId,
                    Type = delivery.Type,
                    CreatedAtUtc = delivery.CreatedAtUtc
                });
                if (page.Items.Count == limit)
                    break;
            }

            return page;
        }

        public async Task<bool> ReconcileAsync(QuestionnaireIdentity questionnaireIdentity, int invitationId,
            Guid attemptId, bool delivered)
        {
            var initialClaim = ReminderEmailUnresolvedDeliveryStorage.Get(deliveries, questionnaireIdentity,
                invitationId);
            if (initialClaim == null || initialClaim.AttemptId != attemptId ||
                initialClaim.QuestionnaireIdentity?.QuestionnaireId != questionnaireIdentity.QuestionnaireId)
                throw new ReminderDeliveryAttemptConflictException();

            var claimIdentity = initialClaim.QuestionnaireIdentity ?? questionnaireIdentity;
            if (!await ReminderEmailSendLock.TryAcquireDeliveryAsync(unitOfWork, claimIdentity)
                    .ConfigureAwait(false))
                throw new ReminderDeliveryInProgressException();

            await ReminderEmailSendLock.AcquireInvitationDeliveryAsync(unitOfWork, invitationId)
                .ConfigureAwait(false);
            var claim = ReminderEmailUnresolvedDeliveryStorage.Get(deliveries, claimIdentity, invitationId);
            if (claim == null || claim.AttemptId != attemptId || claim.QuestionnaireIdentity != claimIdentity)
                throw new ReminderDeliveryAttemptConflictException();

            if (claim.RequestId.HasValue)
            {
                var requestStatus = requestStatuses.GetByIdUncached(
                    SendRemindersNowRequest.GetStatusStorageKey(claim.RequestId.Value));
                if (requestStatus?.State is SendRemindersNowState.Queued or SendRemindersNowState.InProgress)
                    throw new ReminderDeliveryReconciliationInProgressException();
            }

            if (delivered)
            {
                if (invitationService.GetInvitation(invitationId) == null)
                    return false;

                if (claim.Type == WB.Core.BoundedContexts.Headquarters.WebInterview.EmailTextTemplateType.RejectEmail)
                {
                    if (!claim.RejectedStatusPosition.HasValue)
                        throw new ReminderDeliveryRejectionPositionMissingException();

                    invitationService.MarkRejectedInterviewReminderSent(invitationId, string.Empty,
                        claim.RejectedStatusPosition.Value);
                }
                else
                    invitationService.MarkInvitationAsReminded(invitationId, string.Empty);
            }

            ReminderEmailUnresolvedDeliveryStorage.Remove(deliveries, indexes, chunks, questionnaireIdentity,
                invitationId);
            return true;
        }

        private IEnumerable<int> GetInvitationIds(QuestionnaireIdentity questionnaireIdentity,
            ReminderEmailUnresolvedDeliveryIndex index)
        {
            for (var chunkIndex = 0; chunkIndex < index.ChunkCount; chunkIndex++)
            {
                var chunk = chunks.GetByIdUncached(
                    ReminderEmailUnresolvedDeliveryChunk.GetStorageKey(questionnaireIdentity, chunkIndex));
                if (chunk?.InvitationIds == null)
                    continue;

                foreach (var invitationId in chunk.InvitationIds)
                    yield return invitationId;
            }
        }
    }
}
