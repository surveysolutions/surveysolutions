using System;
using System.Linq;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using MvvmCross.Plugin.Messenger;
using MvvmCross.Tests;
using NUnit.Framework;
using WB.Core.BoundedContexts.Supervisor.Properties;
using WB.Core.BoundedContexts.Supervisor.Services.Implementation;
using WB.Core.BoundedContexts.Supervisor.ViewModel;
using WB.Core.BoundedContexts.Tester.Services;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.GenericSubdomains.Portable.ServiceLocation;
using WB.Core.GenericSubdomains.Portable.Services;
using WB.Core.Infrastructure.CommandBus;
using WB.Core.SharedKernels.DataCollection.Aggregates;
using WB.Core.SharedKernels.DataCollection.Commands.Interview;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.DataCollection.Services;
using WB.Core.SharedKernels.DataCollection.ValueObjects.Interview;
using WB.Core.SharedKernels.DataCollection.Views.InterviewerAuditLog.Entities;
using WB.Core.SharedKernels.Enumerator.Implementation.Services;
using WB.Core.SharedKernels.Enumerator.Repositories;
using WB.Core.SharedKernels.Enumerator.Services;
using WB.Core.SharedKernels.Enumerator.Services.Infrastructure;
using WB.Core.SharedKernels.Enumerator.Services.Infrastructure.Storage;
using WB.Core.SharedKernels.Enumerator.ViewModels;
using WB.Core.SharedKernels.Enumerator.ViewModels.InterviewDetails;
using WB.Core.SharedKernels.Enumerator.ViewModels.InterviewDetails.Groups;
using WB.Core.SharedKernels.Enumerator.Views;
using WB.Tests.Abc;
using WB.Tests.Abc.Storage;

namespace WB.Tests.Unit.BoundedContexts.Supervisor.ViewModels
{
    [TestOf(typeof(SupervisorResolveInterviewViewModel))]
    public class SupervisorResolveInterviewViewModelTests : MvxIoCSupportingTest
    {
        public SupervisorResolveInterviewViewModelTests()
        {
            base.Setup();
            Ioc.RegisterSingleton(Stub.MvxMainThreadAsyncDispatcher());
            Ioc.RegisterSingleton<IMvxMessenger>(Mock.Of<IMvxMessenger>());
        }
        
        private readonly Guid InterviewId = Id.g1;

        [Test]
        public void should_be_named_resolve()
        {
            var viewModel = CreateViewModel();
            viewModel.Configure(InterviewId.FormatGuid(), Create.Other.NavigationState());
            Assert.That(viewModel.Name.PlainText, Is.EqualTo(InterviewDetails.Resolve));
        }

        [Test]
        public void should_allow_approve_and_reject_for_completed_interview()
        {
            var interview = Create.AggregateRoot.StatefulInterview(interviewId: InterviewId);
            interview.Complete(Id.gA, "", DateTime.UtcNow, null);

            var statefulInterviewRepository = Abc.SetUp.StatefulInterviewRepository(interview);
            var viewModel = CreateViewModel(interviewRepository: statefulInterviewRepository);

            // Act
            viewModel.Configure(InterviewId.FormatGuid(), Create.Other.NavigationState(statefulInterviewRepository));
            
            // Assert
            viewModel.Approve.CanExecute().Should().BeTrue();
            viewModel.Reject.CanExecute().Should().BeTrue();
        }

        [Test]
        public async Task when_approved_should_execute_approve_command()
        {
            var commandService = new Mock<ICommandService>();
            var navigationService = new Mock<IViewModelNavigationService>();
            var auditLogService = new Mock<IAuditLogService>();
            
            var interview = Create.AggregateRoot.StatefulInterview(interviewId: InterviewId);
            var interviewKey = Create.Entity.InterviewKey(5);
            interview.Apply(Create.Event.InterviewKeyAssigned(interviewKey));
            interview.Complete(Id.gA, "", DateTime.UtcNow, null);

            var statefulInterviewRepository = Abc.SetUp.StatefulInterviewRepository(interview);
            var viewModel = CreateViewModel(interviewRepository: statefulInterviewRepository,
                commandService: commandService.Object,
                navigationService: navigationService.Object,
                auditLogService: auditLogService.Object);
            viewModel.Configure(InterviewId.FormatGuid(), Create.Other.NavigationState(statefulInterviewRepository));

            // Act
            await viewModel.Approve.ExecuteAsync();
            
            // Assert
            commandService.Verify(x => x.ExecuteAsync(It.Is<ApproveInterviewCommand>(c => c.InterviewId == InterviewId), null, CancellationToken.None));
            navigationService.Verify(x => x.NavigateFromInterviewAsync(InterviewId.FormatGuid()));
            auditLogService.Verify(x => x.Write(It.Is<ApproveInterviewAuditLogEntity>(c => c.InterviewKey == interviewKey.ToString())));
        }

        [Test]
        public async Task when_rejected_should_execute_reject_command()
        {
            var commandService = new Mock<ICommandService>();
            var navigationService = new Mock<IViewModelNavigationService>();
            var auditLogService = new Mock<IAuditLogService>();

            var interview = Create.AggregateRoot.StatefulInterview(interviewId: InterviewId);
            var interviewKey = Create.Entity.InterviewKey(5);
            interview.Apply(Create.Event.InterviewKeyAssigned(interviewKey));
            interview.Complete(Id.gA, "", DateTime.UtcNow, null);

            var statefulInterviewRepository = Abc.SetUp.StatefulInterviewRepository(interview);
            var viewModel = CreateViewModel(interviewRepository: statefulInterviewRepository,
                commandService: commandService.Object,
                navigationService: navigationService.Object,
                auditLogService: auditLogService.Object);
            viewModel.Configure(InterviewId.FormatGuid(), Create.Other.NavigationState(statefulInterviewRepository));

            // Act
            await viewModel.Reject.ExecuteAsync();
            
            // Assert
            commandService.Verify(x => x.ExecuteAsync(It.Is<RejectInterviewCommand>(c => c.InterviewId == InterviewId), null, CancellationToken.None));
            navigationService.Verify(x => x.NavigateFromInterviewAsync(InterviewId.FormatGuid()));
            auditLogService.Verify(x => x.Write(It.Is<RejectInterviewAuditLogEntity>(c => c.InterviewKey == interviewKey.ToString())));
        }

        [Test]
        public void should_not_allow_approving_rejected_interview_when_received_by_interviewer_tablet()
        {
            var status = InterviewStatus.RejectedBySupervisor;
            var interviewView = new InterviewView();
            interviewView.Id = InterviewId.FormatGuid();
            interviewView.ReceivedByInterviewerAtUtc = DateTime.UtcNow;

            var interviewsList = new SqliteInmemoryStorage<InterviewView>();
            interviewsList.Store(interviewView);
            
            var interview = Mock.Of<IStatefulInterview>(x => x.Status == status);
            var interviewRepository = Create.Storage.InterviewRepository(interview);

            var viewModel = CreateViewModel(interviewRepository: interviewRepository,
                interviewsList: interviewsList);

            // Act
            viewModel.Configure(interviewView.Id, Create.Other.NavigationState(interviewRepository));

            // Assert
            Assert.That(viewModel.Reject.CanExecute(), Is.False);
        }
        
        [Test]
        public void should_allow_supervisor_assigned_only_in_appropriate_status([Values]InterviewStatus status)
        {
            var allowedStatuses = new[]
                {InterviewStatus.SupervisorAssigned, InterviewStatus.RejectedBySupervisor, InterviewStatus.InterviewerAssigned};

            var interview = Mock.Of<IStatefulInterview>(x => x.Status == status);
            var interviewRepository = new Mock<IStatefulInterviewRepository>();
            interviewRepository.Setup(x => x.Get(It.IsAny<string>()))
                .Returns(interview);
            
            interviewRepository.Setup(x => x.GetOrThrow(It.IsAny<string>()))
                .Returns(interview);

            var viewModel = CreateViewModel(interviewRepository: interviewRepository.Object);

            // Act
            viewModel.Configure(Id.g1.FormatGuid(), Create.Other.NavigationState(interviewRepository.Object));

            // Assert
            if (allowedStatuses.Contains(status))
            {
                Assert.That(viewModel.Assign.CanExecute(), Is.True);
            }
            else
            {
                Assert.That(viewModel.Assign.CanExecute(), Is.False);
            }
        }

        [Test]
        public async Task should_include_supervisor_questions_in_counters()
        {
            var interview = Mock.Of<IStatefulInterview>(
                x => x.CountActiveAnsweredQuestionsInInterviewForSupervisor() == 3
                     && x.CountInvalidEntitiesInInterviewForSupervisor() == 2
                     && x.CountActiveQuestionsInInterviewForSupervisor() == 8
            );
            var interviewRepository = new Mock<IStatefulInterviewRepository>();
            interviewRepository.Setup(x => x.Get(It.IsAny<string>()))
                .Returns(interview);
            interviewRepository.Setup(x => x.GetOrThrow(It.IsAny<string>()))
                .Returns(interview);

            var defaultResult = new EntitiesListViewModelFactoryResult(Enumerable.Empty<EntityWithErrorsViewModel>(), 0);
            var errorsResult = new EntitiesListViewModelFactoryResult(Enumerable.Empty<EntityWithErrorsViewModel>(), 2);
            var entitiesListViewModelFactory = Mock.Of<IEntitiesListViewModelFactory>(x =>
                x.GetTopEntitiesWithErrors(It.IsAny<string>(), It.IsAny<NavigationState>(), true) == errorsResult &&
                x.GetTopUnansweredQuestions(It.IsAny<string>(), It.IsAny<NavigationState>(), It.IsAny<bool>()) == defaultResult &&
                x.GetTopEntitiesWithComments(It.IsAny<string>(), It.IsAny<NavigationState>()) == defaultResult &&
                x.GetTopUnansweredCriticalQuestions(It.IsAny<string>(), It.IsAny<NavigationState>()) == defaultResult &&
                x.GetTopFailedCriticalRules(It.IsAny<string>(), It.IsAny<NavigationState>()) == defaultResult &&
                x.GetTopFailedCriticalRulesFromState(It.IsAny<string>(), It.IsAny<NavigationState>()) == defaultResult &&
                x.MaxNumberOfEntities == 10
            );

            var viewModel = CreateViewModel(
                interviewRepository: interviewRepository.Object,
                entitiesListViewModelFactory: entitiesListViewModelFactory);

            // Act
            viewModel.Configure(Id.g1.FormatGuid(), Create.Other.NavigationState(interviewRepository.Object));
            await WaitForLoadingToFinishAsync(viewModel);

            // Assert
            Assert.That(viewModel, Has.Property(nameof(viewModel.ErrorsCount)).EqualTo(2));
            Assert.That(viewModel, Has.Property(nameof(viewModel.AnsweredCount)).EqualTo(3));
            Assert.That(viewModel, Has.Property(nameof(viewModel.UnansweredCount)).EqualTo(5));
        }
        
        [Test]
        public async Task should_update_entities_with_errors_description_from_supervisor_errors_count()
        {
            var interview = Mock.Of<IStatefulInterview>(
                     x => x.CountActiveAnsweredQuestionsInInterviewForSupervisor() == 3
                     && x.CountInvalidEntitiesInInterviewForSupervisor() == 2
                          && x.CountActiveQuestionsInInterviewForSupervisor() == 8
            );
            var interviewRepository = new Mock<IStatefulInterviewRepository>();
            interviewRepository.Setup(x => x.Get(It.IsAny<string>()))
                     .Returns(interview);
            interviewRepository.Setup(x => x.GetOrThrow(It.IsAny<string>()))
                     .Returns(interview);

            var viewModel = CreateViewModel(interviewRepository: interviewRepository.Object);

            viewModel.Configure(Id.g1.FormatGuid(), Create.Other.NavigationState(interviewRepository.Object));
            await WaitForLoadingToFinishAsync(viewModel);

            Assert.That(viewModel, Has.Property(nameof(viewModel.EntitiesWithErrorsDescription))
                     .EqualTo(WB.Core.SharedKernels.Enumerator.Properties.UIResources.Interview_Complete_Entities_With_Errors + " 2"));
        }

        [Test]
        public async Task should_show_retryable_error_state_when_background_load_fails()
        {
            var interview = Create.AggregateRoot.StatefulInterview(interviewId: InterviewId);
            var interviewRepository = Abc.SetUp.StatefulInterviewRepository(interview);
            var entitiesListViewModelFactory = new Mock<IEntitiesListViewModelFactory>();

            entitiesListViewModelFactory
                .Setup(x => x.GetTopUnansweredQuestions(It.IsAny<string>(), It.IsAny<NavigationState>(), It.IsAny<bool>()))
                .Throws(new InvalidOperationException("load failed"));
            entitiesListViewModelFactory.SetupGet(x => x.MaxNumberOfEntities).Returns(10);

            var viewModel = CreateViewModel(
                interviewRepository: interviewRepository,
                entitiesListViewModelFactory: entitiesListViewModelFactory.Object);

            viewModel.Configure(InterviewId.FormatGuid(), Create.Other.NavigationState(interviewRepository));
            await WaitForLoadingToFinishAsync(viewModel);

            viewModel.HasLoadingError.Should().BeTrue();
            viewModel.LoadingErrorMessage.Should().Contain("load failed");
            viewModel.AnsweredCount.Should().Be(0);
            viewModel.ErrorsCount.Should().Be(0);
            viewModel.UnansweredCount.Should().Be(0);
            viewModel.RetryLoadCommand.CanExecute().Should().BeTrue();
        }

        [Test]
        public async Task should_retry_loading_after_background_failure()
        {
            var interview = Mock.Of<IStatefulInterview>(
                x => x.CountActiveAnsweredQuestionsInInterviewForSupervisor() == 3
                     && x.CountInvalidEntitiesInInterviewForSupervisor() == 2
                     && x.CountActiveQuestionsInInterviewForSupervisor() == 8
            );
            var interviewRepository = new Mock<IStatefulInterviewRepository>();
            interviewRepository.Setup(x => x.Get(It.IsAny<string>())).Returns(interview);
            interviewRepository.Setup(x => x.GetOrThrow(It.IsAny<string>())).Returns(interview);

            var defaultResult = new EntitiesListViewModelFactoryResult(Enumerable.Empty<EntityWithErrorsViewModel>(), 0);
            var entitiesListViewModelFactory = new Mock<IEntitiesListViewModelFactory>();
            entitiesListViewModelFactory
                .SetupSequence(x => x.GetTopUnansweredQuestions(It.IsAny<string>(), It.IsAny<NavigationState>(), It.IsAny<bool>()))
                .Throws(new InvalidOperationException("load failed"))
                .Returns(defaultResult);
            entitiesListViewModelFactory.Setup(x => x.GetTopEntitiesWithErrors(It.IsAny<string>(), It.IsAny<NavigationState>(), true)).Returns(defaultResult);
            entitiesListViewModelFactory.Setup(x => x.GetTopFailedCriticalRulesFromState(It.IsAny<string>(), It.IsAny<NavigationState>())).Returns(defaultResult);
            entitiesListViewModelFactory.Setup(x => x.GetTopUnansweredCriticalQuestions(It.IsAny<string>(), It.IsAny<NavigationState>())).Returns(defaultResult);
            entitiesListViewModelFactory.SetupGet(x => x.MaxNumberOfEntities).Returns(10);

            var viewModel = CreateViewModel(
                interviewRepository: interviewRepository.Object,
                entitiesListViewModelFactory: entitiesListViewModelFactory.Object);

            viewModel.Configure(Id.g1.FormatGuid(), Create.Other.NavigationState(interviewRepository.Object));
            await WaitForLoadingToFinishAsync(viewModel);
            viewModel.HasLoadingError.Should().BeTrue();

            viewModel.RetryLoadCommand.Execute();
            await WaitForLoadingToFinishAsync(viewModel);

            viewModel.HasLoadingError.Should().BeFalse();
            viewModel.ErrorsCount.Should().Be(2);
            viewModel.AnsweredCount.Should().Be(3);
            viewModel.UnansweredCount.Should().Be(5);
        }

        private static async Task WaitForLoadingToFinishAsync(SupervisorResolveInterviewViewModel viewModel)
        {
            if (!viewModel.IsLoading)
                return;

            var loadingFinished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            void OnPropertyChanged(object sender, PropertyChangedEventArgs args)
            {
                if (args.PropertyName == nameof(viewModel.IsLoading) && !viewModel.IsLoading)
                    loadingFinished.TrySetResult(true);
            }

            viewModel.PropertyChanged += OnPropertyChanged;
            try
            {
                if (!viewModel.IsLoading)
                    return;

                var completedTask = await Task.WhenAny(loadingFinished.Task, Task.Delay(TimeSpan.FromSeconds(5)));
                completedTask.Should().Be(loadingFinished.Task);
                await loadingFinished.Task;
            }
            finally
            {
                viewModel.PropertyChanged -= OnPropertyChanged;
            }
        }

        [Test]
        public async Task should_request_supervisor_scope_entities_with_errors_when_building_error_tab()
        {
            const int expectedErrorCount = 5;
            var interview = Mock.Of<IStatefulInterview>(
                x => x.CountInvalidEntitiesInInterviewForSupervisor() == expectedErrorCount);
            var interviewRepository = new Mock<IStatefulInterviewRepository>();
            interviewRepository.Setup(x => x.Get(It.IsAny<string>())).Returns(interview);
            interviewRepository.Setup(x => x.GetOrThrow(It.IsAny<string>())).Returns(interview);

            var entitiesListViewModelFactory = new Mock<IEntitiesListViewModelFactory>();
            var emptyResult = new EntitiesListViewModelFactoryResult(Enumerable.Empty<EntityWithErrorsViewModel>(), 0);
            var supervisorErrorsResult = new EntitiesListViewModelFactoryResult(Enumerable.Empty<EntityWithErrorsViewModel>(), expectedErrorCount);
            entitiesListViewModelFactory
                .Setup(x => x.GetTopEntitiesWithErrors(It.IsAny<string>(), It.IsAny<NavigationState>(), true))
                .Returns(supervisorErrorsResult);
            entitiesListViewModelFactory
                .Setup(x => x.GetTopUnansweredQuestions(It.IsAny<string>(), It.IsAny<NavigationState>(), It.IsAny<bool>()))
                .Returns(emptyResult);
            entitiesListViewModelFactory
                .Setup(x => x.GetTopFailedCriticalRulesFromState(It.IsAny<string>(), It.IsAny<NavigationState>()))
                .Returns(emptyResult);
            entitiesListViewModelFactory
                .Setup(x => x.GetTopUnansweredCriticalQuestions(It.IsAny<string>(), It.IsAny<NavigationState>()))
                .Returns(emptyResult);
            entitiesListViewModelFactory.Setup(x => x.MaxNumberOfEntities).Returns(10);

            var viewModel = CreateViewModel(
                interviewRepository: interviewRepository.Object,
                entitiesListViewModelFactory: entitiesListViewModelFactory.Object);

            // Act
            viewModel.Configure(Id.g1.FormatGuid(), Create.Other.NavigationState(interviewRepository.Object));
            await WaitForLoadingToFinishAsync(viewModel);

            // Assert: GetTopEntitiesWithErrors is called with forSupervisor=true and ErrorsCount reflects supervisor scope
            entitiesListViewModelFactory.Verify(
                x => x.GetTopEntitiesWithErrors(It.IsAny<string>(), It.IsAny<NavigationState>(), true),
                Times.Once);
            Assert.That(viewModel.ErrorsCount, Is.EqualTo(expectedErrorCount));
        }


        [Test]
        public void when_configure_and_interview_was_rejected_then_approve_and_reject_commands_should_not_be_executable()
        {
            var commandService = new Mock<ICommandService>();
            var navigationService = new Mock<IViewModelNavigationService>();
            var auditLogService = new Mock<IAuditLogService>();

            var interview = Create.AggregateRoot.StatefulInterview(interviewId: InterviewId);
            var interviewKey = Create.Entity.InterviewKey(5);
            interview.Apply(Create.Event.InterviewKeyAssigned(interviewKey));
            interview.Complete(Id.gA, "", DateTime.UtcNow, null);
            interview.Reject(Id.gA, "", DateTime.UtcNow);

            var statefulInterviewRepository = Abc.SetUp.StatefulInterviewRepository(interview);
            var viewModel = CreateViewModel(interviewRepository: statefulInterviewRepository,
                commandService: commandService.Object,
                navigationService: navigationService.Object,
                auditLogService: auditLogService.Object);
            viewModel.Configure(InterviewId.FormatGuid(), Create.Other.NavigationState(statefulInterviewRepository));

            // Assert
            viewModel.Approve.CanExecute().Should().BeTrue();
            viewModel.Reject.CanExecute().Should().BeFalse();
        }

        private IEntitiesListViewModelFactory CreateDefaultEntitiesListViewModelFactory()
        {
            var defaultResult = new EntitiesListViewModelFactoryResult(Enumerable.Empty<EntityWithErrorsViewModel>(), 0);
            
            return Mock.Of<IEntitiesListViewModelFactory>(x =>
                x.GetTopEntitiesWithErrors(It.IsAny<string>(), It.IsAny<NavigationState>(), It.IsAny<bool>()) == defaultResult &&
                x.GetTopUnansweredQuestions(It.IsAny<string>(), It.IsAny<NavigationState>(), It.IsAny<bool>()) == defaultResult &&
                x.GetTopEntitiesWithComments(It.IsAny<string>(), It.IsAny<NavigationState>()) == defaultResult &&
                x.GetTopUnansweredCriticalQuestions(It.IsAny<string>(), It.IsAny<NavigationState>()) == defaultResult &&
                x.GetTopFailedCriticalRules(It.IsAny<string>(), It.IsAny<NavigationState>()) == defaultResult &&
                x.GetTopFailedCriticalRulesFromState(It.IsAny<string>(), It.IsAny<NavigationState>()) == defaultResult &&
                x.MaxNumberOfEntities == 10
            );
        }

        private SupervisorResolveInterviewViewModel CreateViewModel(IViewModelNavigationService viewModelNavigationService = null,
            ICommandService commandService = null,
            IPrincipal principal = null,
            IMvxMessenger messenger = null,
            IStatefulInterviewRepository interviewRepository = null,
            IEntitiesListViewModelFactory entitiesListViewModelFactory = null,
            ILastCompletionComments lastCompletionComments = null,
            InterviewStateViewModel interviewState = null,
            DynamicTextViewModel dynamicTextViewModel = null,
            IViewModelNavigationService navigationService = null,
            ILogger logger = null,
            IAuditLogService auditLogService = null,
            IPlainStorage<InterviewView> interviewsList = null,
            IUserInteractionService userInteractionService = null,
            IQuestionnaireStorage questionnaireStorage = null)
        {
            
            var stubInterviewsList = new SqliteInmemoryStorage<InterviewView>();
            stubInterviewsList.Store(new InterviewView
            {
                InterviewId = InterviewId,
                Id = InterviewId.FormatGuid()
            });

            var interviewRepositoryImpl = interviewRepository ??
                                          Abc.SetUp.StatefulInterviewRepository(
                                              Create.AggregateRoot.StatefulInterview(interviewId: InterviewId));
            
            var defaultEntitiesFactory = entitiesListViewModelFactory ?? CreateDefaultEntitiesListViewModelFactory();
            
            return new SupervisorResolveInterviewViewModel(
                commandService ?? Create.Service.CommandService(),
                principal ?? Mock.Of<IPrincipal>(x => x.IsAuthenticated == true && x.CurrentUserIdentity == Mock.Of<IUserIdentity>(y => y.UserId == Id.gA)),
                interviewRepositoryImpl,
                questionnaireStorage ?? Mock.Of<IQuestionnaireStorage>(),
                defaultEntitiesFactory,
                lastCompletionComments ?? Mock.Of<ILastCompletionComments>(),
                interviewState ?? new InterviewStateViewModel(
                    interviewRepositoryImpl,
                    Mock.Of<IInterviewStateCalculationStrategy>(_ => 
                        _.GetInterviewSimpleStatus(It.IsAny<IStatefulInterview>()) == new InterviewSimpleStatus() ),
                    questionnaireStorage ?? Mock.Of<IQuestionnaireStorage>()),
                dynamicTextViewModel ?? Create.ViewModel.DynamicTextViewModel(),
                navigationService ?? Mock.Of<IViewModelNavigationService>(),
                logger ?? Mock.Of<ILogger>(),
                auditLogService ?? Mock.Of<IAuditLogService>(),
                interviewsList ?? stubInterviewsList,
                userInteractionService ?? Mock.Of<IUserInteractionService>(),
                Mock.Of<ICalendarEventStorage>()
                );
        }
    }
}
