using System.Reflection;
using System.Runtime.Versioning;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class CoreAssemblyTests
    {
        [TestMethod]
        public void CoreAssemblyCanBeLoadedWithExpectedIdentityAndFramework()
        {
            Assembly assembly = Assembly.Load("MarketReplayLab.Core");

            Assert.IsNotNull(assembly);
            Assert.AreEqual("MarketReplayLab.Core", assembly.GetName().Name);

            TargetFrameworkAttribute framework =
                assembly.GetCustomAttribute<TargetFrameworkAttribute>();

            Assert.IsNotNull(framework);
            Assert.AreEqual(".NETFramework,Version=v4.8", framework.FrameworkName);
        }
    }
}
