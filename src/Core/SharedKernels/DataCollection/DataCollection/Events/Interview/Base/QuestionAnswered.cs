using System;

namespace WB.Core.SharedKernels.DataCollection.Events.Interview.Base
{
    public abstract class QuestionAnswered : QuestionActiveEvent
    {
        // Null denotes a legacy event; Guid.Empty denotes no known rejection.
        public Guid? LastRejectionEventIdentifier { get; set; }

        [Obsolete("Please use OriginDate property")]
        public DateTime? AnswerTimeUtc { get; set; }

        protected QuestionAnswered(Guid userId, Guid questionId, decimal[] rosterVector, DateTimeOffset originDate)
            : base(userId, questionId, rosterVector, originDate)
        {
        }
    }
}
