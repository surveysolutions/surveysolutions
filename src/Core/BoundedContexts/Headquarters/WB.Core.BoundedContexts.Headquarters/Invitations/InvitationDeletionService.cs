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

        public void Delete(QuestionnaireIdentity questionnaireIdentity)
        {
            var queryText = $"DELETE FROM invitations as i " +
                            $"USING assignments as a " +
                            $"WHERE i.assignmentid = a.id " +
                            $"  AND a.questionnaireid = :questionnaireId " +
                            $"  AND a.questionnaireversion = :questionnaireVersion ";

            var query = sessionFactory.Session.CreateSQLQuery(queryText);
            query.SetParameter("questionnaireId", questionnaireIdentity.QuestionnaireId);
            query.SetParameter("questionnaireVersion", questionnaireIdentity.Version);
            query.SetTimeout(300);
            query.ExecuteUpdate();

            ReminderEmailUnresolvedDeliveryStorage.RemoveForQuestionnaire(
                unresolvedDeliveries,
                unresolvedDeliveryIndexes,
                unresolvedDeliveryChunks,
                questionnaireIdentity);
        }
    }

    public interface IInvitationsDeletionService
    {
        void Delete(QuestionnaireIdentity questionnaireIdentity);
    }
}
