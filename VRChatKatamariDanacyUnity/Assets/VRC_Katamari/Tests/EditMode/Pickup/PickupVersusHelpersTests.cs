using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// Pins the versus helpers of <c>PickupFieldHost</c> (GetPropRowOf, IsPropAttached, MarkTakenByOther,
    /// UndoAttach). The host is built without Start: the few private columns these methods read are
    /// written by reflection. Needs GameObjects, so it runs in Unity, not in the local gate.
    /// </summary>
    public class PickupVersusHelpersTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private GameObject hostObject;
        private GameObject parentObject;
        private GameObject rootObject;
        private GameObject propObject;
        private Component host;
        private Type hostType;

        [SetUp]
        public void SetUp()
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                hostType = a.GetType("VRCKatamari.Pickup.PickupFieldHost");
                if (hostType != null) break;
            }
            Assert.IsNotNull(hostType, "PickupFieldHost type not loaded");
            hostObject = new GameObject("PickupVersusHelpersTests");
            host = hostObject.AddComponent(hostType);
            parentObject = new GameObject("OriginalParent");
            rootObject = new GameObject("AttachmentRoot");
            propObject = new GameObject("Prop");
            propObject.transform.SetParent(parentObject.transform);
            propObject.transform.localPosition = new Vector3(1f, 2f, 3f);
            propObject.transform.localRotation = Quaternion.Euler(0f, 30f, 0f);

            SetField("propCount", 1);
            SetField("itemIds", new string[] { "item-0" });
            SetField("propStates", new int[] { 0 });
            SetField("propTransforms", new Transform[] { propObject.transform });
            SetField("originalParents", new Transform[] { parentObject.transform });
            SetField("originalLocalPositions", new Vector3[] { propObject.transform.localPosition });
            SetField("originalLocalRotations", new Quaternion[] { propObject.transform.localRotation });
            SetField("originalActiveStates", new bool[] { true });
            SetField("queuedIndices", new int[4]);
            SetField("queuedCount", 0);
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(hostObject);
            UnityEngine.Object.DestroyImmediate(parentObject);
            UnityEngine.Object.DestroyImmediate(rootObject);
        }

        private object Invoke(string name, params object[] args)
        {
            MethodInfo method = hostType.GetMethod(name, Any);
            Assert.IsNotNull(method, name + " not found");
            return method.Invoke(host, args);
        }

        private void SetField(string name, object value)
        {
            FieldInfo f = hostType.GetField(name, Any);
            Assert.IsNotNull(f, name + " not found");
            f.SetValue(host, value);
        }

        private int State()
        {
            FieldInfo f = hostType.GetField("propStates", Any);
            return ((int[])f.GetValue(host))[0];
        }

        // Puts the prop in the state AttachProp leaves it in, without the motor.
        private void FakeAttach()
        {
            propObject.transform.SetParent(rootObject.transform);
            propObject.transform.localPosition = new Vector3(0.1f, 0.2f, 0.3f);
            SetField("propStates", new int[] { 1 });
            SetField("attachedCount", 1);
        }

        [Test]
        public void GetPropRowOfFindsKnownIdsAndReturnsMinusOneOtherwise()
        {
            Assert.AreEqual(0, (int)Invoke("GetPropRowOf", "item-0"));
            Assert.AreEqual(-1, (int)Invoke("GetPropRowOf", "nope"));
            Assert.AreEqual(-1, (int)Invoke("GetPropRowOf", ""));
            Assert.AreEqual(-1, (int)Invoke("GetPropRowOf", new object[] { null }));
        }

        [Test]
        public void IsPropAttachedIsFalseOutOfRangeAndForFreeRows()
        {
            Assert.IsFalse((bool)Invoke("IsPropAttached", 0));
            Assert.IsFalse((bool)Invoke("IsPropAttached", -1));
            Assert.IsFalse((bool)Invoke("IsPropAttached", 5));
            FakeAttach();
            Assert.IsTrue((bool)Invoke("IsPropAttached", 0));
        }

        [Test]
        public void MarkTakenByOtherActsOnlyOnAFreeRowAndOnlyOnce()
        {
            Assert.IsTrue((bool)Invoke("MarkTakenByOther", 0));
            Assert.AreEqual(2, State(), "hidden");
            Assert.IsFalse(propObject.activeSelf);
            Assert.IsFalse((bool)Invoke("MarkTakenByOther", 0), "a second call does nothing");
            Assert.IsFalse((bool)Invoke("MarkTakenByOther", 7));
        }

        [Test]
        public void MarkTakenByOtherLeavesTheFaultCountersAlone()
        {
            Invoke("MarkTakenByOther", 0);
            Assert.AreEqual(0, (int)hostType.GetField("hiddenCount", Any).GetValue(host));
        }

        [Test]
        public void UndoAttachRefusesNonAttachedRows()
        {
            Assert.IsFalse((bool)Invoke("UndoAttach", 0, true));
            Assert.IsFalse((bool)Invoke("UndoAttach", 3, false));
        }

        [Test]
        public void UndoAttachWithoutHideReturnsThePropToItsOriginalParentAndPose()
        {
            FakeAttach();
            Assert.IsTrue((bool)Invoke("UndoAttach", 0, false));
            Assert.AreEqual(0, State(), "free again");
            Assert.AreSame(parentObject.transform, propObject.transform.parent);
            Assert.AreEqual(new Vector3(1f, 2f, 3f), propObject.transform.localPosition);
            Assert.IsTrue(propObject.activeSelf);
            Assert.AreEqual(0, (int)hostType.GetField("attachedCount", Any).GetValue(host));
        }

        [Test]
        public void UndoAttachWithHideEndsHidden()
        {
            FakeAttach();
            Assert.IsTrue((bool)Invoke("UndoAttach", 0, true));
            Assert.AreEqual(2, State());
            Assert.IsFalse(propObject.activeSelf);
            Assert.AreSame(parentObject.transform, propObject.transform.parent);
        }
    }
}
