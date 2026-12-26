using System.Linq;
using System.Threading.Tasks;
using WB.Core.BoundedContexts.Headquarters.Assignments;
using WB.Core.Infrastructure.PlainStorage;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Infrastructure.Native.Storage.Postgre;

namespace WB.Core.BoundedContexts.Headquarters.Invitations
{
    internal class InvitationsDeletionService : IInvitationsDeletionService
    {
        private readonly IUnitOfWork sessionFactory;
        private readonly IPlainKeyValueStorage<ReminderEmailUnresolvedDelivery> unresolvedDeliveries;
        private readonly IPlainKeyValueStorage<ReminderEmailUnresolvedDeliveryIndex> unresolvedDeliveryIndexes;
        private readonly IPlainKeyValueStorage<ReminderEmailUnresolvedDeliveryChunk> unresolvedDeliveryChunks;

        public InvitationsDeletionService(
            IUnitOfWork sessionFactory,
            IPlainKeyValueStorage<ReminderEmailUnresolvedDelivery> unresolvedDeliveries,
            IPlainKeyValueStorage<ReminderEmailUnresolvedDeliveryIndex> unresolvedDeliveryIndexes,
            IPlainKeyValueStorage<ReminderEmailUnresolvedDeliveryChunk> unresolvedDeliveryChunks)
        {
            this.sessionFactory = sessionFactory;
            this.unresolvedDeliveries = unresolvedDeliveries;
            this.unresolvedDeliveryIndexes = unresolvedDeliveryIndexes;
            this.unresolvedDeliveryChunks = unresolvedDeliveryChunks;
        }

        public async Task DeleteAsync(QuestionnaireIdentity questionnaireIdentity)
        {
            // Held until the transaction completes, so a sender cannot overwrite the claims cleanup.
            await AcquireDeliveryLockAsync(questionnaireIdentity).ConfigureAwait(false);

            var queryText = $"DELETE FROM invitations as i " +
                            $"USING assignments as a " +
                            $"WHERE i.assignmentid = a.id " +
                            $"  AND a.questionnaireid = :questionnaireId " +
                            $"  AND a.questionnaireversion = :questionnaireVersion " +
                            $"RETURNING i.id";

            var query = sessionFactory.Session.CreateSQLQuery(queryText);
            query.SetParameter("questionnaireId", questionnaireIdentity.QuestionnaireId);
            query.SetParameter("questionnaireVersion", questionnaireIdentity.Version);
            query.SetTimeout(300);
            var deletedInvitationIds = await query.ListAsync<int>().ConfigureAwait(false);

            ReminderEmailUnresolvedDeliveryStorage.RemoveForInvitations(
                unresolvedDeliveries,
                unresolvedDeliveryIndexes,
                unresolvedDeliveryChunks,
                questionnaireIdentity,
                deletedInvitationIds.ToHashSet());
        }

        public Task AcquireDeliveryLockAsync(QuestionnaireIdentity questionnaireIdentity) =>
            ReminderEmailSendLock.AcquireDeliveryAsync(sessionFactory, questionnaireIdentity);
    }

    public interface IInvitationsDeletionService
    {
        Task AcquireDeliveryLockAsync(QuestionnaireIdentity questionnaireIdentity);
        Task DeleteAsync(QuestionnaireIdentity questionnaireIdentity);
    }
}
