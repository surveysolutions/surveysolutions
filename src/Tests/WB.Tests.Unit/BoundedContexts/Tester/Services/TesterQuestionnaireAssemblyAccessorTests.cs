using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Moq;
using NUnit.Framework;
using WB.Core.Infrastructure.FileSystem;
using WB.Core.BoundedContexts.Tester.Implementation.Services;

namespace WB.Tests.Unit.BoundedContexts.Tester.Services
{
    [TestFixture]
    [TestOf(typeof(TesterQuestionnaireAssemblyAccessor))]
    public class TesterQuestionnaireAssemblyAccessorTests
    {
        [Test]
        public void when_storing_and_removing_questionnaire_versions_should_resolve_assemblies_by_version()
        {
            var files = new Dictionary<string, byte[]>();
            var questionnaireId = Guid.NewGuid();
            var leftoverAssemblyPath = Path.Combine("assemblies", $"dir-{questionnaireId}", "leftover.dll");
            files[leftoverAssemblyPath] = new byte[] { 0 };

            var fileSystem = new Mock<IFileSystemAccessor>();
            fileSystem.Setup(x => x.CombinePath(It.IsAny<string>(), It.IsAny<string>()))
                .Returns<string, string>(Path.Combine);
            fileSystem.Setup(x => x.IsDirectoryExists(It.IsAny<string>())).Returns(true);
            fileSystem.Setup(x => x.GetFilesInDirectory(It.IsAny<string>(), false))
                .Returns<string, bool>((directory, _) => files.Keys.Where(path => Path.GetDirectoryName(path) == directory).ToArray());
            fileSystem.Setup(x => x.IsFileExists(It.IsAny<string>())).Returns<string>(files.ContainsKey);
            fileSystem.Setup(x => x.WriteAllBytes(It.IsAny<string>(), It.IsAny<byte[]>()))
                .Callback<string, byte[]>((path, bytes) => files[path] = bytes);
            fileSystem.Setup(x => x.DeleteFile(It.IsAny<string>()))
                .Callback<string>(path => files.Remove(path));
            fileSystem.Setup(x => x.ReadAllBytes(It.IsAny<string>(), null, null))
                .Returns<string, long?, long?>((path, _, _) => files[path]);

            var accessor = new TesterQuestionnaireAssemblyAccessor("assemblies", fileSystem.Object);

            accessor.StoreAssembly(questionnaireId, 1, Convert.ToBase64String(new byte[] { 1 }));
            accessor.StoreAssembly(questionnaireId, 2, Convert.ToBase64String(new byte[] { 2 }));

            Assert.That(files.ContainsKey(leftoverAssemblyPath), Is.False);
            Assert.That(accessor.GetAssemblyAsByteArray(questionnaireId, 1), Is.EqualTo(new byte[] { 1 }));
            Assert.That(accessor.GetAssemblyAsByteArray(questionnaireId, 2), Is.EqualTo(new byte[] { 2 }));
            Assert.That(accessor.IsQuestionnaireAssemblyExists(questionnaireId, 1), Is.True);
            Assert.That(accessor.IsQuestionnaireAssemblyExists(questionnaireId, 3), Is.False);
            Assert.That(accessor.GetAssemblyAsByteArray(questionnaireId, 3), Is.Null);

            accessor.RemoveAssembly(questionnaireId, 1);

            Assert.That(accessor.IsQuestionnaireAssemblyExists(questionnaireId, 1), Is.False);
            Assert.That(accessor.GetAssemblyAsByteArray(questionnaireId, 2), Is.EqualTo(new byte[] { 2 }));
        }
    }
}
