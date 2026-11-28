using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// The pure part of "complete a behaviour's variable table before CopyProxyToUdon": which
    /// exported program symbols the table lacks (<c>UdonVariableAccess.MissingSymbols</c>).
    /// Reflection, like the other editor-code tests; adding the variables needs UdonSharp and a
    /// scene and is checked by the assembler's read-back.
    /// </summary>
    public class UdonMissingSymbolsTests
    {
        private MethodInfo method;

        [SetUp]
        public void SetUp()
        {
            Type type = null;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = assembly.GetType("VRCKatamari.Editor.Hub.UdonVariableAccess", false);
                if (type != null) break;
            }
            Assert.IsNotNull(type, "UdonVariableAccess not loaded");
            method = type.GetMethod("MissingSymbols", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method);
        }

        private List<string> Missing(string[] exported, string[] present)
        {
            return (List<string>)method.Invoke(null, new object[] { exported, new HashSet<string>(present) });
        }

        [Test]
        public void ANewerProgramLacksTheFieldsAddedSinceTheTableWasMade()
        {
            string[] exported = { "settings", "records", "pager", "fx", "staticTexts" };
            string[] table = { "___UdonSharpBehaviourVersion___", "settings", "records" };
            CollectionAssert.AreEqual(new[] { "pager", "fx", "staticTexts" }, Missing(exported, table));
        }

        [Test]
        public void ACompleteTableMissesNothingAndExtrasAreIgnored()
        {
            Assert.IsEmpty(Missing(new[] { "a", "b" }, new[] { "a", "b", "oldField" }));
        }

        [Test]
        public void NoExportedSymbolsMeansNothingToAdd()
        {
            Assert.IsEmpty(Missing(new string[0], new[] { "a" }));
            Assert.IsEmpty((List<string>)method.Invoke(null, new object[] { null, new HashSet<string>() }));
        }

        [Test]
        public void AnEmptyTableMissesEverything()
        {
            CollectionAssert.AreEqual(new[] { "a", "b" }, Missing(new[] { "a", "b" }, new string[0]));
        }

        private bool Stale(string[] names, Type[] types, Dictionary<string, Type> cached)
        {
            Type access = method.DeclaringType;
            MethodInfo stale = access.GetMethod("TypeCacheIsStale", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(stale);
            return (bool)stale.Invoke(null, new object[] { names, types, cached });
        }

        [Test]
        public void ACacheBuiltBeforeAFieldWasAddedIsStale()
        {
            var cached = new Dictionary<string, Type> { { "settings", typeof(object) }, { "records", typeof(object) } };
            Assert.IsTrue(Stale(new[] { "settings", "records", "pager" },
                new[] { typeof(object), typeof(object), typeof(object) }, cached));
        }

        [Test]
        public void ACacheWithEveryFieldAndTypeIsFresh()
        {
            var cached = new Dictionary<string, Type> { { "a", typeof(int) }, { "b", typeof(string) }, { "extra", typeof(float) } };
            Assert.IsFalse(Stale(new[] { "a", "b" }, new[] { typeof(int), typeof(string) }, cached));
        }

        [Test]
        public void AFieldWhoseTypeChangedMakesTheCacheStale()
        {
            var cached = new Dictionary<string, Type> { { "a", typeof(int) } };
            Assert.IsTrue(Stale(new[] { "a" }, new[] { typeof(float) }, cached));
        }

        [Test]
        public void NoDefinedFieldsIsNeverStaleAndNoCacheIsStaleWhenThereAreFields()
        {
            Assert.IsFalse(Stale(new string[0], new Type[0], new Dictionary<string, Type>()));
            Assert.IsTrue(Stale(new[] { "a" }, new[] { typeof(int) }, null));
        }
    }
}
