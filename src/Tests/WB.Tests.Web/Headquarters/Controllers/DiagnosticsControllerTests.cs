using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Moq;
using NUnit.Framework;
using WB.Core.BoundedContexts.Headquarters.Services;
using WB.Core.BoundedContexts.Headquarters.Views.User;
using WB.UI.Headquarters.Controllers;

namespace WB.Tests.Web.Headquarters.Controllers
{
    [TestOf(typeof(DiagnosticsController))]
    public class DiagnosticsControllerTests
    {
        [Test]
        public async Task when_uploading_tablet_info_should_use_current_user_identity()
        {
            var userId = Guid.NewGuid();
            var user = Mock.Of<IAuthorizedUser>(u => u.Id == userId && u.UserName == "admin");
            var tablets = new Mock<ITabletInformationService>();
            var controller = new DiagnosticsController(tablets.Object,
                Mock.Of<ILogger<DiagnosticsController>>(), user);
            await using var stream = new MemoryStream(new byte[] { 1, 2, 3 });
            var file = new FormFile(stream, 0, stream.Length, "file", "tablet.zip");

            await controller.TabletInfos(file);

            tablets.Verify(t => t.SaveTabletInformation(
                It.Is<byte[]>(bytes => bytes.Length == 3), "manual-restore",
                It.Is<UserView>(u => u.PublicKey == userId && u.UserName == "admin")), Times.Once);
        }
    }
}
