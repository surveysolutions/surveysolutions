using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.Infrastructure.PlainStorage;
using WB.Core.SharedKernels.DataCollection;
using WB.Core.SharedKernels.DataCollection.Aggregates;
using WB.Core.SharedKernels.DataCollection.Implementation.Aggregates.InterviewEntities;
using WB.Core.SharedKernels.DataCollection.Implementation.Aggregates.InterviewEntities.Answers;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.DataCollection.ValueObjects.Interview;
using WB.Core.SharedKernels.SurveySolutions.Documents;
using WB.Enumerator.Native.WebInterview.Models;
using GpsAnswer = WB.Core.SharedKernels.DataCollection.Implementation.Aggregates.InterviewEntities.Answers.GpsAnswer;

namespace WB.Enumerator.Native.WebInterview.Controllers
{
    public abstract class InterviewDataController : ControllerBase
    {
        private readonly IQuestionnaireStorage questionnaireRepository;
        private readonly IStatefulInterviewRepository statefulInterviewRepository;
        private readonly IWebInterviewNotificationService webInterviewNotificationService;
        private readonly IWebInterviewInterviewEntityFactory interviewEntityFactory;
        private readonly IQuestionnaireSettings questionnaireSettings;

        protected abstract bool IncludeVariables { get; }
        protected abstract bool IncludeNonInterviewerQuestions { get; }
        protected abstract bool IncludeVariableName { get; }

        public InterviewDataController(IQuestionnaireStorage questionnaireRepository,
            IStatefulInterviewRepository statefulInterviewRepository,
            IWebInterviewNotificationService webInterviewNotificationService,
            IWebInterviewInterviewEntityFactory interviewEntityFactory,
            IQuestionnaireSettings questionnaireSettings)
        {
            this.questionnaireRepository = questionnaireRepository;
            this.statefulInterviewRepository = statefulInterviewRepository;
            this.webInterviewNotificationService = webInterviewNotificationService;
            this.interviewEntityFactory = interviewEntityFactory;
            this.questionnaireSettings = questionnaireSettings;
        }

        protected virtual bool IsReviewMode() => false;

        protected virtual bool IsCurrentUserObserving() => false;

        private static InterviewEntityWithType[] ActionButtonsDefinition { get; } = {
            new InterviewEntityWithType
            {
                Identity = @"NavigationButton",
                EntityType = InterviewEntityType.NavigationButton.ToString()
            }
        };

        protected IQuestionnaire GetCallerQuestionnaire(QuestionnaireIdentity questionnaireIdentity, string translation = null)
        {
            return questionnaireRepository.GetQuestionnaire(questionnaireIdentity, translation);
        }

        protected IStatefulInterview GetCallerInterview(Guid interviewId)
        {
            return statefulInterviewRepository.Get(interviewId.FormatGuid());
        }

        public virtual LanguageInfo GetLanguageInfo(Guid interviewId)
        {
            var statefulInterview = this.GetCallerInterview(interviewId);
            if (statefulInterview == null) return null;

            var questionnaire = this.GetCallerQuestionnaire(statefulInterview.QuestionnaireIdentity);
            
            return new LanguageInfo
            {
                OriginalLanguageName = string.IsNullOrEmpty(questionnaire.DefaultLanguageName) ? Resources.WebInterview.Original_Language : questionnaire.DefaultLanguageName,
                Languages = questionnaire.GetTranslationLanguages(),
                CurrentLanguage = statefulInterview.Language
            };
        }

        public virtual InterviewInfo GetInterviewDetails(Guid interviewId)
        {
            var statefulInterview = this.GetCallerInterview(interviewId);
            if (statefulInterview == null) return null;

            var questionnaire = this.GetCallerQuestionnaire(statefulInterview.QuestionnaireIdentity, statefulInterview.Language);
        
            return new InterviewInfo
            {
                QuestionnaireTitle = IsReviewMode()
                    ? string.Format(Resources.WebInterview.QuestionnaireNameFormat, questionnaire.Title, questionnaire.Version)
                    : questionnaire.Title,
                FirstSectionId = GetSectionsInDisplayOrder(statefulInterview, questionnaire).FirstOrDefault()?.Id.FormatGuid(),
                QuestionnaireVersion = questionnaire.Version,
                InterviewKey = statefulInterview.GetInterviewKey().ToString(),
                InterviewCannotBeChanged = 
                    statefulInterview.ReceivedByInterviewer 
                    || statefulInterview.Status == InterviewStatus.ApprovedByHeadquarters
                    || this.IsCurrentUserObserving(),
                CanAddComments = statefulInterview.Status != InterviewStatus.ApprovedByHeadquarters && !this.IsCurrentUserObserving(),
                ReceivedByInterviewer = statefulInterview.ReceivedByInterviewer,
                IsCurrentUserObserving = this.IsCurrentUserObserving(),
                DoesBrokenPackageExist = false,
                DoesSupportCriticality =  questionnaire.DoesSupportCriticality(),
                CriticalityLevel = questionnaireSettings.GetCriticalityLevel(statefulInterview.QuestionnaireIdentity),
            };
        }
        
        public virtual CriticalityCheckResult GetCriticalityChecks(Guid interviewId)
        {
            int count = 30;
            
            var interview = statefulInterviewRepository.GetOrThrow(interviewId.FormatGuid());
            var criticalityLevel = questionnaireSettings.GetCriticalityLevel(interview.QuestionnaireIdentity);
            if (criticalityLevel == null || criticalityLevel == CriticalityLevel.Ignore)
                return new CriticalityCheckResult();
            
            var questionnaire = questionnaireRepository.GetQuestionnaireOrThrow(interview.QuestionnaireIdentity, interview.Language);

            var collectInvalidCriticalRules = interview.CollectInvalidCriticalRules().ToList();
            var failedCriticalRules = collectInvalidCriticalRules
                .Select(ruleId =>
                {
                    var message = interviewEntityFactory.GetCriticalRuleMessage(ruleId, interview, questionnaire, IsReviewMode());
                    return new CriticalRuleResult()
                    {
                        Id = ruleId.FormatGuid(),
                        Title = message,
                    };
                })
                .Take(count)
                .ToArray();

            var allUnansweredCriticalQuestions = interview.GetAllUnansweredCriticalQuestions().ToList();
            var unansweredCriticalQuestions = allUnansweredCriticalQuestions
                .Select(identity => GetQuestionReference<CriticalQuestionCheck>(interview, questionnaire, identity))
                .Take(count - failedCriticalRules.Length)
                .ToArray();

            return new CriticalityCheckResult()
            {
                FailedCriticalRules = failedCriticalRules,
                FailedCriticalRulesTotal = collectInvalidCriticalRules.Count,
                UnansweredCriticalQuestions = unansweredCriticalQuestions,
                UnansweredCriticalQuestionsTotal = allUnansweredCriticalQuestions.Count
            };
        }

        public virtual bool IsEnabled(Guid interviewId, string id)
        {
            if (id == null) throw new ArgumentNullException(nameof(id));
            var statefulInterview = this.GetCallerInterview(interviewId);
            return statefulInterview.IsEnabled(Identity.Parse(id));
        }

        public virtual InterviewSimpleStatus GetInterviewStatus(Guid interviewId)
        {
            var interview = this.GetCallerInterview(interviewId);
            if (interview == null) return new InterviewSimpleStatus(){ Status = GroupStatus.StartedInvalid };

            return interview.GetInterviewSimpleStatus(IsReviewMode());
        }

        private IdentifyingEntity GetIdentifyingEntity(Guid entityId, IStatefulInterview interview, IQuestionnaire questionnaire)
        {
            var entityIdentity = new Identity(entityId, RosterVector.Empty);
            var entityType = this.interviewEntityFactory.GetEntityType(entityIdentity, questionnaire, interview, IsReviewMode(), IncludeVariables);

            if (entityType == InterviewEntityType.Variable)
            {
                var variable = interview.GetVariable(entityIdentity);

                return new IdentifyingVariable()
                {
                    EntityType = entityType.ToString(),
                    Identity = entityIdentity.ToString(),
                    Title = variable.Title.BrowserReadyText,
                };
            }

            if (entityType == InterviewEntityType.StaticText)
            {
                var staticText = interview.GetStaticText(entityIdentity);
                return new IdentifyingStaticText()
                {
                    EntityType = entityType.ToString(),
                    Identity = entityIdentity.ToString(),
                    Title = staticText.Title.BrowserReadyText,
                };
            }

            var result = new IdentifyingQuestion();
            result.EntityType = entityType.ToString();
            var questionIdentity = entityIdentity;
            result.Identity = questionIdentity.ToString();
            var interviewQuestion = interview.GetQuestion(questionIdentity);

            result.IsReadonly = interviewQuestion.IsReadonly;
            result.Title = interviewQuestion.Title.BrowserReadyText;
            //result.Instructions = interviewQuestion.Instructions.BrowserReadyText;

            if (entityType == InterviewEntityType.Gps)
            {
                GpsAnswer questionAnswer = interviewQuestion.GetAsInterviewTreeGpsQuestion().GetAnswer();
                string answer = questionAnswer?.Value != null ? $@"{questionAnswer.Value.Latitude},{questionAnswer.Value.Longitude}" : null;
                result.Answer = answer;
            }
            else if (entityType == InterviewEntityType.DateTime && (interviewQuestion.GetAsInterviewTreeDateTimeQuestion()).IsTimestamp)
            {
                DateTimeAnswer questionAnswer = interviewQuestion.GetAsInterviewTreeDateTimeQuestion().GetAnswer();
                string answer = questionAnswer?.Value != null
                    ? $@"<time datetime=""{questionAnswer.Value:o}"">{interview.GetAnswerAsString(questionIdentity)}</time>"
                    : null;
                result.Answer = answer;
            }
            else
            {
                result.Answer = interview.GetAnswerAsString(questionIdentity, CultureInfo.InvariantCulture);
            }

            return result;
        }

        public virtual InterviewEntityWithType[] GetInterviewEntitiesWithTypes(Guid interviewId)
        {
            var interview = this.GetCallerInterview(interviewId);
            var questionnaire = this.GetCallerQuestionnaire(interview.QuestionnaireIdentity);
            InterviewEntityWithType[] interviewEntityWithTypes = questionnaire
                .GetPrefilledEntities()
                .Select(x => new InterviewEntityWithType
                {
                    Identity = Identity.Create(x, RosterVector.Empty).ToString(),
                    EntityType = this.interviewEntityFactory.GetEntityType(new Identity(x, RosterVector.Empty), questionnaire, interview, IsReviewMode(), IncludeVariables).ToString()
                })
                .ToArray();

            return interviewEntityWithTypes;
        }

        [SuppressMessage("ReSharper", "UnusedMember.Global", Justification = "Used by HqApp @store.actions.js")]
        public virtual PrefilledPageData GetPrefilledEntities(Guid interviewId)
        {
            var statefulInterview = this.GetCallerInterview(interviewId);
            if (statefulInterview == null) return null;
            var questionnaire = this.GetCallerQuestionnaire(statefulInterview.QuestionnaireIdentity);

            var interviewEntityWithTypes = questionnaire
                .GetPrefilledEntities()
                .Select(x => this.GetIdentifyingEntity(x, statefulInterview, questionnaire))
                .Concat(ActionButtonsDefinition)
                .ToArray();

            var details = GetEntitiesDetails(interviewId, interviewEntityWithTypes.Select(e => e.Identity).ToArray());

            var result = new PrefilledPageData
            {
                FirstSectionId = GetSectionsInDisplayOrder(statefulInterview, questionnaire).FirstOrDefault()?.Id.FormatGuid(),
                Entities = interviewEntityWithTypes,
                Details = details,
                HasAnyQuestions = interviewEntityWithTypes.Length > 1,
                HasFeedback = !string.IsNullOrWhiteSpace(statefulInterview.SupervisorRejectComment)
                    || GetCoverComments(statefulInterview).Any()
            };

            return result;
        }

        public virtual InterviewEntityWithType[] GetSectionEntities(Guid interviewId, string sectionId)
        {
            if (sectionId == null) throw new ArgumentNullException(nameof(sectionId));

            if (!Identity.TryParse(sectionId, out var sectionIdentity)) return null;

            var statefulInterview = GetCallerInterview(interviewId);
            if (statefulInterview == null) return null;

            var questionnaire = this.GetCallerQuestionnaire(statefulInterview.QuestionnaireIdentity);

            if (questionnaire.IsCoverPage(sectionIdentity.Id))
            {
                return questionnaire
                    .GetPrefilledEntities()
                    .Select(x => this.GetIdentifyingEntity(x, statefulInterview, questionnaire))
                    .Concat(ActionButtonsDefinition)
                    .ToArray();
            }

            // sectionId may be a well-formed identity that does not correspond to any
            // existing entity in the interview tree (e.g. stale link, removed question, wrong id).
            // Without this check, GetUnderlyingInterviewerEntities/GetUnderlyingEntitiesForReview
            // would throw (NullReferenceException/ArgumentException) resulting in a 500 error.
            if (statefulInterview.GetGroup(sectionIdentity) == null)
                return null;

            var ids = GetGroupEntitiesIds(sectionIdentity);

            IEnumerable<Identity> GetGroupEntitiesIds(Identity identity)
            {
                return IsReviewMode()
                    ? statefulInterview.GetUnderlyingEntitiesForReview(identity)
                    : statefulInterview.GetUnderlyingInterviewerEntities(identity, IncludeVariables, IncludeNonInterviewerQuestions);
            }

            List<Identity> groupIds = new List<Identity>();

            foreach (var elementId in ids)
            {
                var tableWithRandomizedChildren = questionnaire.IsTableRoster(elementId.Id)
                    && questionnaire.HasRandomizedChildren(elementId.Id);
                if ((questionnaire.IsTableRoster(elementId.Id) && !tableWithRandomizedChildren)
                    || questionnaire.IsMatrixRoster(elementId.Id))
                {
                    var tableRosterIdentity = new Identity(elementId.Id, sectionIdentity.RosterVector);
                    if (!groupIds.Contains(tableRosterIdentity))
                        groupIds.Add(tableRosterIdentity);
                    continue;
                }

                groupIds.Add(elementId);

                if (questionnaire.IsFlatRoster(elementId.Id) || tableWithRandomizedChildren)
                {
                    var groupEntitiesIds = GetGroupEntitiesIds(elementId);
                    groupIds.AddRange(groupEntitiesIds);
                }
            }

            var entities = groupIds
                .Select(x => new InterviewEntityWithType
                {
                    Identity = x.ToString(),
                    EntityType = this.interviewEntityFactory.GetEntityType(x, questionnaire, statefulInterview, IsReviewMode(), IncludeVariables).ToString()
                })
                .Concat(ActionButtonsDefinition)
                .ToArray();

            return entities;
        }

        [SuppressMessage("ReSharper", "UnusedMember.Global", Justification = "Used by HqApp @store.actions.js")]
        public virtual SectionData GetFullSectionInfo(Guid interviewId, string sectionId)
        {
            var entities = GetSectionEntities(interviewId, sectionId);
            if (entities == null) return new SectionData { Entities = Array.Empty<InterviewEntityWithType>(), Details = Array.Empty<InterviewEntity>() };


            var details = GetEntitiesDetails(interviewId, entities.Select(e => e.Identity).ToArray(), sectionId);

            var section = new SectionData
            {
                Entities = entities,
                Details = details
            };

            return section;
        }

        public virtual ButtonState GetNavigationButtonState(Guid interviewId, string sectionId, string id, IQuestionnaire questionnaire = null)
        {
            var statefulInterview = this.GetCallerInterview(interviewId);
            if (statefulInterview == null) return null;

            var callerQuestionnaire = questionnaire ?? this.GetCallerQuestionnaire(statefulInterview.QuestionnaireIdentity);
            ButtonState NewButtonState(ButtonState button, InterviewTreeGroup target = null)
            {
                button.Id = id;
                button.Target = target?.Identity.ToString();
                button.Status = button.Type == ButtonType.Complete
                    ? GroupStatus.Started// statefulInterview.GetInterviewSimpleStatus(IsReviewMode()).Status
                    : this.interviewEntityFactory.CalculateSimpleStatus(target, IsReviewMode(), statefulInterview, questionnaire);

                this.interviewEntityFactory.ApplyValidity(button.Validity, button.Status);

                return button;
            }

            var sections = GetSectionsInDisplayOrder(statefulInterview, callerQuestionnaire)
                .Select(sec => sec.Id)
                .ToArray();

            if (sectionId == null)
            {
                if (sections.Length == 0)
                {
                    return NewButtonState(new ButtonState
                    {
                        Title = Resources.WebInterview.CompleteInterview,
                        Type = ButtonType.Complete
                    } );
                }

                var firstSection = statefulInterview.GetGroup(Identity.Create(sections[0], RosterVector.Empty));

                return NewButtonState(new ButtonState
                {
                    Title = firstSection.Title.BrowserReadyText,
                    Type = ButtonType.Start
                }, firstSection);
            }

            if (!Identity.TryParse(sectionId, out var sectionIdentity)) return null;

            var parent = interviewEntityFactory.GetUIParent(statefulInterview, questionnaire, sectionIdentity);
            if (parent != null)
            {
                var parentGroup = statefulInterview.GetGroup(parent);
                var parentRoster = parentGroup as InterviewTreeRoster;

                return NewButtonState(new ButtonState
                {
                    Title = parentGroup.Title.BrowserReadyText,
                    RosterTitle = callerQuestionnaire.HasCustomRosterTitle(parent.Id) ? null : parentRoster?.RosterTitle,
                    Type = ButtonType.Parent
                }, parentGroup);
            }

            var currentSectionIdx = Array.IndexOf(sections, sectionIdentity.Id);

            if (currentSectionIdx + 1 >= sections.Length)
            {
                return NewButtonState(new ButtonState
                {
                    Title = Resources.WebInterview.CompleteInterview,
                    Type = ButtonType.Complete
                }, statefulInterview.GetGroup(sectionIdentity));
            }

            var nextSectionId = Identity.Create(sections[currentSectionIdx + 1], RosterVector.Empty);

            return NewButtonState(new ButtonState
            {
                Title = statefulInterview.GetGroup(nextSectionId).Title.BrowserReadyText,
                Type = ButtonType.Next
            }, statefulInterview.GetGroup(nextSectionId));
        }

        private static IEnumerable<Identity> GetSectionsInDisplayOrder(IStatefulInterview interview, IQuestionnaire questionnaire)
        {
            return interview.OrderForDisplay(null, questionnaire.GetAllSections()
                .Where(section => !questionnaire.IsCoverPage(section))
                .Select(section => Identity.Create(section, RosterVector.Empty))
                .Where(interview.IsEnabled));
        }

        [SuppressMessage("ReSharper", "UnusedMember.Global", Justification = "Used by HqApp @store.actions.js")]
        public virtual BreadcrumbInfo GetBreadcrumbs(Guid interviewId, string sectionId = null)
        {
            if (sectionId == null) return new BreadcrumbInfo();

            if (!Identity.TryParse(sectionId, out var groupId)) return new BreadcrumbInfo();

            var statefulInterview = this.GetCallerInterview(interviewId);
            if (statefulInterview == null) return null;
            var questionnaire = this.GetCallerQuestionnaire(statefulInterview.QuestionnaireIdentity);
            if (questionnaire == null) return null;

            // sectionId may be a well-formed identity that does not correspond to any
            // existing entity in the interview tree/questionnaire (e.g. stale link, removed
            // question, wrong id). Without this check, GetParentsStartingFromTop would throw
            // (QuestionnaireException) resulting in a 500 error.
            if (statefulInterview.GetGroup(groupId) == null)
                return new BreadcrumbInfo();

            ReadOnlyCollection<Guid> parentIds = questionnaire.GetParentsStartingFromTop(groupId.Id)
                .ToReadOnlyCollection();

            var breadCrumbs = new List<Breadcrumb>();
            int metRosters = 0;

            foreach (Guid parentId in parentIds)
            {
                if (questionnaire.IsRosterGroup(parentId))
                {
                    metRosters++;

                    // custom view rosters (flat/table/matrix) are not shown as breadcrumbs,
                    // but they still contribute a coordinate to the roster vector of their descendants
                    if (questionnaire.IsCustomViewRoster(parentId))
                        continue;
                    var itemRosterVector = groupId.RosterVector.Shrink(metRosters);
                    var itemIdentity = new Identity(parentId, itemRosterVector);
                    var treeGroup = statefulInterview.GetGroup(itemIdentity);
                    if (treeGroup == null)
                    {
                        this.webInterviewNotificationService.ReloadInterview(interviewId);
                        return new BreadcrumbInfo();
                    }
                    var breadCrumb = new Breadcrumb
                    {
                        Title = treeGroup.Title.BrowserReadyText,
                        RosterTitle = (treeGroup as InterviewTreeRoster)?.RosterTitle,
                        Target = itemIdentity.ToString(),
                        IsRoster = true,
                        HasCustomRosterTitle = questionnaire.HasCustomRosterTitle(parentId), 
                    };

                    if (breadCrumbs.Any())
                    {
                        breadCrumbs.Last().ScrollTo = breadCrumb.Target;
                    }

                    breadCrumbs.Add(breadCrumb);
                }
                else
                {
                    var itemIdentity = new Identity(parentId, groupId.RosterVector.Shrink(metRosters));

                    var breadCrumb = new Breadcrumb
                    {
                        Title = statefulInterview.GetGroup(itemIdentity).Title.BrowserReadyText,
                        Target = itemIdentity.ToString()
                    };

                    if (breadCrumbs.Any())
                    {
                        breadCrumbs.Last().ScrollTo = breadCrumb.Target;
                    }

                    breadCrumbs.Add(breadCrumb);
                }
            }

            if (breadCrumbs.Any())
            {
                breadCrumbs.Last().ScrollTo = sectionId;
            }

            var currentTreeGroup = statefulInterview.GetGroup(groupId);
            var currentTreeGroupAsRoster = currentTreeGroup as InterviewTreeRoster;

            if (currentTreeGroup == null)
            {
                this.webInterviewNotificationService.ReloadInterview(interviewId);
                return new BreadcrumbInfo();
            }

            var info = new BreadcrumbInfo
            {
                Title = currentTreeGroup.Title.BrowserReadyText,
                RosterTitle = (currentTreeGroupAsRoster)?.RosterTitle,
                Breadcrumbs = breadCrumbs.ToArray(),
                Status = this.interviewEntityFactory.CalculateSimpleStatus(currentTreeGroup, IsReviewMode(), statefulInterview, questionnaire),
                IsRoster = currentTreeGroupAsRoster != null,
                HasCustomRosterTitle = questionnaire.HasCustomRosterTitle(currentTreeGroup.Identity.Id)
            };

            this.interviewEntityFactory.ApplyValidity(info.Validity, info.Status);

            return info;
        }

        public virtual InterviewEntity[] GetEntitiesDetails(Guid interviewId, string[] ids, string sectionId = null)
        {
            var callerInterview = this.GetCallerInterview(interviewId);
            if (callerInterview == null) return null;

            var questionnaire = this.GetCallerQuestionnaire(callerInterview.QuestionnaireIdentity, callerInterview.Language);
            var interviewEntities = new List<InterviewEntity>();

            var isReviewMode = IsReviewMode();

            foreach (var id in ids)
            {
                if (id == @"NavigationButton")
                {
                    interviewEntities.Add(this.GetNavigationButtonState(interviewId, sectionId, id, questionnaire));
                    continue;
                }

                var interviewEntity = this.interviewEntityFactory.GetEntityDetails(id, callerInterview, questionnaire, isReviewMode, IncludeVariableName);
                interviewEntities.Add(interviewEntity);

                if (interviewEntity is RosterEntity tableRoster)
                {
                    foreach (var tableRosterInstance in tableRoster.Instances)
                    {
                        var childQuestions = callerInterview.GetChildQuestions(Identity.Parse(tableRosterInstance.Id));
                        foreach (var childQuestion in childQuestions)
                        {
                            var question = this.interviewEntityFactory.GetEntityDetails(childQuestion.ToString(), callerInterview, questionnaire, isReviewMode, IncludeVariableName);
                            interviewEntities.Add(question);
                        }
                    }
                }
            }
            return interviewEntities.ToArray();
        }
        
        [SuppressMessage("ReSharper", "UnusedMember.Global", Justification = "Used by HqApp @store.actions.js")]
        public virtual bool HasCoverPage(Guid interviewId)
        {
            var interview = this.GetCallerInterview(interviewId);
            if (interview == null) return false;

            var questionnaire = this.GetCallerQuestionnaire(interview.QuestionnaireIdentity);
            if (questionnaire.IsCoverPageSupported)
                return false;
            
            return questionnaire.GetPrefilledEntities().Any()
                   || interview.GetAllCommentedEnabledQuestions().Any()
                   || !string.IsNullOrWhiteSpace(interview.SupervisorRejectComment);
        }

        [SuppressMessage("ReSharper", "UnusedMember.Global", Justification = "Used by HqApp @store.sidebar.js")]
        public virtual Sidebar GetSidebarChildSectionsOf(Guid interviewId, string[] ids, string sectionId = null)
        {
            var interview = this.GetCallerInterview(interviewId);
            if (interview == null) return null;
            var questionnaire = this.GetCallerQuestionnaire(interview.QuestionnaireIdentity);
            if (questionnaire == null) return null;
            if (ids.Length == 0)
                ids = new string[] { null };

            return this.interviewEntityFactory.GetSidebarChildSectionsOf(sectionId, interview, questionnaire, ids, IsReviewMode());
        }

        [SuppressMessage("ReSharper", "UnusedMember.Global", Justification = "Used by HqApp @MultiCombobox.vue and @Combobox.vue")]
        public virtual DropdownItem[]GetTopFilteredOptionsForQuestion(Guid interviewId, GetTopFilteredOptionsForQuestionRequest request) 
        {
            var statefulInterview = this.GetCallerInterview(interviewId);
            if (statefulInterview == null) return null;
            
            var questionIdentity = Identity.Parse(request.Id);
            var question = statefulInterview.GetQuestion(questionIdentity);
            var parentCascadingQuestion = question.GetAsInterviewTreeCascadingQuestion()?.GetCascadingParentQuestion();
            var parentCascadingQuestionAnswer = parentCascadingQuestion?.IsAnswered() ?? false
                ? parentCascadingQuestion.GetAnswer()?.SelectedValue
                : null;

            var topFilteredOptionsForQuestion = 
                statefulInterview.GetTopFilteredOptionsForQuestion(questionIdentity, parentCascadingQuestionAnswer, 
                    request.Filter, request.Count, request.ExcludedOptionIds);
            return topFilteredOptionsForQuestion.Select(x => new DropdownItem(x.Value, x.Title, x.AttachmentName)).ToArray();
        }

        public virtual CompleteInfo GetCompleteInfo(Guid interviewId)
        {
            var interview = this.GetCallerInterview(interviewId);
            if (interview == null) return null;
            var questionnaire = this.GetCallerQuestionnaire(interview.QuestionnaireIdentity);
            if (questionnaire == null) return null;

            var questionsCount = interview.CountActiveQuestionsInInterview();
            var answeredQuestionsCount = interview.CountActiveAnsweredQuestionsInInterview();
            var invalidAnswersCount = interview.CountInvalidEntitiesInInterview();
            
            Identity[] invalidEntityIds = interview.GetInvalidEntitiesInInterview().Take(30).ToArray();
            var invalidEntities = invalidEntityIds.Select(identity => 
                GetQuestionReference<EntityWithError>(interview, questionnaire, identity)
            ).ToArray();
            
            Identity[] unansweredIds = interview.GetAllUnansweredQuestions(false).Take(30).ToArray();
            var unansweredQuestions = unansweredIds.Select(identity => 
                GetQuestionReference<EntityWithError>(interview, questionnaire, identity)
            ).ToArray();

            var completeInfo = new CompleteInfo
            {
                AnsweredCount = answeredQuestionsCount,
                ErrorsCount = invalidAnswersCount,
                UnansweredCount = questionsCount - answeredQuestionsCount,
                EntitiesWithError = invalidEntities,
                UnansweredQuestions = unansweredQuestions,
                CriticalityLevel = questionnaireSettings.GetCriticalityLevel(interview.QuestionnaireIdentity),
            };

            return completeInfo;
        }
        
        private T GetQuestionReference<T>(IStatefulInterview interview, IQuestionnaire questionnaire, Identity identity)
            where T: QuestionReference, new()
        {
            var titleText = Constants.HtmlRemovalRegex.Replace(interview.GetTitleText(identity), string.Empty);
            var validationMessage = interview.GetFailedValidationMessages(identity, null)?.FirstOrDefault();
            var errorText = string.IsNullOrEmpty(validationMessage) 
                ? null 
                : Constants.HtmlRemovalRegex.Replace(validationMessage, string.Empty);
            var question = interview.GetQuestion(identity);
            var commentOriginal = question != null ? interview.GetQuestionComments(identity)?.LastOrDefault()?.Comment : null;
            var comment = string.IsNullOrWhiteSpace(commentOriginal)
                ? null
                : Constants.HtmlRemovalRegex.Replace(commentOriginal, string.Empty);
            var isPrefilled = question?.IsPrefilled ?? false;
            var parentId = interviewEntityFactory.GetUIParent(interview, questionnaire, identity);
            return new T
            {
                Id = identity.ToString(),
                ParentId = parentId.ToString(),
                Title = titleText,
                IsPrefilled = isPrefilled,
                Error = errorText,
                Comment = comment
            };
        }

        private IEnumerable<Identity> GetCoverComments(IStatefulInterview interview)
            => IsReviewMode() ? interview.GetAllCommentedEnabledQuestions()
                : interview.GetCommentedBySupervisorQuestionsVisibleToInterviewer();

        [SuppressMessage("ReSharper", "UnusedMember.Global", Justification = "Used by HqApp @store.actions.js")]
        public virtual CoverInfo GetCoverInfo(Guid interviewId)
        {
            var interview = this.GetCallerInterview(interviewId);
            if (interview == null) return null;
            var questionnaire = this.GetCallerQuestionnaire(interview.QuestionnaireIdentity);
            if (questionnaire == null) return null;

            var allCommented = GetCoverComments(interview).ToList();

            var commentedQuestionsCount = allCommented.Count;
            var commentedQuestions = allCommented.Take(30).ToArray();

            var entitiesWithComments = commentedQuestions.Select(identity => 
                GetQuestionReference<QuestionReference>(interview, questionnaire, identity)).ToArray();

            var coverInfo = new CoverInfo
            {
                Title = questionnaire.IsCoverPageSupported 
                    ? interview.GetTitleText(new Identity(questionnaire.CoverPageSectionId, RosterVector.Empty))
                    : null,
                EntitiesWithComments = entitiesWithComments,
                CommentedQuestionsCount = commentedQuestionsCount,
                SupervisorRejectComment = interview.SupervisorRejectComment
            };
            return coverInfo;
        }

        public class GetTopFilteredOptionsForQuestionRequest
        {
            public string Id { get; set; }
            public string Filter { get; set; }
            public int Count { get; set; }
            public int[] ExcludedOptionIds { get; set; }
        }
    }
}
