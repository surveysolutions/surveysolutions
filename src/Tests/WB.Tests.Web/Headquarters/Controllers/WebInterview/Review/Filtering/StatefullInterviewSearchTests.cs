using System;
using System.Collections.Generic;
using System.Linq;
using Main.Core.Entities.Composite;
using Moq;
using NUnit.Framework;
using WB.Core.BoundedContexts.Headquarters.Views.Interview;
using WB.Core.SharedKernels.DataCollection;
using WB.Core.SharedKernels.DataCollection.Aggregates;
using WB.Core.SharedKernels.DataCollection.Implementation.Aggregates;
using WB.Core.SharedKernels.QuestionnaireEntities;
using WB.Enumerator.Native.WebInterview;
using WB.Tests.Abc;

using WB.UI.Headquarters.API.WebInterview;
using WB.UI.Headquarters.API.WebInterview.Services;
using WB.UI.Headquarters.Services.Impl;

namespace WB.Tests.Unit.Applications.Headquarters.WebInterview.Review.Filtering
{
    public partial class StatefullInterviewSearchTests
    {
        StatefulInterview interview;
        IQuestionnaire questionnaire;

        private static readonly Identity TextFlagged = Id.Identity1;
        private static readonly Identity TextSupervisor = Id.Identity2;
        private static readonly Identity TextComment = Id.Identity3;
        private static readonly Identity TextInRosterFlagged = Create.Identity(Id.g6, 1);
        private static readonly Identity StaticTextInvalid = Id.Identity4;
        private static readonly Identity TextCommentFlaggedAnswered = Id.Identity5;
        private static readonly Identity TextAnsweredInvalid = Id.Identity7;
        private static readonly Identity TextSuper = Id.Identity8;
        private static readonly Identity StaticText = Id.Identity9;
        private static readonly Identity Text = Id.Identity10;


        [OneTimeSetUp]
        public void Setup()
        {
            var document = Create.Entity.QuestionnaireDocument(Guid.NewGuid(), null,
                Create.Entity.Group(Id.IdentityA.Id, "Group A", children: new IComposite[]
                {
                    Create.Entity.Variable(), // should not count
                    Create.Entity.TextQuestion(TextFlagged.Id, text: "Text 1 Flagged", variable: "text1"),
                    Create.Entity.TextQuestion(TextSupervisor.Id, text: "Text Super A", variable: "text2", scope: Main.Core.Entities.SubEntities.QuestionScope.Supervisor),
                    Create.Entity.TextQuestion(TextComment.Id, text: "Text 3 With Comment", variable: "text3"),
                    Create.Entity.FixedRoster(Id.IdentityD.Id, title: "roster", children: new IComposite[]
                    {
                        Create.Entity.TextQuestion(TextInRosterFlagged.Id, text: "Text Roster Flagged", variable: "textInRoster"),
                    }, fixedTitles: new [] { Create.Entity.FixedTitle(1, "Test") }),
                    Create.Entity.StaticText(StaticTextInvalid.Id, "StaticText 4 Invalid"),
                    Create.Entity.TextQuestion(TextCommentFlaggedAnswered.Id, text: "Text 5 With Comment Flagged Answered", variable: "text5"),
                }),
                Create.Entity.Group(Id.gB, "Group B", children: new IComposite[]
                {
                    Create.Entity.TextQuestion(TextAnsweredInvalid.Id, text: "Text 7 Answered Invalid", variable: "text6"),
                    Create.Entity.TextQuestion(TextSuper.Id, text: "Text Super B", variable: "text7", scope: Main.Core.Entities.SubEntities.QuestionScope.Supervisor),
                    Create.Entity.StaticText(StaticText.Id, "StaticText 9"),
                    Create.Entity.TextQuestion(Text.Id, text: "Text 10", variable: "text9")
                }));
            questionnaire = Create.Entity.PlainQuestionnaire(document);
            interview = Create.AggregateRoot.StatefulInterview(Guid.NewGuid(), questionnaire: document);

            interview.Apply(Create.Event.AnswersDeclaredInvalid(TextAnsweredInvalid));
            interview.Apply(Create.Event.StaticTextsDeclaredInvalid(StaticTextInvalid));
            interview.Apply(Create.Event.TextQuestionAnswered(TextCommentFlaggedAnswered.Id));
            interview.Apply(Create.Event.TextQuestionAnswered(TextAnsweredInvalid.Id));
            interview.Apply(Create.Event.AnswerCommented(TextComment.Id));
            interview.Apply(Create.Event.AnswerCommented(TextCommentFlaggedAnswered.Id));

            var interviewFactory = Mock.Of<IInterviewFactory>(f => f.GetFlaggedQuestionIds(interview.Id) == new[]
            {
                TextFlagged,
                TextCommentFlaggedAnswered,
                TextInRosterFlagged
            });

            Subject = new StatefulInterviewSearcher(interviewFactory, Mock.Of<IWebInterviewInterviewEntityFactory>());
        }

        private static readonly Identity[] AllQuestions = {
            TextFlagged,
            TextSupervisor,
            TextComment,
            TextInRosterFlagged,
            StaticTextInvalid,
            TextCommentFlaggedAnswered,
            TextAnsweredInvalid, TextSuper,
            StaticText, Text,
        };

        private static Identity[] AllQuestionsBut(params Identity[] ids) => AllQuestions.Except(ids).ToArray();

        public StatefulInterviewSearcher Subject { get; set; }

        [TestCaseSource(nameof(TestCaseData))]
        public void ShouldFilterResults(FilterTestCase @case)
        {
            var search = Subject.Search(interview, questionnaire, @case.Options.ToArray(), 0, 100);
            AssertSearchReturnFollowingIds(search, @case.Results.Select(id => id).ToArray());

            if (@case.StatsCounter != null)
            {
                var resultedStats = AllFilterOptions.Select(option => search.Stats[option]).ToList();

                Assert.That(resultedStats, Is.EqualTo(@case.StatsCounter), 
                    "\r\nExpected: " + string.Join(", ", @case.StatsCounter) + "\r\n" +
                    "Actual  : " + string.Join(", ", resultedStats));
            }
        }

        [Test]
        public void ShouldFilterAnswersChangedSinceRejection()
        {
            var changedQuestion = TextCommentFlaggedAnswered;
            var document = Create.Entity.QuestionnaireDocument(Guid.NewGuid(), null,
                Create.Entity.Group(Id.IdentityA.Id, "Group A", children: new IComposite[]
                {
                    Create.Entity.TextQuestion(changedQuestion.Id, text: "Changed question", variable: "changed")
                }));
            var changedInterview = Create.AggregateRoot.StatefulInterview(Guid.NewGuid(), questionnaire: document);
            var interviewerId = Guid.NewGuid();
            var timestamp = DateTimeOffset.UtcNow;
            changedInterview.AnswerTextQuestion(interviewerId, changedQuestion.Id, RosterVector.Empty, timestamp, "before");
            changedInterview.Complete(interviewerId, "", timestamp.AddMinutes(1), null);
            changedInterview.Reject(Guid.NewGuid(), "reject", timestamp.AddMinutes(2));
            changedInterview.AnswerTextQuestion(interviewerId, changedQuestion.Id, RosterVector.Empty, timestamp.AddMinutes(3), "after");
            changedInterview.Complete(interviewerId, "", timestamp.AddMinutes(4), null);
            Assert.That(changedInterview.IsQuestionChangedSinceLastRejection(changedQuestion), Is.True);

            var results = Subject.Search(changedInterview, Create.Entity.PlainQuestionnaire(document),
                new[] { FilterOption.Changed }, 0, 100);

            AssertSearchReturnFollowingIds(results, changedQuestion);
            Assert.That(results.Stats[FilterOption.Changed], Is.EqualTo(1));
        }

        [Test]
        public void ShouldIncludeChangedAnswersThatAreDisabled()
        {
            var changedQuestion = TextCommentFlaggedAnswered;
            var document = Create.Entity.QuestionnaireDocument(Guid.NewGuid(), null,
                Create.Entity.Group(Id.IdentityA.Id, "Group A", children: new IComposite[]
                {
                    Create.Entity.TextQuestion(changedQuestion.Id, text: "Changed question", variable: "changed")
                }));
            var changedInterview = Create.AggregateRoot.StatefulInterview(Guid.NewGuid(), questionnaire: document);
            var interviewerId = Guid.NewGuid();
            var timestamp = DateTimeOffset.UtcNow;
            changedInterview.AnswerTextQuestion(interviewerId, changedQuestion.Id, RosterVector.Empty, timestamp, "before");
            changedInterview.Complete(interviewerId, "", timestamp.AddMinutes(1), null);
            changedInterview.Reject(Guid.NewGuid(), "reject", timestamp.AddMinutes(2));
            changedInterview.AnswerTextQuestion(interviewerId, changedQuestion.Id, RosterVector.Empty, timestamp.AddMinutes(3), "after");
            changedInterview.Apply(Create.Event.QuestionsDisabled(new[] { changedQuestion }));
            changedInterview.Complete(interviewerId, "", timestamp.AddMinutes(4), null);

            var results = Subject.Search(changedInterview, Create.Entity.PlainQuestionnaire(document),
                new[] { FilterOption.Changed }, 0, 100);

            AssertSearchReturnFollowingIds(results, changedQuestion);
            Assert.That(results.Stats[FilterOption.Changed], Is.EqualTo(1));
        }

        [Test]
        public void ShouldIncludeAnswersRemovedSinceRejectionInChangedFilter()
        {
            var changedQuestion = TextCommentFlaggedAnswered;
            var document = Create.Entity.QuestionnaireDocument(Guid.NewGuid(), null,
                Create.Entity.Group(Id.IdentityA.Id, "Group A", children: new IComposite[]
                {
                    Create.Entity.TextQuestion(changedQuestion.Id, text: "Changed question", variable: "changed")
                }));
            var changedInterview = Create.AggregateRoot.StatefulInterview(Guid.NewGuid(), questionnaire: document);
            var interviewerId = Guid.NewGuid();
            var timestamp = DateTimeOffset.UtcNow;
            changedInterview.AnswerTextQuestion(interviewerId, changedQuestion.Id, RosterVector.Empty, timestamp, "before");
            changedInterview.Complete(interviewerId, "", timestamp.AddMinutes(1), null);
            changedInterview.Reject(Guid.NewGuid(), "reject", timestamp.AddMinutes(2));
            changedInterview.AnswerTextQuestion(interviewerId, changedQuestion.Id, RosterVector.Empty, timestamp.AddMinutes(3), "after");
            changedInterview.Complete(interviewerId, "", timestamp.AddMinutes(4), null);
            changedInterview.Restart(interviewerId, "", timestamp.AddMinutes(5));
            changedInterview.RemoveAnswer(changedQuestion.Id, RosterVector.Empty, interviewerId, timestamp.AddMinutes(6));
            changedInterview.Complete(interviewerId, "", timestamp.AddMinutes(7), null);

            var results = Subject.Search(changedInterview, Create.Entity.PlainQuestionnaire(document),
                new[] { FilterOption.Changed }, 0, 100);

            AssertSearchReturnFollowingIds(results, changedQuestion);
            Assert.That(results.Stats[FilterOption.Changed], Is.EqualTo(1));
        }

        [Test]
        public void ShouldFilterSupervisorAnswersChangedAfterRecompletion()
        {
            var changedQuestion = TextSupervisor;
            var document = Create.Entity.QuestionnaireDocument(Guid.NewGuid(), null,
                Create.Entity.Group(Id.IdentityA.Id, "Group A", children: new IComposite[]
                {
                    Create.Entity.TextQuestion(changedQuestion.Id, scope: Main.Core.Entities.SubEntities.QuestionScope.Supervisor)
                }));
            var changedInterview = Create.AggregateRoot.StatefulInterview(Guid.NewGuid(), questionnaire: document);
            var interviewerId = Guid.NewGuid();
            var supervisorId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            changedInterview.Complete(interviewerId, "", now, null);
            changedInterview.Reject(supervisorId, "", now);
            changedInterview.Complete(interviewerId, "", now, null);
            changedInterview.AnswerTextQuestion(supervisorId, changedQuestion.Id, RosterVector.Empty, now, "supervisor edit");

            var results = Subject.Search(changedInterview, Create.Entity.PlainQuestionnaire(document),
                new[] { FilterOption.Changed }, 0, 100);

            AssertSearchReturnFollowingIds(results, changedQuestion);
            Assert.That(results.Stats[FilterOption.Changed], Is.EqualTo(1));
        }

        public static FilterTestCase[] TestCaseData =
        {
            new FilterTestCase(FilterOption.Flagged)
                .ExpectedQuestions(TextFlagged, TextInRosterFlagged, TextCommentFlaggedAnswered),
            new FilterTestCase(FilterOption.NotFlagged)
                .ExpectedQuestions(AllQuestionsBut(TextFlagged, TextInRosterFlagged, TextCommentFlaggedAnswered, StaticTextInvalid, StaticText)),
            new FilterTestCase(FilterOption.Answered)
                .ExpectedQuestions(TextCommentFlaggedAnswered, TextAnsweredInvalid),
            new FilterTestCase(FilterOption.NotAnswered)
                .ExpectedQuestions(AllQuestionsBut(TextCommentFlaggedAnswered, TextAnsweredInvalid, StaticTextInvalid, StaticText)),
            new FilterTestCase(FilterOption.Invalid)
                .ExpectedQuestions(StaticTextInvalid, TextAnsweredInvalid),
            new FilterTestCase(FilterOption.Valid)
                .ExpectedQuestions(AllQuestionsBut(StaticTextInvalid,TextAnsweredInvalid)),
            new FilterTestCase(FilterOption.ForSupervisor).ExpectedQuestions(TextSupervisor, TextSuper),
            new FilterTestCase(FilterOption.ForInterviewer)
                .ExpectedQuestions(AllQuestionsBut(TextSupervisor, TextSuper, StaticTextInvalid, StaticText)),
            new FilterTestCase(FilterOption.WithComments).ExpectedQuestions(TextComment, TextCommentFlaggedAnswered),
            new FilterTestCase(FilterOption.Changed)
                .ExpectedStats(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0),
            new FilterTestCase(FilterOption.Flagged, FilterOption.WithComments)
                .ExpectedQuestions(TextCommentFlaggedAnswered)
                .ExpectedStats(1, 0, 1, 0, 1, 1, 0, 0, 1, 0, 0),
            new FilterTestCase(FilterOption.Flagged, FilterOption.NotAnswered)
                .ExpectedQuestions(TextFlagged, TextInRosterFlagged)
                .ExpectedStats(2, 0, 0, 0, 2, 0, 2, 0, 2, 0, 0),
            new FilterTestCase(FilterOption.Flagged, FilterOption.Valid)
                .ExpectedQuestions(TextFlagged, TextInRosterFlagged, TextCommentFlaggedAnswered)
                .ExpectedStats(3, 0, 1, 0, 3, 1, 2, 0, 3, 0, 0),
            new FilterTestCase(FilterOption.NotFlagged, FilterOption.Invalid)
                .ExpectedQuestions(TextAnsweredInvalid)
                .ExpectedStats(0, 1, 0, 1, 0, 1, 0, 0, 1, 0, 0),
            new FilterTestCase(FilterOption.Valid, FilterOption.Invalid)
                .ExpectedQuestions(AllQuestions)
                .ExpectedStats(3, 5, 2, 2, 8, 2, 6, 2, 6, 0, 0),
            new FilterTestCase(FilterOption.Flagged, FilterOption.NotFlagged)
                .ExpectedQuestions(AllQuestionsBut(StaticTextInvalid, StaticText))
                .ExpectedStats(3, 5, 2, 1, 7, 2, 6, 2, 6, 0, 0),
            new FilterTestCase(FilterOption.Answered, FilterOption.NotAnswered)
                .ExpectedQuestions(AllQuestionsBut(StaticTextInvalid, StaticText))
                .ExpectedStats(3, 5, 2, 1, 7, 2, 6, 2, 6, 0, 0),
            new FilterTestCase(FilterOption.ForSupervisor, FilterOption.ForInterviewer)
                .ExpectedQuestions(AllQuestionsBut(StaticTextInvalid, StaticText))
                .ExpectedStats(3, 5, 2, 1, 7, 2, 6, 2, 6, 0, 0)
        };

        [TestCase(1, 2)]
        [TestCase(2, 8)]
        [TestCase(3, 5)]
        [TestCase(4, 5)]
        [TestCase(5, 5)]
        [TestCase(7, 5)]
        public void ShouldReturnConsistentSearchResultIds(int skip, int take)
        {
            var search = Subject.Search(interview, questionnaire, Array.Empty<FilterOption>(), skip, take);

            // no matter of what skip/take values provided result id should always point to same sectionId
            var map = new Dictionary<int, string>
            {
                {0, Id.IdentityA.ToString()},
                {1, Create.Identity(Id.gD, 1).ToString()},
                {2, Id.IdentityA.ToString()},
                {3, Id.IdentityB.ToString()}
            };

            foreach (var result in search.Results)
            {
                Assert.That(map[result.Id], Is.EqualTo(result.SectionId));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ShouldReturnRandomizedQuestionsInDisplayOrder(bool criticalOnly)
        {
            var sections = Enumerable.Range(1, 4).Select(sectionIndex =>
            {
                var questions = Enumerable.Range(1, 4).Select(questionIndex =>
                {
                    var question = Create.Entity.TextQuestion(
                        Guid.Parse($"00000000-0000-0000-0001-{sectionIndex * 10 + questionIndex:D12}"));
                    question.RandomizeOrder = true;
                    question.Properties = new QuestionProperties(false, false) { IsCritical = questionIndex % 2 == 0 };
                    return (IComposite)question;
                }).ToArray();
                var section = Create.Entity.Group(
                    Guid.Parse($"00000000-0000-0000-0000-{sectionIndex:D12}"), children: questions);
                section.RandomizeOrder = true;
                return section;
            }).ToArray();
            var document = Create.Entity.QuestionnaireDocument(children: sections);
            var questionnaire = Create.Entity.PlainQuestionnaire(document);
            var interview = Create.AggregateRoot.StatefulInterview(
                Guid.Parse("10000000-0000-0000-0000-000000000001"), questionnaire: document);
            var sectionOrder = interview.OrderForDisplay(null, sections.Select(section => Create.Identity(section.PublicKey))).ToArray();
            var expected = sectionOrder.SelectMany(section =>
                interview.OrderForDisplay(section, interview.GetGroup(section).Children
                    .Where(node => !criticalOnly || questionnaire.IsQuestionCritical(node.Identity.Id))
                    .Select(node => node.Identity))).ToArray();
            var original = sections.SelectMany(section => section.Children
                .Where(child => !criticalOnly || questionnaire.IsQuestionCritical(child.PublicKey))
                .Select(child => Create.Identity(child.PublicKey))).ToArray();
            Assert.That(expected, Is.Not.EqualTo(original));

            var flags = criticalOnly ? new[] { FilterOption.CriticalQuestions } : Array.Empty<FilterOption>();
            var searcher = new StatefulInterviewSearcher(
                Mock.Of<IInterviewFactory>(factory => factory.GetFlaggedQuestionIds(interview.Id) == Array.Empty<Identity>()),
                Mock.Of<IWebInterviewInterviewEntityFactory>());
            var results = searcher.Search(interview, questionnaire, flags, 0, 100);
            AssertSearchReturnFollowingIds(results, expected);

            var page = searcher.Search(interview, questionnaire, flags, 2, 3);
            AssertSearchReturnFollowingIds(page, expected.Skip(2).Take(3).ToArray());
            Assert.That(page.TotalCount, Is.EqualTo(expected.Length));
        }

        private void AssertSearchReturnFollowingIds(SearchResults search, params Identity[] ids)
        {
            var result = search.Results.SelectMany(r => r.Questions).Select(q => q.Target).ToArray();
            var expect = ids.Select(id => id.ToString()).ToArray();
            var message = "Result: " + string.Join(", ", result) + "\r\n" + "Expect: " + string.Join(", ", expect);
            Assert.That(result.ToArray(), Is.EqualTo(expect), message);
        }

        private static readonly FilterOption[] AllFilterOptions =
            Enum.GetValues(typeof(FilterOption)).Cast<FilterOption>().ToArray();
    }
}
