using System;
using System.Linq;
using Main.Core.Entities.Composite;
using Ncqrs.Eventing;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using WB.Core.SharedKernels.DataCollection.Commands.Interview;
using WB.Core.SharedKernels.DataCollection.Events.Interview;
using WB.Core.SharedKernels.DataCollection.Implementation.Aggregates;
using WB.Core.SharedKernels.DataCollection.ValueObjects.Interview;
using WB.Infrastructure.Native.Storage;
using WB.Tests.Abc;
using IEvent = WB.Core.Infrastructure.EventBus.IEvent;

namespace WB.Tests.Unit.SharedKernels.Enumerator.StatefulInterviewTests.Review
{
    [TestOf(typeof(StatefulInterview))]
    internal class when_completing_a_rejected_interview
    {
        [Test]
        public void should_mark_only_answers_in_the_completed_rejection_cycle_on_incremental_replay()
        {
            var interviewId = Guid.NewGuid();
            var questionnaireId = Guid.NewGuid();
            var questionIds = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
            var interview = CreateInterview(interviewId, questionnaireId, questionIds);
            var userId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var history = new IEvent[]
            {
                Create.Event.InterviewCreated(questionnaireId, 1),
                Answer(questionIds[0], now.AddDays(1)),
                new InterviewCompleted(userId, now, ""),
                new InterviewRejected(userId, "", now),
                Answer(questionIds[1], now.AddDays(-1)),
                Answer(questionIds[2], now),
                new AnswersRemoved(userId, new[] { Create.Entity.Identity(questionIds[2]) }, now),
                new InterviewCompleted(userId, now, "")
            }.Select((payload, index) => HistoryEvent(interviewId, index + 1, payload)).ToArray();

            interview.InitializeFromHistory(interviewId, history.Take(7));
            Assert.That(interview.IsQuestionChangedSinceLastRejection(Create.Entity.Identity(questionIds[0])), Is.False);
            Assert.That(interview.IsQuestionChangedSinceLastRejection(Create.Entity.Identity(questionIds[1])), Is.False);

            interview.InitializeFromHistory(interviewId, history.Skip(7));
            Assert.That(interview.IsQuestionChangedSinceLastRejection(Create.Entity.Identity(questionIds[0])), Is.False);
            Assert.That(interview.IsQuestionChangedSinceLastRejection(Create.Entity.Identity(questionIds[1])), Is.True);
            Assert.That(interview.IsQuestionChangedSinceLastRejection(Create.Entity.Identity(questionIds[2])), Is.False);

            interview.InitializeFromHistory(interviewId, new[]
            {
                HistoryEvent(interviewId, 9, new InterviewRejectedByHQ(userId, "", now)),
                HistoryEvent(interviewId, 10, new InterviewCompleted(userId, now, ""))
            });
            Assert.That(interview.IsQuestionChangedSinceLastRejection(Create.Entity.Identity(questionIds[1])), Is.False);
        }

        [Test]
        public void should_ignore_obsolete_checkpoint_metadata_when_deserializing_an_answer()
        {
            var answer = Answer(Guid.NewGuid(), DateTimeOffset.UtcNow);
            var json = JObject.FromObject(answer);
            json["LastRejectionEventIdentifier"] = Guid.NewGuid();

            var restored = JsonConvert.DeserializeObject<TextQuestionAnswered>(
                json.ToString(), EventSerializerSettings.SyncronizationJsonSerializerSettings);

            Assert.That(restored.QuestionId, Is.EqualTo(answer.QuestionId));
        }

        [Test]
        public void should_mark_legacy_answers_after_rejection_when_synchronized_and_completed()
        {
            var interviewId = Guid.NewGuid();
            var questionnaireId = Guid.NewGuid();
            var questionId = Guid.NewGuid();
            var interview = CreateInterview(interviewId, questionnaireId, questionId);
            var userId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var events = new IEvent[]
            {
                Create.Event.InterviewCreated(questionnaireId, 1),
                new InterviewRejectedByHQ(userId, "", now),
                Answer(questionId, now.AddDays(-1)),
                new InterviewCompleted(userId, now, "")
            }.Select(e => e.ToAggregateRootEvent(eventSourceId: interviewId)).ToArray();
            var command = new SynchronizeInterviewEventsCommand(
                interviewId, userId, questionnaireId, 1, events, InterviewStatus.Completed,
                createdOnClient: true, interviewKey: null, newSupervisorId: null);

            interview.SynchronizeInterviewEvents(command);

            Assert.That(interview.IsQuestionChangedSinceLastRejection(Create.Entity.Identity(questionId)), Is.True);
            Assert.That(interview.GetUnCommittedChanges().Take(events.Length).Select(e => e.EventIdentifier),
                Is.EqualTo(events.Select(e => e.EventIdentifier)));
        }

        private static StatefulInterview CreateInterview(Guid interviewId, Guid questionnaireId, params Guid[] questionIds)
        {
            var questions = questionIds.Select(id => (IComposite)Create.Entity.TextQuestion(id)).ToArray();
            var questionnaire = Create.Entity.QuestionnaireDocumentWithOneChapter(children: questions);
            return Create.AggregateRoot.StatefulInterview(
                interviewId, questionnaireId: questionnaireId, questionnaire: questionnaire, shouldBeInitialized: false);
        }

        private static TextQuestionAnswered Answer(Guid questionId, DateTimeOffset originDate)
        {
            return new TextQuestionAnswered(Guid.NewGuid(), questionId, Array.Empty<decimal>(), originDate, "answer");
        }

        private static CommittedEvent HistoryEvent(Guid interviewId, int sequence, IEvent payload)
        {
            return new CommittedEvent(Guid.NewGuid(), "test", Guid.NewGuid(), interviewId, sequence,
                DateTime.UtcNow, null, payload);
        }
    }
}
