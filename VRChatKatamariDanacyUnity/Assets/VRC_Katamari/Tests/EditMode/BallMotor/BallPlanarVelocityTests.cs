using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// Pins <c>KatamariBallMotor.AddPlanarVelocity</c>, the one push the versus bounce gives the local ball:
    /// it adds to x and z, leaves y alone and ignores a non-finite change. Reflection only, like the other
    /// motor tests (this assembly does not reference the runtime assembly).
    /// </summary>
    public class BallPlanarVelocityTests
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
            host = new GameObject("BallPlanarVelocityTests");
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

        private Vector3 Velocity()
        {
            return (Vector3)Invoke("GetPlanarVelocity");
        }

        [Test]
        public void ADeltaAddsToXAndZAndLeavesYAlone()
        {
            Vector3 before = Velocity();
            Invoke("AddPlanarVelocity", new Vector3(1.5f, 9f, -2f));
            Vector3 after = Velocity();
            Assert.AreEqual(before.x + 1.5f, after.x, 1e-5f);
            Assert.AreEqual(before.y, after.y, 1e-5f, "only the horizontal part is taken");
            Assert.AreEqual(before.z - 2f, after.z, 1e-5f);
            Invoke("AddPlanarVelocity", new Vector3(0.5f, 0f, 0.5f));
            Assert.AreEqual(before.x + 2f, Velocity().x, 1e-5f, "deltas accumulate");
        }

        [Test]
        public void ANonFiniteDeltaIsIgnored()
        {
            Vector3 before = Velocity();
            Invoke("AddPlanarVelocity", new Vector3(float.NaN, 0f, 1f));
            Invoke("AddPlanarVelocity", new Vector3(0f, 0f, float.PositiveInfinity));
            Assert.AreEqual(before, Velocity());
        }
    }
}
