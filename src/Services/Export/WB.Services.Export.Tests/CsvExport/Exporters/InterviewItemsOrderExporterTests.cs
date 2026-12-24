using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using Newtonsoft.Json;
using NUnit.Framework;
using WB.Services.Export.CsvExport.Exporters;
using WB.Services.Export.Infrastructure;
using WB.Services.Export.Interview;
using WB.Services.Export.Interview.Entities;
using WB.Services.Export.Questionnaire;
using WB.Services.Export.Questionnaire.Services.Implementation;
using WB.Services.Infrastructure;
using WB.Services.Infrastructure.EventSourcing;

namespace WB.Services.Export.Tests.CsvExport.Exporters
{
    [TestFixture]
    [TestOf(typeof(InterviewItemsOrderExporter))]
    internal class InterviewItemsOrderExporterTests
    {
        private static readonly Guid SectionId = Id.gA;
        private static readonly Guid RosterId = Id.gB;
        private static readonly Guid NestedRosterId = Id.gC, StaticTextId = Id.g7;
        private static readonly Guid Q1 = Id.g1, Q2 = Id.g2, Q3 = Id.g3, Q4 = Id.g4, Q5 = Id.g5, Q6 = Id.g6;

        [Test]
        public void should_calculate_same_sort_keys_as_interview_applications()
        {
            // same values are asserted in WB.Tests.Unit RandomizedItemsOrderTests
            RandomizedItemsOrder.GetItemSortKey(0.5, Id.g1, new RosterVector(1, 2), Id.g2)
                .Should().Be(ItemSortKey);
            RandomizedItemsOrder.GetRosterInstanceSortKey(0.5, Id.g1, new RosterVector(3))
                .Should().Be(RosterInstanceSortKey);
        }

        internal const ulong ItemSortKey = 4518185135581417452UL;
        internal const ulong RosterInstanceSortKey = 11100533646074343573UL;

        [Test]
        public void should_not_create_files_when_questionnaire_has_no_randomization()
        {
            var questionnaire = Create.QuestionnaireDocument(variableName: "q",
                children: Create.Group(SectionId, "s", Create.TextQuestion(Q1), Create.TextQuestion(Q2)));

            var exporter = new InterviewItemsOrderExporter(Mock.Of<ICsvWriter>());

            exporter.Export(Create.QuestionnaireExportStructure(questionnaire), questionnaire, new List<InterviewEntity>(), Id.gF, "11-11-11-11").Should().BeEmpty();
            exporter.WriteHeaders(Create.QuestionnaireExportStructure(questionnaire), questionnaire, "base", "tab");
        }

        [Test]
        public void should_export_only_randomized_items_with_positions_starting_from_1_in_every_group()
        {
            var questionnaire = CreateQuestionnaire();
            var interviewId = Id.gF;
            var entities = CreateInterviewEntities(interviewId);

            var exporter = new InterviewItemsOrderExporter(Mock.Of<ICsvWriter>());

            var result = exporter.Export(Create.QuestionnaireExportStructure(questionnaire), questionnaire, entities, interviewId, "11-11-11-11");

            result.Keys.Should().Equal("rnd__order");
            var rows = result["rnd__order"].Where(r => r[3] == SectionId.FormatGuid()).ToList();

            rows.Should().OnlyContain(r => r.Length == 8 && r[0] == "11-11-11-11" && r[1] == interviewId.FormatGuid() && r[2] == "");
            rows.Select(r => r[6]).Should().NotContain(new[] { "q2", "q4" });

            var firstGroup = rows.Where(r => r[4] == "1").ToList();
            var expectedOrder = RandomizedItemsOrder
                .GetChildrenOrder(questionnaire, interviewId.GetRandomDouble(), questionnaire.Find<Group>(SectionId)!, RosterVector.Empty)
                .Select(x => x.PublicKey)
                .Where(x => x == Q1 || x == Q3 || x == StaticTextId)
                .Select(x => x.FormatGuid());
            firstGroup.Select(r => r[5]).Should().Equal(expectedOrder);
            firstGroup.Where(r => r[5] == StaticTextId.FormatGuid()).Select(r => r[6]).Should().Equal("");
            firstGroup.Select(r => r[7]).Should().Equal("1", "2", "3");

            var secondGroup = rows.Where(r => r[4] == "2").ToList();
            secondGroup.Select(r => r[5]).Should().Equal(RosterId.FormatGuid());
            secondGroup.Select(r => r[6]).Should().Equal("r");
            secondGroup.Select(r => r[7]).Should().Equal("1");

            rows.Should().HaveCount(4);
        }

        [Test]
        public void should_export_roster_instances_and_items_inside_roster_with_roster_level_keys()
        {
            var questionnaire = CreateQuestionnaire();
            var interviewId = Id.gF;
            var exporter = new InterviewItemsOrderExporter(Mock.Of<ICsvWriter>());

            var rows = exporter.Export(Create.QuestionnaireExportStructure(questionnaire), questionnaire, CreateInterviewEntities(interviewId), interviewId, "11-11-11-11")["rnd__order"]
                .Where(r => r[3] == RosterId.FormatGuid()).ToList();

            rows.Should().OnlyContain(r => r.Length == 8 && r[0] == "11-11-11-11" && r[1] == interviewId.FormatGuid());

            var instanceRows = rows.Where(r => r[5] == RosterId.FormatGuid()).ToList();
            instanceRows.Select(r => r[2]).Should().Equal("1", "2", "3");
            instanceRows.Should().OnlyContain(r => r[4] == "" && r[6] == "r");
            var expectedInstanceOrder = new[] { 1, 2, 3 }
                .OrderBy(x => RandomizedItemsOrder.GetRosterInstanceSortKey(interviewId.GetRandomDouble(), RosterId, new RosterVector(x)))
                .ToList();
            instanceRows.Select(r => r[7]).Should().Equal(new[] { 1, 2, 3 }
                .Select(x => (expectedInstanceOrder.IndexOf(x) + 1).ToString()));

            foreach (var code in new[] { 1, 2, 3 })
            {
                var itemRows = rows.Where(r => r[2] == code.ToString() && r[5] != RosterId.FormatGuid()).ToList();
                var expectedItems = RandomizedItemsOrder
                    .GetChildrenOrder(questionnaire, interviewId.GetRandomDouble(), questionnaire.Find<Group>(RosterId)!, new RosterVector(code))
                    .Select(x => x.PublicKey == Q5 ? "q5" : "q6");
                itemRows.Select(r => r[6]).Should().Equal(expectedItems);
                itemRows.Select(r => r[4]).Should().OnlyContain(g => g == "1");
                itemRows.Select(r => r[7]).Should().Equal("1", "2");
            }

            rows.Should().HaveCount(9);
        }

        [Test]
        public void should_keep_relative_order_of_roster_instances_when_one_is_removed()
        {
            var questionnaire = CreateQuestionnaire();
            var interviewId = Id.gF;
            var exporter = new InterviewItemsOrderExporter(Mock.Of<ICsvWriter>());

            List<string> GetInstancesInDisplayOrder(List<InterviewEntity> entities) =>
                exporter.Export(Create.QuestionnaireExportStructure(questionnaire), questionnaire, entities, interviewId, "key")["rnd__order"]
                    .Where(r => r[3] == RosterId.FormatGuid() && r[5] == RosterId.FormatGuid())
                    .OrderBy(r => int.Parse(r[7]))
                    .Select(r => r[2])
                    .ToList();

            var allInstances = GetInstancesInDisplayOrder(CreateInterviewEntities(interviewId));

            var remainingInstances = GetInstancesInDisplayOrder(CreateInterviewEntities(interviewId)
                .Where(e => !(e.Identity.RosterVector.Length == 1 && e.Identity.RosterVector.Last() == 2)).ToList());

            remainingInstances.Should().Equal(allInstances.Where(x => x != "2"));
        }

        [Test]
        public void should_produce_identical_data_on_repeated_exports()
        {
            var questionnaire = CreateQuestionnaire();
            var interviewId = Id.gF;
            var exporter = new InterviewItemsOrderExporter(Mock.Of<ICsvWriter>());

            var first = exporter.Export(Create.QuestionnaireExportStructure(questionnaire), questionnaire, CreateInterviewEntities(interviewId), interviewId, "key");
            var second = exporter.Export(Create.QuestionnaireExportStructure(questionnaire), questionnaire, CreateInterviewEntities(interviewId), interviewId, "key");

            second["rnd__order"].Should().BeEquivalentTo(first["rnd__order"], o => o.WithStrictOrdering());
        }

        [Test]
        public void should_write_one_header_for_all_randomized_levels()
        {
            var questionnaire = CreateQuestionnaire();
            var csvWriter = new Mock<ICsvWriter>();
            var exporter = new InterviewItemsOrderExporter(csvWriter.Object);

            exporter.WriteHeaders(Create.QuestionnaireExportStructure(questionnaire), questionnaire, "base", "tab");

            csvWriter.Verify(x => x.WriteData(System.IO.Path.Combine("base", "rnd__order.tab"),
                It.Is<IEnumerable<string[]>>(d => d.Single().SequenceEqual(new[]
                    { "interview__key", "interview__id", "id1", "parent__id", "rnd_group", "entity__id", "variable", "order" })),
                It.IsAny<string>()), Times.Once);
            csvWriter.VerifyNoOtherCalls();
        }

        [Test]
        public void should_use_parent_roster_id_columns_for_nested_roster_level()
        {
            var nestedQuestion = Create.TextQuestion(Q6, variable: "q6"); nestedQuestion.RandomizeOrder = true;
            var nestedRoster = Create.Roster(NestedRosterId, "nested", nestedQuestion, Create.TextQuestion(Q5, variable: "q5"));
            var questionnaire = Create.QuestionnaireDocument(variableName: "q",
                children: Create.Group(SectionId, "s", Create.Roster(RosterId, "r", nestedRoster)));

            var header = new InterviewItemsOrderExporter(Mock.Of<ICsvWriter>())
                .GetHeader(Create.QuestionnaireExportStructure(questionnaire));

            header.Should().Equal("interview__key", "interview__id", "id1", "id2", "parent__id", "rnd_group", "entity__id", "variable", "order");
        }

        [Test]
        public void should_write_header_for_randomized_sections_of_questionnaire()
        {
            var section1 = Create.Group(SectionId, "s1", Create.TextQuestion(Q1)); section1.RandomizeOrder = true;
            var section2 = Create.Group(Id.gD, "s2", Create.TextQuestion(Q2)); section2.RandomizeOrder = true;
            var questionnaire = Create.QuestionnaireDocument(variableName: "q", children: new[] { section1, section2 });
            var csvWriter = new Mock<ICsvWriter>();

            new InterviewItemsOrderExporter(csvWriter.Object)
                .WriteHeaders(Create.QuestionnaireExportStructure(questionnaire), questionnaire, "base", "tab");

            csvWriter.Verify(x => x.WriteData(System.IO.Path.Combine("base", "rnd__order.tab"),
                It.Is<IEnumerable<string[]>>(d => d.Single().SequenceEqual(new[]
                    { "interview__key", "interview__id", "parent__id", "rnd_group", "entity__id", "variable", "order" })),
                It.IsAny<string>()), Times.Once);

            var entities = new List<InterviewEntity>
            {
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(SectionId)),
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(Id.gD))
            };
            var rows = new InterviewItemsOrderExporter(csvWriter.Object)
                .Export(Create.QuestionnaireExportStructure(questionnaire), questionnaire, entities, Id.gF, "key")["rnd__order"];
            rows.Should().OnlyContain(row => row[2] == questionnaire.PublicKey.FormatGuid() && row[3] == "1");
            rows.Select(row => row[4]).Should().BeEquivalentTo(SectionId.FormatGuid(), Id.gD.FormatGuid());
            rows.Select(row => row[5]).Should().BeEquivalentTo("s1", "s2");
        }

        [Test]
        public void should_export_nested_roster_coordinates_and_unnamed_section()
        {
            var q = Create.TextQuestion(Q6, variable: "q6"); q.RandomizeOrder = true;
            var nested = Create.Roster(NestedRosterId, "nested", q);
            nested.RandomizeOrder = true;
            var unnamed = Create.Group(Id.gD, null, nested); unnamed.RandomizeOrder = true;
            var questionnaire = Create.QuestionnaireDocument(variableName: "q",
                children: Create.Group(SectionId, "s", Create.Roster(RosterId, "r", unnamed)));
            var entities = new List<InterviewEntity>
            {
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(SectionId)),
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(RosterId, 3)),
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(Id.gD, 3)),
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(NestedRosterId, 3, 5)),
                Create.InterviewEntity(Id.gF, EntityType.Question, Create.Identity(Q6, 3, 5))
            };

            var rows = new InterviewItemsOrderExporter(Mock.Of<ICsvWriter>())
                .Export(Create.QuestionnaireExportStructure(questionnaire), questionnaire, entities, Id.gF, "key")["rnd__order"];

            rows.Should().Contain(row => row[2] == "3" && row[3] == "" && row[4] == RosterId.FormatGuid()
                && row[6] == Id.gD.FormatGuid() && row[7] == "");
            rows.Should().Contain(row => row[2] == "3" && row[3] == "5" && row[4] == NestedRosterId.FormatGuid()
                && row[5] == "" && row[6] == NestedRosterId.FormatGuid() && row[7] == "nested");
            rows.Should().Contain(row => row[2] == "3" && row[3] == "5" && row[4] == NestedRosterId.FormatGuid()
                && row[5] == "1" && row[6] == Q6.FormatGuid() && row[7] == "q6");
        }

        [Test]
        public void should_only_export_nested_roster_items_for_parents_with_visible_instances()
        {
            var nested = Create.Roster(NestedRosterId, "nested", Create.TextQuestion(Q6, variable: "q6"));
            nested.RandomizeOrder = true;
            nested.HideIfDisabled = true;
            var questionnaire = Create.QuestionnaireDocument(variableName: "q",
                children: Create.Group(SectionId, "s", Create.Roster(RosterId, "r", nested)));
            var entities = new List<InterviewEntity>
            {
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(SectionId)),
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(RosterId, 1)),
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(RosterId, 2)),
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(NestedRosterId, 1, 5), isEnabled: false),
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(NestedRosterId, 2, 5)),
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(NestedRosterId, 2, 6))
            };

            var rows = new InterviewItemsOrderExporter(Mock.Of<ICsvWriter>())
                .Export(Create.QuestionnaireExportStructure(questionnaire), questionnaire, entities, Id.gF, "key")["rnd__order"];

            rows.Where(row => row[4] == RosterId.FormatGuid()).Select(row => row[2]).Should().Equal("2");
            rows.Where(row => row[4] == NestedRosterId.FormatGuid()).Select(row => row[3]).Should().Equal("5", "6");
        }

        [Test]
        public void should_not_overwrite_data_file_with_reserved_order_name()
        {
            var question = Create.TextQuestion(Q1, variable: "q1"); question.RandomizeOrder = true;
            var questionnaire = Create.QuestionnaireDocument(variableName: "rnd__order",
                children: Create.Group(SectionId, "s", question));
            var csvWriter = new Mock<ICsvWriter>();
            var exporter = new InterviewItemsOrderExporter(csvWriter.Object);

            Action write = () => exporter.WriteHeaders(Create.QuestionnaireExportStructure(questionnaire), questionnaire, "base", "tab");

            write.Should().Throw<InvalidOperationException>();
            csvWriter.VerifyNoOtherCalls();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void should_include_disabled_items_and_roster_instances_only_when_not_hidden(bool hideIfDisabled)
        {
            var question = Create.TextQuestion(Q1, variable: "q1");
            question.RandomizeOrder = true;
            question.HideIfDisabled = hideIfDisabled;
            var text = Create.StaticText(StaticTextId);
            text.RandomizeOrder = true;
            text.HideIfDisabled = hideIfDisabled;
            var nestedQuestion = Create.TextQuestion(Q2, variable: "q2");
            nestedQuestion.RandomizeOrder = true;
            var roster = Create.Roster(RosterId, "r", nestedQuestion);
            roster.RandomizeOrder = true;
            roster.HideIfDisabled = hideIfDisabled;
            var section = Create.Group(SectionId, "s", question, text, roster);
            section.RandomizeOrder = true;
            section.HideIfDisabled = hideIfDisabled;
            var questionnaire = Create.QuestionnaireDocument(variableName: "q", children: section);
            var entities = new List<InterviewEntity>
            {
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(SectionId), isEnabled: false),
                Create.InterviewEntity(Id.gF, EntityType.Question, Create.Identity(Q1), isEnabled: false),
                Create.InterviewEntity(Id.gF, EntityType.StaticText, Create.Identity(StaticTextId), isEnabled: false),
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(RosterId, 1), isEnabled: false),
                Create.InterviewEntity(Id.gF, EntityType.Question, Create.Identity(Q2, 1), isEnabled: false)
            };

            var rows = new InterviewItemsOrderExporter(Mock.Of<ICsvWriter>())
                .Export(Create.QuestionnaireExportStructure(questionnaire), questionnaire, entities, Id.gF, "key")["rnd__order"];

            if (hideIfDisabled)
                rows.Should().BeEmpty();
            else
            {
                rows.Select(row => row[5]).Should().BeEquivalentTo(
                    SectionId.FormatGuid(), Q1.FormatGuid(), StaticTextId.FormatGuid(),
                    RosterId.FormatGuid(), RosterId.FormatGuid(), Q2.FormatGuid());
                rows.Where(row => row[3] == SectionId.FormatGuid()).Select(row => row[7])
                    .Should().Equal("1", "2", "3");
            }
        }

        [Test]
        public void should_apply_questionnaire_flat_roster_and_cascading_hide_rules()
        {
            var source = Create.TextQuestion(Q1, variable: "source");
            source.HideIfDisabled = true;
            var cascading = Create.TextQuestion(Q2, variable: "cascade");
            cascading.RandomizeOrder = true;
            cascading.CascadeFromQuestionId = Q1;
            var flatQuestion = Create.TextQuestion(Q3, variable: "flat");
            flatQuestion.RandomizeOrder = true;
            var roster = Create.Roster(RosterId, "r", flatQuestion);
            roster.DisplayMode = RosterDisplayMode.Flat;
            roster.HideIfDisabled = true;
            var questionnaire = Create.QuestionnaireDocument(variableName: "q",
                children: Create.Group(SectionId, "s", source, cascading, roster));
            var entities = new List<InterviewEntity>
            {
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(SectionId)),
                Create.InterviewEntity(Id.gF, EntityType.Question, Create.Identity(Q1)),
                Create.InterviewEntity(Id.gF, EntityType.Question, Create.Identity(Q2), isEnabled: false),
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(RosterId, 1)),
                Create.InterviewEntity(Id.gF, EntityType.Question, Create.Identity(Q3, 1), isEnabled: false)
            };
            var exporter = new InterviewItemsOrderExporter(Mock.Of<ICsvWriter>());
            var structure = Create.QuestionnaireExportStructure(questionnaire);

            exporter.Export(structure, questionnaire, entities, Id.gF, "key")["rnd__order"].Should().BeEmpty();

            source.HideIfDisabled = false;
            roster.HideIfDisabled = false;
            exporter.Export(structure, questionnaire, entities, Id.gF, "key")["rnd__order"]
                .Select(row => row[5]).Should().BeEquivalentTo(Q2.FormatGuid(), Q3.FormatGuid());

            questionnaire.HideIfDisabled = true;
            exporter.Export(structure, questionnaire, entities, Id.gF, "key")["rnd__order"].Should().BeEmpty();
        }

        [Test]
        public void should_filter_individual_disabled_items_and_keep_enabled_items()
        {
            var questionnaire = CreateQuestionnaire();
            var section = questionnaire.Find<Group>(SectionId)!;
            var question = questionnaire.Find<Question>(Q1)!;
            var text = questionnaire.Find<StaticText>(StaticTextId)!;
            var roster = questionnaire.Find<Group>(RosterId)!;
            question.HideIfDisabled = true;
            text.HideIfDisabled = true;
            roster.HideIfDisabled = true;
            var entities = CreateInterviewEntities(Id.gF);
            entities.Single(e => e.Identity.Equals(Create.Identity(Q1))).IsEnabled = false;
            entities.Single(e => e.Identity.Equals(Create.Identity(StaticTextId))).IsEnabled = false;
            entities.Single(e => e.Identity.Equals(Create.Identity(RosterId, 1))).IsEnabled = false;

            var rows = new InterviewItemsOrderExporter(Mock.Of<ICsvWriter>())
                .Export(Create.QuestionnaireExportStructure(questionnaire), questionnaire, entities, Id.gF, "key")["rnd__order"];

            rows.Where(row => row[3] == section.PublicKey.FormatGuid())
                .Select(row => row[5]).Should().BeEquivalentTo(Q3.FormatGuid(), RosterId.FormatGuid());
            rows.Where(row => row[3] == RosterId.FormatGuid() && row[5] == RosterId.FormatGuid())
                .Select(row => row[2]).Should().BeEquivalentTo("2", "3");
            rows.Should().NotContain(row => row[3] == RosterId.FormatGuid() && row[2] == "1");
        }

        [Test]
        public void should_infer_context_from_disabled_descendants_without_inventing_missing_sections()
        {
            var question = Create.TextQuestion(Q1, variable: "q1");
            question.RandomizeOrder = true;
            var section = Create.Group(SectionId, "s", Create.Group(Id.gD, "sub", question));
            section.RandomizeOrder = true;
            var absentSection = Create.Group(Id.gE, "absent", Create.TextQuestion(Q2));
            absentSection.RandomizeOrder = true;
            var questionnaire = Create.QuestionnaireDocument(variableName: "q", children: new[] { section, absentSection });
            var entities = new List<InterviewEntity>
            {
                Create.InterviewEntity(Id.gF, EntityType.Question, Create.Identity(Q1), isEnabled: false)
            };

            var rows = new InterviewItemsOrderExporter(Mock.Of<ICsvWriter>())
                .Export(Create.QuestionnaireExportStructure(questionnaire), questionnaire, entities, Id.gF, "key")["rnd__order"];

            rows.Select(row => row[4]).Should().BeEquivalentTo(SectionId.FormatGuid(), Q1.FormatGuid());
        }

        [Test]
        public void should_use_container_enablement_even_when_all_descendants_are_disabled()
        {
            var child = Create.Group(Id.gD, "child", Create.TextQuestion(Q1, variable: "q1"));
            child.HideIfDisabled = true;
            var section = Create.Group(SectionId, "s", child);
            section.RandomizeOrder = true;
            section.HideIfDisabled = true;
            var questionnaire = Create.QuestionnaireDocument(variableName: "q", children: section);
            var entities = new List<InterviewEntity>
            {
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(SectionId)),
                Create.InterviewEntity(Id.gF, EntityType.Section, Create.Identity(Id.gD), isEnabled: false),
                Create.InterviewEntity(Id.gF, EntityType.Question, Create.Identity(Q1), isEnabled: false)
            };
            var exporter = new InterviewItemsOrderExporter(Mock.Of<ICsvWriter>());
            var structure = Create.QuestionnaireExportStructure(questionnaire);

            exporter.Export(structure, questionnaire, entities, Id.gF, "key")["rnd__order"]
                .Select(row => row[4]).Should().Equal(SectionId.FormatGuid());
            entities[0].IsEnabled = false;
            exporter.Export(structure, questionnaire, entities, Id.gF, "key")["rnd__order"].Should().BeEmpty();
        }

        [Test]
        public void should_deserialize_visibility_settings_from_questionnaire_json()
        {
            var settings = new JsonSerializerSettings
            {
                SerializationBinder = new QuestionnaireDocumentSerializationBinder(),
                TypeNameHandling = TypeNameHandling.Auto
            };
            var json = @"{ 'HideIfDisabled': true, 'Children': [
                { '$type': 'Group', 'HideIfDisabled': true, 'DisplayMode': 1, 'Children': [
                    { '$type': 'TextQuestion', 'HideIfDisabled': true, 'CascadeFromQuestionId': '11111111-1111-1111-1111-111111111111' },
                    { '$type': 'StaticText', 'HideIfDisabled': true }
                ] }
            ] }";

            var questionnaire = JsonConvert.DeserializeObject<QuestionnaireDocument>(json, settings)!;
            var group = questionnaire.Children.OfType<Group>().Single();
            questionnaire.HideIfDisabled.Should().BeTrue();
            group.HideIfDisabled.Should().BeTrue();
            group.DisplayMode.Should().Be(RosterDisplayMode.Flat);
            group.Children.OfType<Question>().Single().HideIfDisabled.Should().BeTrue();
            group.Children.OfType<Question>().Single().CascadeFromQuestionId.Should().Be(Guid.Parse("11111111-1111-1111-1111-111111111111"));
            group.Children.OfType<Question>().Single().GetParent().Should().BeSameAs(group);
            group.Children.OfType<StaticText>().Single().HideIfDisabled.Should().BeTrue();
        }

        private static QuestionnaireDocument CreateQuestionnaire()
        {
            var q5 = Create.TextQuestion(Q5, variable: "q5"); q5.RandomizeOrder = true;
            var q6 = Create.TextQuestion(Q6, variable: "q6"); q6.RandomizeOrder = true;
            var roster = Create.Roster(RosterId, "r", q5, q6);
            roster.RandomizeOrder = true;

            var q1 = Create.TextQuestion(Q1, variable: "q1"); q1.RandomizeOrder = true;
            var q2 = Create.TextQuestion(Q2, variable: "q2"); q2.RandomizeOrder = true; q2.HideIfDisabled = true;
            var q3 = Create.TextQuestion(Q3, variable: "q3"); q3.RandomizeOrder = true;
            var staticText = Create.StaticText(StaticTextId); staticText.RandomizeOrder = true;
            var q4 = Create.TextQuestion(Q4, variable: "q4");

            return Create.QuestionnaireDocument(variableName: "q",
                children: Create.Group(SectionId, "s", q1, q2, q3, staticText, q4, roster));
        }

        private static List<InterviewEntity> CreateInterviewEntities(Guid interviewId)
        {
            var entities = new List<InterviewEntity>
            {
                Create.InterviewEntity(interviewId, EntityType.Section, Create.Identity(SectionId)),
                Create.InterviewEntity(interviewId, EntityType.Question, Create.Identity(Q1)),
                Create.InterviewEntity(interviewId, EntityType.Question, Create.Identity(Q2), isEnabled: false),
                Create.InterviewEntity(interviewId, EntityType.Question, Create.Identity(Q3)),
                Create.InterviewEntity(interviewId, EntityType.StaticText, Create.Identity(StaticTextId)),
                Create.InterviewEntity(interviewId, EntityType.Question, Create.Identity(Q4)),
            };

            foreach (var code in new[] { 1, 2, 3 })
            {
                entities.Add(Create.InterviewEntity(interviewId, EntityType.Section, Create.Identity(RosterId, code)));
                entities.Add(Create.InterviewEntity(interviewId, EntityType.Question, Create.Identity(Q5, code)));
                entities.Add(Create.InterviewEntity(interviewId, EntityType.Question, Create.Identity(Q6, code)));
            }

            return entities;
        }
    }
}
