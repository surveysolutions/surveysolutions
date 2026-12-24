using NUnit.Framework;
using WB.Core.GenericSubdomains.Portable.Implementation;

namespace WB.Tests.Unit.GenericSubdomains.Utils.PasswordHasherTests
{
    internal class when_hashing__hello_world__password : PasswordHasherTestContext
    {
        [Test]
        public void should_hash()
        {
            PasswordHasher hasher = CreatePasswordHasher();
            string result = hasher.Hash("привет world");
            Assert.That(result, Is.EqualTo("45e08bb98ecaf19d96ca0046ae994ba7f83fa83d"));
        }
    }
}
