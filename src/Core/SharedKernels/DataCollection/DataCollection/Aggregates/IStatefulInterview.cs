using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using WB.Core.SharedKernels.DataCollection.Implementation.Aggregates;
using WB.Core.SharedKernels.DataCollection.Implementation.Aggregates.InterviewEntities;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Core.SharedKernels.DataCollection.ValueObjects.Interview;

namespace WB.Core.SharedKernels.DataCollection.Aggregates
{
    public interface IStatefulInterview
    {
        DateTimeOffset? StartedDate { get; }
        DateTimeOffset? CompletedDate { get; }
        QuestionnaireIdentity QuestionnaireIdentity { get; }
        string QuestionnaireId { get; }
        InterviewStatus Status { get; }
        InterviewMode Mode { get; }
        bool IsDeleted { get; }
        bool WasCompleted { get; }
        bool WasRejected { get; }
        Guid Id { get; }
        string InterviewerCompleteComment { get; }
        string SupervisorRejectComment { get; }
        
        string GetAnswerAsString(Identity questionIdentity, CultureInfo cultureInfo = null);
        string GetVariableValueAsString(Identity variableIdentity);

        string Language { get; }

        bool IsCoverPageSupported();

        bool HasErrors { get; }
        bool IsCompleted { get; }

        bool HasEditableIdentifyingQuestions { get; }

        bool ReceivedByInterviewer { get; }

        InterviewTreeGroup GetGroup(Identity identity);
        InterviewTreeRoster GetRoster(Identity identity);
        
        InterviewTreeVariable GetVariable(Identity identity);

        InterviewTreeGpsQuestion GetGpsQuestion(Identity identity);

        InterviewTreeDateTimeQuestion GetDateTimeQuestion(Identity identity);

        InterviewTreeMultimediaQuestion GetMultimediaQuestion(Identity identity);

        InterviewTreeQRBarcodeQuestion GetQRBarcodeQuestion(Identity identity);

        InterviewTreeTextListQuestion GetTextListQuestion(Identity identity);

        InterviewTreeSingleLinkedToRosterQuestion GetLinkedSingleOptionQuestion(Identity identity);

        InterviewTreeMultiOptionQuestion GetMultiOptionQuestion(Identity identity);

        InterviewTreeMultiLinkedToRosterQuestion GetLinkedMultiOptionQuestion(Identity identity);

        InterviewTreeIntegerQuestion GetIntegerQuestion(Identity identity);

        InterviewTreeDoubleQuestion GetDoubleQuestion(Identity identity);

        InterviewTreeTextQuestion GetTextQuestion(Identity identity);

        InterviewTreeSingleOptionQuestion GetSingleOptionQuestion(Identity identity);

        InterviewTreeYesNoQuestion GetYesNoQuestion(Identity identity);

        InterviewTreeMultiOptionLinkedToListQuestion GetMultiOptionLinkedToListQuestion(Identity identity);

        InterviewTreeSingleOptionLinkedToListQuestion GetSingleOptionLinkedToListQuestion(Identity identity);

        InterviewTreeAreaQuestion GetAreaQuestion(Identity identity);

        InterviewTreeAudioQuestion GetAudioQuestion(Identity identity);

        InterviewTreeQuestion GetQuestion(Identity identity);

        bool IsQuestionChangedSinceLastRejection(Identity identity);

        InterviewTreeStaticText GetStaticText(Identity identity);

        bool HasGroup(Identity group);

        bool IsEntityValid(Identity identity);
        bool IsEntityPlausible(Identity identity);

        IEnumerable<string> GetFailedValidationMessages(Identity questionOrStaticTextId, string defaultErrorMessageFallback);

        IEnumerable<string> GetFailedWarningMessages(Identity identity, string defaultText);

        bool IsEnabled(Identity entityIdentity);

        bool WasAnswered(Identity entityIdentity);

        List<AnswerComment> GetQuestionComments(Identity entityIdentity, bool includeResolved = false);

        string GetRosterTitle(Identity rosterIdentity);

        string GetTitleText(Identity entityIdentity);
        string GetBrowserReadyTitleHtml(Identity entityIdentity);

        string GetBrowserReadyInstructionsHtml(Identity entityIdentity);

        IEnumerable<string> GetParentRosterTitlesWithoutLast(Identity questionIdentity);

        IEnumerable<string> GetParentRosterTitlesWithoutLastForRoster(Identity rosterIdentity);

        int CountEnabledQuestions(Identity group);

        int GetGroupsInGroupCount(Identity group);

        int CountEnabledAnsweredQuestions(Identity group);

        int CountEnabledInvalidQuestionsAndStaticTexts(Identity group);

        bool HasEnabledInvalidQuestionsAndStaticTexts(Identity group);

        bool HasUnansweredQuestions(Identity group);

        Identity GetParentGroup(Identity groupOrQuestion);
        Identity[] GetParentGroups(Identity groupOrQuestion);

        IEnumerable<Identity> GetChildQuestions(Identity groupIdentity);

        IEnumerable<Identity> GetEnabledSubgroupsAndRosters(Identity group);

        IEnumerable<InterviewTreeGroup> GetAllEnabledGroupsAndRosters();

        IEnumerable<InterviewTreeGroup> GetAllGroupsAndRosters();

        IEnumerable<InterviewTreeGroup> GetAllGroupsAndRostersInDisplayOrder();

        Guid CurrentResponsibleId { get; }

        Guid SupervisorId { get; }

        IEnumerable<InterviewTreeSection> GetEnabledSections();

        int CountActiveAnsweredQuestionsInInterview();
        int CountActiveQuestionsInInterview();
        int CountInvalidEntitiesInInterview();

        int CountActiveAnsweredQuestionsInInterviewForSupervisor();
        int CountActiveQuestionsInInterviewForSupervisor();
        int CountInvalidEntitiesInInterviewForSupervisor();

        int CountAllEnabledQuestions();
        int CountAllEnabledAnsweredQuestions();
        int CountAllInvalidEntities();

        object GetVariableValueByOrDeeperRosterLevel(Guid variableId, RosterVector variableRosterVector);

        IEnumerable<Identity> GetInvalidEntitiesInInterview();
        IEnumerable<Identity> GetInvalidEntitiesInInterviewForSupervisor();

        bool IsFirstEntityBeforeSecond(Identity first, Identity second);

        List<CategoricalOption> GetTopFilteredOptionsForQuestion(Identity question, int? parentQuestionValue, string filter, int sliceSize, int[] excludedOptionIds);

        bool DoesCascadingQuestionHaveMoreOptionsThanThreshold(Identity question, int threshold);

        CategoricalOption GetOptionForQuestionWithoutFilter(Identity question, int value, int? parentQuestionValue = null);

        CategoricalOption GetOptionForQuestionWithFilter(Identity question, string value, int? parentQuestionValue = null);

        IEnumerable<Identity> GetCommentedBySupervisorQuestionsVisibleToInterviewer();

        IEnumerable<Identity> GetCommentedBySupervisorNonResolvedQuestions();

        IEnumerable<Identity> GetAllCommentedEnabledQuestions();

        string GetLastSupervisorComment();

        List<Identity> GetRosterInstances(Identity parentIdentity, Guid rosterId);

        InterviewTreeQuestion FindQuestionInQuestionBranch(Guid entityId, Identity questionIdentity);

        IEnumerable<Identity> FindQuestionsFromSameOrDeeperLevel(Guid entityId, Identity questionIdentity);

        bool IsQuestionPrefilled(Identity entityIdentity);

        string GetLinkedOptionTitle(Identity linkedQuestionIdentity, RosterVector option);
        
        IEnumerable<Identity> GetUnderlyingInterviewerEntities(Identity sectionId = null, bool includeVariables = false, bool includeNonInterviewerQuestions = false);

        IEnumerable<Identity> GetUnderlyingEntitiesForReview(Identity sectionId);

        IEnumerable<Identity> GetUnderlyingEntitiesForReviewRecursive(Identity sectionId);

        /// <summary>
        /// Sorts children of <paramref name="parentIdentity"/> (or sections when it is <c>null</c>) in display order,
        /// taking into account deterministic randomization of questionnaire items and roster instances.
        /// </summary>
        IEnumerable<Identity> OrderForDisplay(Identity parentIdentity, IEnumerable<Identity> children);

        IEnumerable<IInterviewTreeNode> GetAllInterviewNodes();

        IEnumerable<IInterviewTreeNode> GetAllInterviewNodesInDisplayOrder();

        IEnumerable<Identity> GetAllIdentitiesForEntityId(Guid id);
        IEnumerable<Identity> FindEntity(Guid id);

        bool AcceptsInterviewerAnswers();
        bool AcceptsCAWIAnswers();

        IReadOnlyCollection<IInterviewTreeNode> GetAllSections();

        bool IsReadOnlyQuestion(Identity identity);

        InterviewKey GetInterviewKey();

        int? GetAssignmentId();

        bool IsParentOf(Identity parentIdentity, Identity childIdentity);

        bool IsAnswerProtected(Identity questionIdentity, decimal value);

        bool? GetIsAudioRecordingEnabled();

        string[] GetAudioAuditScope();

        Guid? GetAttachmentForEntity(Identity entityId);

        string GetAttachmentForEntityOption(Identity entityId, int optionValue, int? parentValue);

        InterviewSimpleStatus GetInterviewSimpleStatus(bool includingSupervisorEntities);
        IEnumerable<Identity> GetNeighboringQuestionIdentities(Identity identity);

        IEnumerable<Guid> CollectInvalidCriticalRules();
        
        IEnumerable<Identity> GetAllUnansweredCriticalQuestions();
        IEnumerable<Identity> GetAllUnansweredQuestions(bool forSupervisor);
        
        string GetCriticalRuleMessage(Guid criticalityConditionId);

        IEnumerable<Guid> GetFailedCriticalRules();
    }
}
