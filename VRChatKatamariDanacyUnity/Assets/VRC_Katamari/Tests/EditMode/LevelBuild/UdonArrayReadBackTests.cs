using System;
using System.Reflection;
using NUnit.Framework;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// 数组字段 Udon 回读判定的规则：期望非空必须找到且逐项相等；期望为空时没找到、null、空数组都一致。
    /// 判定函数在 Assembly-CSharp-Editor（<c>UdonVariableAccess.ArrayReadBackMatches</c>），测试程序集只引用
    /// Runtime，所以用反射调用，和其它导入器测试一致。
    /// </summary>
    public class UdonArrayReadBackTests
    {
        private const string TypeName = "VRCKatamari.Editor.Hub.UdonVariableAccess, Assembly-CSharp-Editor";

        private static bool Matches(bool found, object read, Array expected)
        {
            Type type = Type.GetType(TypeName);
            Assert.IsNotNull(type, TypeName + " not loaded");
            MethodInfo method = type.GetMethod("ArrayReadBackMatches",
                BindingFlags.Public | BindingFlags.Static);
            Assert.IsNotNull(method, "ArrayReadBackMatches is missing");
            return (bool)method.Invoke(null, new object[] { found, read, expected });
        }

        [Test]
        public void EmptyExpectedAcceptsMissingNullAndEmptyArray()
        {
            Assert.IsTrue(Matches(false, null, new string[0]), "名字不在变量表里");
            Assert.IsTrue(Matches(true, null, new string[0]), "值为 null");
            Assert.IsTrue(Matches(true, new string[0], new string[0]), "空数组");
            Assert.IsTrue(Matches(false, null, new int[0]));
        }

        [Test]
        public void EmptyExpectedRejectsANonEmptyRead()
        {
            Assert.IsFalse(Matches(true, new[] { "a" }, new string[0]));
            Assert.IsFalse(Matches(true, new[] { 1 }, new int[0]));
        }

        [Test]
        public void NonEmptyExpectedMustBeFound()
        {
            Assert.IsFalse(Matches(false, null, new[] { "a" }));
            Assert.IsFalse(Matches(true, null, new[] { "a" }));
            Assert.IsFalse(Matches(false, new[] { "a" }, new[] { "a" }), "没找到时即使值恰好相同也不一致");
        }

        [Test]
        public void NonEmptyExpectedComparesEveryItem()
        {
            Assert.IsTrue(Matches(true, new[] { "a", "b" }, new[] { "a", "b" }));
            Assert.IsTrue(Matches(true, new[] { 3, 0, 7 }, new[] { 3, 0, 7 }));
            Assert.IsFalse(Matches(true, new[] { "a", "c" }, new[] { "a", "b" }));
            Assert.IsFalse(Matches(true, new[] { "a" }, new[] { "a", "b" }), "长度不同");
            Assert.IsFalse(Matches(true, new string[0], new[] { "a" }));
        }
    }
}
