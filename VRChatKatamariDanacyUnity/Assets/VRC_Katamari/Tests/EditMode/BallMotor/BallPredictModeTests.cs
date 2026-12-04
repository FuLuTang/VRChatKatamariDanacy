using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// Pins the versus prediction mode of <c>KatamariBallMotor</c>: off by default, the single-player ledger path
    /// unchanged while it is off, and (on) absorbs counted locally without the local ledger, queued for the owner.
    /// Reflection only, like the other motor tests. Needs a GameObject, so it runs in Unity, not in the local gate.
    /// </summary>
    public class BallPredictModeTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private GameObject host;
        private Component motor;
        private Type motorType;

        [SetUp]
        public void SetUp()
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                motorType = a.GetType("VRCKatamari.BallMotor.KatamariBallMotor");
                if (motorType != null) break;
            }
            Assert.IsNotNull(motorType, "KatamariBallMotor type not loaded");
            host = new GameObject("BallPredictModeTests");
            motor = host.AddComponent(motorType);
            Invoke("Start");
        }

        [TearDown]
        public void TearDown()
        {
            if (host != null) UnityEngine.Object.DestroyImmediate(host);
        }

        private object Invoke(string name, params object[] args)
        {
            MethodInfo method = motorType.GetMethod(name, Any);
            Assert.IsNotNull(method, name + " not found");
            return method.Invoke(motor, args);
        }

        private object Field(string name)
        {
            FieldInfo f = motorType.GetField(name, Any);
            Assert.IsNotNull(f, name + " not found");
            return f.GetValue(motor);
        }

        private void SetField(string name, object value)
        {
            FieldInfo f = motorType.GetField(name, Any);
            Assert.IsNotNull(f, name + " not found");
            f.SetValue(motor, value);
        }

        private bool HasLocalRow()
        {
            return (bool)Field("hasLocalRow");
        }

        // Queues one accepted candidate straight into the pending arrays, then runs the commit stage.
        private void CommitOneCandidate(string itemId, long growthMm3)
        {
            Invoke("EnsureCandidateBuffers");
            ((bool[])Field("pendingAccepted"))[0] = true;
            ((string[])Field("pendingItemIds"))[0] = itemId;
            ((int[])Field("pendingGenerations"))[0] = 1;
            ((long[])Field("pendingGrowthMm3"))[0] = growthMm3;
            SetField("pendingCandidateCount", 1);
            Invoke("CommitAcceptedAbsorbs", Vector3.zero, Vector3.up);
        }

        [Test]
        public void PredictModeIsOffByDefault()
        {
            Assert.IsFalse((bool)Invoke("IsPredictMode"));
            Invoke("SetPredictMode", true);
            Assert.IsTrue((bool)Invoke("IsPredictMode"));
            Invoke("SetPredictMode", false);
            Assert.IsFalse((bool)Invoke("IsPredictMode"));
        }

        [Test]
        public void SetVersusGrowthIsRefusedWhenPredictModeIsOff()
        {
            Assert.IsFalse((bool)Invoke("SetVersusGrowthMm3", 1000L));
        }

        [Test]
        public void SetVersusGrowthSetsTheConfirmedGrowthAndRefusesNegatives()
        {
            if (!HasLocalRow()) Assert.Ignore("no local ledger row in this test setup");
            Invoke("SetPredictMode", true);
            Assert.IsFalse((bool)Invoke("SetVersusGrowthMm3", -1L));
            Assert.IsTrue((bool)Invoke("SetVersusGrowthMm3", 123456789L));
            Assert.AreEqual(123456789L, (long)Invoke("GetConfirmedVolumeMm3"));
            Assert.IsTrue((bool)Invoke("SetVersusGrowthMm3", 0L));
            Assert.AreEqual(0L, (long)Invoke("GetConfirmedVolumeMm3"));
        }

        [Test]
        public void PredictedOutRingReadsSafelyOutOfRange()
        {
            Assert.AreEqual(0, (int)Invoke("GetPredictedOutCount"));
            Assert.Greater((int)Invoke("GetPredictedOutCapacity"), 0);
            Assert.AreEqual("", (string)Invoke("GetPredictedOutItemId", 0));
            Assert.AreEqual("", (string)Invoke("GetPredictedOutItemId", -1));
            Assert.AreEqual(0L, (long)Invoke("GetPredictedOutGainMm3", 0));
            Assert.AreEqual(0L, (long)Invoke("GetPredictedOutGainMm3", 99999));
        }

        [Test]
        public void WithPredictModeOffTheOldPathWritesTheLocalLedgerAndNotTheOutRing()
        {
            if (!HasLocalRow()) Assert.Ignore("no local ledger row in this test setup");
            long before = (long)Invoke("GetConfirmedLedgerVolumeUnits");
            CommitOneCandidate("predict-test-old", 5000000L);
            Assert.AreEqual(0, (int)Invoke("GetPredictedOutCount"), "the old path never fills the out ring");
            Assert.Greater((long)Invoke("GetConfirmedLedgerVolumeUnits"), before,
                "the old path commits to the local ledger");
        }

        [Test]
        public void PredictModeCountsTheAbsorbAndQueuesItWithoutTheLocalLedger()
        {
            if (!HasLocalRow()) Assert.Ignore("no local ledger row in this test setup");
            Invoke("SetPredictMode", true);
            int commitCountBefore = (int)Field("commitCount");
            long before = (long)Invoke("GetConfirmedLedgerVolumeUnits");
            CommitOneCandidate("predict-test-new", 5000000L);
            Assert.AreEqual(1, (int)Invoke("GetPredictedOutCount"));
            Assert.AreEqual("predict-test-new", (string)Invoke("GetPredictedOutItemId", 0));
            long gain = (long)Invoke("GetPredictedOutGainMm3", 0);
            Assert.Greater(gain, 0L);
            Assert.AreEqual(before + gain, (long)Invoke("GetConfirmedLedgerVolumeUnits"));
            Assert.AreEqual(commitCountBefore, (int)Field("commitCount"), "the local commit table is untouched");
            Assert.AreEqual(0, (int)Field("pendingCandidateCount"), "the absorbed candidate leaves the queue");
        }
    }
}
