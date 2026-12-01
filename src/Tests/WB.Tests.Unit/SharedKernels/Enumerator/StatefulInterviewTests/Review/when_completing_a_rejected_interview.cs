using System;
using System.Linq;
using Main.Core.Entities.Composite;
using Main.Core.Entities.SubEntities;
using Ncqrs.Eventing;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using WB.Core.SharedKernels.DataCollection;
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
            Assert.That(interview.IsQuestionChangedSinceLastRejection(Create.Entity.Identity(questionIds[1])), Is.True);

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
        public void should_deserialize_an_answer_with_obsolete_checkpoint_metadata()
        {
            var answer = Answer(Guid.NewGuid(), DateTimeOffset.UtcNow);
            var json = JObject.FromObject(answer);
            var checkpoint = Guid.NewGuid();
            json["LastRejectionEventIdentifier"] = checkpoint;

            var restored = JsonConvert.DeserializeObject<TextQuestionAnswered>(
                json.ToString(), EventSerializerSettings.SyncronizationJsonSerializerSettings);

            Assert.That(restored.QuestionId, Is.EqualTo(answer.QuestionId));
            Assert.That(restored.Answer, Is.EqualTo(answer.Answer));
        }

        [Test]
        public void should_use_merged_event_order_for_offline_answers_and_completion()
        {
            var interviewId = Guid.NewGuid();
            var questionnaireId = Guid.NewGuid();
            var questionId = Guid.NewGuid();
            var userId = Guid.NewGuid();
            var supervisorId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var questionnaire = Create.Entity.QuestionnaireDocumentWithOneChapter(
                children: new IComposite[] { Create.Entity.TextQuestion(questionId) });
            var offline = Create.AggregateRoot.StatefulInterview(
                interviewId, questionnaireId: questionnaireId, questionnaire: questionnaire,
                supervisorId: supervisorId, userId: userId);
            var initialCount = offline.GetUnCommittedChanges().Count;
            offline.AnswerTextQuestion(userId, questionId, RosterVector.Empty, now, "offline");
            offline.Complete(userId, "", now, null);
            var events = offline.GetUnCommittedChanges();
            var rejectionId = Guid.NewGuid();
            var payloads = events.Take(initialCount)
                .Select(e => (e.EventIdentifier, e.Payload))
                .Concat(new[] { (EventIdentifier: rejectionId, Payload: (IEvent)new InterviewRejectedByHQ(supervisorId, "", now)) })
                .Concat(events.Skip(initialCount).Select(e => (e.EventIdentifier, e.Payload)))
                .ToArray();
            var history = payloads.Select((e, index) => new CommittedEvent(
                Guid.Empty, null, e.EventIdentifier, interviewId, index + 1, DateTime.UtcNow, null, e.Payload)).ToArray();
            var replayed = CreateInterview(interviewId, questionnaireId, questionId);
            replayed.InitializeFromHistory(interviewId, history);
            Assert.That(replayed.IsQuestionChangedSinceLastRejection(Create.Entity.Identity(questionId)), Is.True);

            var uploaded = payloads.Select(e => e.Payload.ToAggregateRootEvent(eventSourceId: interviewId, eventId: e.EventIdentifier)).ToArray();
            var synchronized = CreateInterview(interviewId, questionnaireId, questionId);
            synchronized.SynchronizeInterviewEvents(new SynchronizeInterviewEventsCommand(
                interviewId, userId, questionnaireId, 1, uploaded, InterviewStatus.Completed,
                createdOnClient: true, interviewKey: null, newSupervisorId: null));
            Assert.That(synchronized.IsQuestionChangedSinceLastRejection(Create.Entity.Identity(questionId)), Is.True);
        }

        [Test]
        public void should_mark_answers_immediately_after_rejection()
        {
            var interviewId = Guid.NewGuid();
            var questionnaireId = Guid.NewGuid();
            var questionId = Guid.NewGuid();
            var userId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var rejectionId = Guid.NewGuid();
            var answer = Answer(questionId, now);
            var history = new[]
            {
                HistoryEvent(interviewId, 1, Create.Event.InterviewCreated(questionnaireId, 1)),
                new CommittedEvent(Guid.Empty, null, rejectionId, interviewId, 2, DateTime.UtcNow, null,
                    new InterviewRejectedByHQ(userId, "", now)),
                HistoryEvent(interviewId, 3, answer),
                HistoryEvent(interviewId, 4, new InterviewCompleted(userId, now, "")),
                HistoryEvent(interviewId, 5, new InterviewCompleted(userId, now, ""))
            };
            var interview = CreateInterview(interviewId, questionnaireId, questionId);
            interview.InitializeFromHistory(interviewId, history.Take(3));
            Assert.That(interview.IsQuestionChangedSinceLastRejection(Create.Entity.Identity(questionId)), Is.True);
            interview.InitializeFromHistory(interviewId, history.Skip(3).Take(1));
            Assert.That(interview.IsQuestionChangedSinceLastRejection(Create.Entity.Identity(questionId)), Is.True);
            interview.InitializeFromHistory(interviewId, history.Skip(4));
            Assert.That(interview.IsQuestionChangedSinceLastRejection(Create.Entity.Identity(questionId)), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void should_keep_post_rejection_answers_marked_when_approved_without_recompletion(bool approveByHeadquarters)
        {
            var interviewId = Guid.NewGuid();
            var questionnaireId = Guid.NewGuid();
            var questionId = Guid.NewGuid();
            var interviewerId = Guid.NewGuid();
            var supervisorId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var questionnaire = Create.Entity.QuestionnaireDocumentWithOneChapter(
                children: new IComposite[] { Create.Entity.TextQuestion(questionId) });
            var interview = Create.AggregateRoot.StatefulInterview(
                interviewId, questionnaireId: questionnaireId, questionnaire: questionnaire,
                supervisorId: supervisorId, userId: interviewerId);

            interview.Complete(interviewerId, "", now, null);
            interview.Reject(supervisorId, "", now);
            interview.AnswerTextQuestion(interviewerId, questionId, RosterVector.Empty, now, "after rejection");

            var identity = Create.Entity.Identity(questionId);
            Assert.That(interview.IsQuestionChangedSinceLastRejection(identity), Is.True);

            if (approveByHeadquarters)
                interview.HqApprove(supervisorId, "", now);
            else
                interview.Approve(supervisorId, "", now);

            Assert.That(interview.IsQuestionChangedSinceLastRejection(identity), Is.True);
            var history = interview.GetUnCommittedChanges().Select(e => new CommittedEvent(
                Guid.Empty, null, e.EventIdentifier, interviewId, e.EventSequence, e.EventTimeStamp, null, e.Payload)).ToArray();
            var replayed = CreateInterview(interviewId, questionnaireId, questionId);
            replayed.InitializeFromHistory(interviewId, history);

            Assert.That(replayed.IsQuestionChangedSinceLastRejection(identity), Is.True);
        }

        [Test]
        public void should_use_the_last_rejection_in_merged_event_order()
        {
            var interviewId = Guid.NewGuid();
            var questionnaireId = Guid.NewGuid();
            var questionId = Guid.NewGuid();
            var userId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var currentRejectionId = Guid.NewGuid();
            var lateRejectionId = Guid.NewGuid();
            var history = new[]
            {
                HistoryEvent(interviewId, 1, Create.Event.InterviewCreated(questionnaireId, 1)),
                new CommittedEvent(Guid.Empty, null, currentRejectionId, interviewId, 2, DateTime.UtcNow, null,
                    new InterviewRejectedByHQ(userId, "", now)),
                new CommittedEvent(Guid.Empty, null, lateRejectionId, interviewId, 3, DateTime.UtcNow, null,
                    new InterviewRejected(userId, "", now)),
                HistoryEvent(interviewId, 4, Answer(questionId, now)),
                HistoryEvent(interviewId, 5, new InterviewCompleted(userId, now, "")),
                HistoryEvent(interviewId, 6, new InterviewRejectedByHQ(userId, "", now)),
                HistoryEvent(interviewId, 7, new InterviewCompleted(userId, now, ""))
            };
            var interview = CreateInterview(interviewId, questionnaireId, questionId);
            interview.InitializeFromHistory(interviewId, history.Take(5));
            Assert.That(interview.IsQuestionChangedSinceLastRejection(Create.Entity.Identity(questionId)), Is.True);
            interview.InitializeFromHistory(interviewId, history.Skip(5));
            Assert.That(interview.IsQuestionChangedSinceLastRejection(Create.Entity.Identity(questionId)), Is.False);
        }

        [Test]
        public void should_mark_supervisor_edits_after_recompletion_and_restore_them_on_replay()
        {
            var interviewId = Guid.NewGuid();
            var questionnaireId = Guid.NewGuid();
            var questionId = Guid.NewGuid();
            var interviewerId = Guid.NewGuid();
            var supervisorId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var questionnaire = Create.Entity.QuestionnaireDocumentWithOneChapter(children: new IComposite[]
            {
                Create.Entity.TextQuestion(questionId, scope: QuestionScope.Supervisor)
            });
            var interview = Create.AggregateRoot.StatefulInterview(
                interviewId, questionnaireId: questionnaireId, questionnaire: questionnaire,
                supervisorId: supervisorId, userId: interviewerId);

            interview.Complete(interviewerId, "", now, null);
            interview.Reject(supervisorId, "", now);
            interview.Complete(interviewerId, "", now, null);
            interview.AnswerTextQuestion(supervisorId, questionId, RosterVector.Empty, now, "supervisor edit");

            var identity = Create.Entity.Identity(questionId);
            Assert.That(interview.IsQuestionChangedSinceLastRejection(identity), Is.True);
            var history = interview.GetUnCommittedChanges().Select(e => new CommittedEvent(
                Guid.Empty, null, e.EventIdentifier, interviewId, e.EventSequence, e.EventTimeStamp, null, e.Payload)).ToArray();
            var replayed = Create.AggregateRoot.StatefulInterview(
                interviewId, questionnaireId: questionnaireId, questionnaire: questionnaire, shouldBeInitialized: false);
            replayed.InitializeFromHistory(interviewId, history);
            Assert.That(replayed.IsQuestionChangedSinceLastRejection(identity), Is.True);

            interview.Reject(supervisorId, "", now);
            Assert.That(interview.IsQuestionChangedSinceLastRejection(identity), Is.False);
        }

        [Test]
        public void should_mark_answers_after_restart_and_recompletion()
        {
            var interviewId = Guid.NewGuid();
            var questionnaireId = Guid.NewGuid();
            var questionId = Guid.NewGuid();
            var interviewerId = Guid.NewGuid();
            var supervisorId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var questionnaire = Create.Entity.QuestionnaireDocumentWithOneChapter(children: new IComposite[]
            {
                Create.Entity.TextQuestion(questionId)
            });
            var interview = Create.AggregateRoot.StatefulInterview(
                interviewId, questionnaireId: questionnaireId, questionnaire: questionnaire,
                supervisorId: supervisorId, userId: interviewerId);
            interview.Complete(interviewerId, "", now, null);
            interview.Reject(supervisorId, "", now);
            interview.Complete(interviewerId, "", now, null);
            interview.Restart(interviewerId, "", now);
            interview.AnswerTextQuestion(interviewerId, questionId, RosterVector.Empty, now, "after restart");
            interview.Complete(interviewerId, "", now, null);

            var identity = Create.Entity.Identity(questionId);
            Assert.That(interview.IsQuestionChangedSinceLastRejection(identity), Is.True);
            var history = interview.GetUnCommittedChanges().Select(e => new CommittedEvent(
                Guid.Empty, null, e.EventIdentifier, interviewId, e.EventSequence, e.EventTimeStamp, null, e.Payload)).ToArray();
            var replayed = Create.AggregateRoot.StatefulInterview(
                interviewId, questionnaireId: questionnaireId, questionnaire: questionnaire, shouldBeInitialized: false);
            replayed.InitializeFromHistory(interviewId, history);
            Assert.That(replayed.IsQuestionChangedSinceLastRejection(identity), Is.True);
        }

        [Test]
        public void should_mark_removed_answers_as_changed_after_recompletion()
        {
            var interviewId = Guid.NewGuid();
            var questionnaireId = Guid.NewGuid();
            var questionId = Guid.NewGuid();
            var userId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var rejectionId = Guid.NewGuid();
            var currentAnswer = Answer(questionId, now);
            var staleAnswer = Answer(questionId, now);
            var history = new[]
            {
                HistoryEvent(interviewId, 1, Create.Event.InterviewCreated(questionnaireId, 1)),
                new CommittedEvent(Guid.Empty, null, rejectionId, interviewId, 2, DateTime.UtcNow, null,
                    new InterviewRejectedByHQ(userId, "", now)),
                HistoryEvent(interviewId, 3, new InterviewCompleted(userId, now, "")),
                HistoryEvent(interviewId, 4, currentAnswer),
                HistoryEvent(interviewId, 5, staleAnswer),
                HistoryEvent(interviewId, 6, currentAnswer),
                HistoryEvent(interviewId, 7, new AnswersRemoved(userId, new[] { Create.Entity.Identity(questionId) }, now))
            };
            var interview = CreateInterview(interviewId, questionnaireId, questionId);
            var identity = Create.Entity.Identity(questionId);
            interview.InitializeFromHistory(interviewId, history.Take(4));
            Assert.That(interview.IsQuestionChangedSinceLastRejection(identity), Is.True);
            interview.InitializeFromHistory(interviewId, history.Skip(4).Take(1));
            Assert.That(interview.IsQuestionChangedSinceLastRejection(identity), Is.True);
            interview.InitializeFromHistory(interviewId, history.Skip(5).Take(1));
            Assert.That(interview.IsQuestionChangedSinceLastRejection(identity), Is.True);
            interview.InitializeFromHistory(interviewId, history.Skip(6));
            Assert.That(interview.IsQuestionChangedSinceLastRejection(identity), Is.True);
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
