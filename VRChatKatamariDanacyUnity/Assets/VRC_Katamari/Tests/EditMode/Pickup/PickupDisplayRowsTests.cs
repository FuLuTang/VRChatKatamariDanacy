using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// Pins <c>PickupFieldHost.CopyDisplayRows</c>, the read-only copy of "the N biggest plus the M most recent"
    /// that the versus remote ball sends (5 + 5): the same rule as the host's own display cap, with a smaller
    /// cap, over the attach history the host holds. The fixture writes that history directly (six props,
    /// attach order 0..5) because the attach itself needs the whole motor loop.
    /// </summary>
    public class PickupDisplayRowsTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private GameObject motorHost;
        private GameObject fieldHost;
        private GameObject[] props;
        private Component motor;
        private Component field;
        private Type motorType;
        private Type fieldType;

        [SetUp]
        public void SetUp()
        {
            motorType = FindType("VRCKatamari.BallMotor.KatamariBallMotor");
            fieldType = FindType("VRCKatamari.Pickup.PickupFieldHost");
            Assert.IsNotNull(motorType);
            Assert.IsNotNull(fieldType);
            motorHost = new GameObject("PickupDisplayRowsTestsMotor");
            motor = motorHost.AddComponent(motorType);
            Invoke(motor, motorType, "Start");

            props = new GameObject[6];
            var transforms = new Transform[6];
            var ids = new string[6];
            var kinds = new string[6];
            var bounds = new Vector3[6];
            var growth = new long[6];
            for (int i = 0; i < 6; i++)
            {
                props[i] = new GameObject("prop" + i);
                props[i].transform.position = new Vector3(20f + i, 0.4f, 0f);
                transforms[i] = props[i].transform;
                ids[i] = "prop" + i;
                kinds[i] = "furniture";
                bounds[i] = Vector3.one * 0.1f;
                growth[i] = 1000000L;
            }
            fieldHost = new GameObject("PickupDisplayRowsTestsField");
            field = fieldHost.AddComponent(fieldType);
            SetField("motor", motor);
            SetField("propTransforms", transforms);
            SetField("itemIds", ids);
            SetField("kinds", kinds);
            SetField("propBounds", bounds);
            SetField("propGrowthMm3", growth);
            Invoke(field, fieldType, "Start");

            // Attach order 0..5; volume keys 10, 50, 20, 5, 40, 30.
            long[] keys = { 10, 50, 20, 5, 40, 30 };
            var seq = new int[6];
            var hist = new int[6];
            for (int i = 0; i < 6; i++) { seq[i] = i; hist[i] = i; }
            SetField("displaySeq", seq);
            SetField("displayKey", keys);
            SetField("displayHist", hist);
            SetField("displayHistCount", 6);
        }

        [TearDown]
        public void TearDown()
        {
            if (fieldHost != null) UnityEngine.Object.DestroyImmediate(fieldHost);
            if (motorHost != null) UnityEngine.Object.DestroyImmediate(motorHost);
            if (props != null)
            {
                for (int i = 0; i < props.Length; i++)
                {
                    if (props[i] != null) UnityEngine.Object.DestroyImmediate(props[i]);
                }
            }
        }

        private int[] Copy(int big, int recent, int capacity, out int written)
        {
            var rows = new int[capacity];
            written = (int)Invoke(field, fieldType, "CopyDisplayRows", big, recent, rows);
            return rows;
        }

        [Test]
        public void TheBiggestComeFirstThenTheMostRecentThatAreNotAmongThem()
        {
            int written;
            int[] rows = Copy(2, 2, 8, out written);
            Assert.AreEqual(4, written);
            // Biggest: row 1 (50), row 4 (40). Recent, newest first, skipping those: rows 5 and 3.
            Assert.AreEqual(1, rows[0]);
            Assert.AreEqual(4, rows[1]);
            Assert.AreEqual(5, rows[2]);
            Assert.AreEqual(3, rows[3]);
        }

        [Test]
        public void ABigPropThatIsAlsoRecentIsCountedOnceAndTheRecentGroupReachesFurtherBack()
        {
            int written;
            int[] rows = Copy(1, 3, 8, out written);
            // Biggest: row 1. Recent: 5, 4, 3 (none is row 1).
            Assert.AreEqual(4, written);
            Assert.AreEqual(1, rows[0]);
            Assert.AreEqual(5, rows[1]);
            Assert.AreEqual(4, rows[2]);
            Assert.AreEqual(3, rows[3]);
            // Now the newest prop is also the biggest: recent skips it and reaches one further back.
            SetField("displayKey", new long[] { 10, 50, 20, 5, 40, 99 });
            rows = Copy(1, 3, 8, out written);
            Assert.AreEqual(5, rows[0]);
            Assert.AreEqual(4, rows[1]);
            Assert.AreEqual(3, rows[2]);
            Assert.AreEqual(2, rows[3]);
        }

        [Test]
        public void BuriedPropsAreLeftOut()
        {
            SetField("displayBuried", new[] { false, true, false, false, false, true });
            int written;
            int[] rows = Copy(2, 2, 8, out written);
            Assert.AreEqual(4, written);
            Assert.AreEqual(4, rows[0], "row 1 and row 5 are buried");
            Assert.AreEqual(2, rows[1]);
            Assert.AreEqual(3, rows[2]);
            Assert.AreEqual(0, rows[3]);
        }

        [Test]
        public void TheOutputIsCutToItsLengthAndAZeroCapWritesNothing()
        {
            int written;
            Copy(5, 5, 3, out written);
            Assert.AreEqual(3, written);
            Copy(0, 0, 8, out written);
            Assert.AreEqual(0, written);
        }

        [Test]
        public void ItChangesNothingInTheHostsOwnDisplayGroups()
        {
            int shownBefore = (int)Invoke(field, fieldType, "GetDisplayedCount");
            int written;
            Copy(5, 5, 10, out written);
            Assert.AreEqual(shownBefore, (int)Invoke(field, fieldType, "GetDisplayedCount"));
        }

        private void SetField(string name, object value)
        {
            FieldInfo info = fieldType.GetField(name, Any);
            Assert.IsNotNull(info, name + " field not found");
            info.SetValue(field, value);
        }

        private static object Invoke(Component target, Type type, string name, params object[] args)
        {
            MethodInfo method = type.GetMethod(name, Any);
            Assert.IsNotNull(method, name + " not found");
            return method.Invoke(target, args);
        }

        private static Type FindType(string fullName)
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type candidate = assembly.GetType(fullName);
                if (candidate != null) return candidate;
            }
            return null;
        }
    }
}
