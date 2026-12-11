using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using NUnit.Framework;
using WB.Core.BoundedContexts.Designer.Views.Questionnaire.ChangeHistory;
using WB.Core.BoundedContexts.Designer.Views.Questionnaire.Edit;
using WB.Core.SharedKernels.SurveySolutions.Api.Designer;
using WB.Tests.Abc;
using WB.UI.Designer.Controllers.Api.Tester;

namespace WB.Tests.Unit.Designer.Api.Tester
{
    [TestOf(typeof(QuestionnairesController))]
    public class QuestionnairesControllerTests
    {
        [Test]
        public void should_require_upgrade_for_tester_protocol_61_and_accept_current_protocol()
        {
            var views = new Mock<IQuestionnaireViewFactory>();
            var controller = new QuestionnairesController(views.Object, null, null, null, null, null, null, null, null);
            var id = new QuestionnaireRevision(Id.g1);

            var oldResult = (StatusCodeResult)controller.Get(id, 61);
            Assert.That(oldResult.StatusCode, Is.EqualTo(StatusCodes.Status426UpgradeRequired));
            views.Verify(x => x.Load(It.IsAny<QuestionnaireRevision>()), Times.Never);

            var currentResult = (StatusCodeResult)controller.Get(id, ApiVersion.CurrentTesterProtocolVersion);
            Assert.That(currentResult.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            views.Verify(x => x.Load(It.IsAny<QuestionnaireRevision>()), Times.Once);
        }
    }
}
