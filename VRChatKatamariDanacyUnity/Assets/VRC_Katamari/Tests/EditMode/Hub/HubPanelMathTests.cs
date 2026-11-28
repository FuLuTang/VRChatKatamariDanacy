using NUnit.Framework;
using VRCKatamari.Hub;
using VRCKatamari.Story.Hub;

namespace VRCKatamari.Tests
{
    public class HubPanelMathTests
    {
        [Test]
        public void EverySettingHasOneKindAndThePanelsCountsAddUp()
        {
            int segments = 0, switches = 0, steppers = 0;
            for (int id = 0; id < HubSettingsMath.Count; id++)
            {
                int kind = HubPanelMath.Kind(id);
                if (kind == HubPanelMath.KindSegment) segments++;
                else if (kind == HubPanelMath.KindSwitch) switches++;
                else steppers++;
            }
            // Design: 3 segments (control mode, vibration, language), 6 switches, 6 steppers.
            Assert.AreEqual(3, segments);
            Assert.AreEqual(6, switches);
            Assert.AreEqual(6, steppers);
        }

        [Test]
        public void NamedKindsHaveTwoOrThreeOptionsAndSteppersNone()
        {
            for (int id = 0; id < HubSettingsMath.Count; id++)
            {
                int count = HubPanelMath.OptionCount(id);
                if (HubPanelMath.Kind(id) == HubPanelMath.KindStepper) Assert.AreEqual(0, count, "id " + id);
                else
                {
                    Assert.GreaterOrEqual(count, 2, "id " + id);
                    Assert.LessOrEqual(count, HubPanelMath.MaxOptions, "id " + id);
                }
            }
            Assert.AreEqual(2, HubPanelMath.OptionCount(HubSettingsMath.ControlMode));
            Assert.AreEqual(3, HubPanelMath.OptionCount(HubSettingsMath.Haptics));
            Assert.AreEqual(3, HubPanelMath.OptionCount(HubSettingsMath.Language));
            Assert.AreEqual(2, HubPanelMath.OptionCount(HubSettingsMath.LowEffects));
        }

        [Test]
        public void OnlyTheValuesOptionIsShown()
        {
            Assert.IsTrue(HubPanelMath.OptionShown(HubSettingsMath.Haptics, 2, 2));
            Assert.IsFalse(HubPanelMath.OptionShown(HubSettingsMath.Haptics, 2, 1));
            Assert.IsTrue(HubPanelMath.OptionShown(HubSettingsMath.PushCue, 1, 1));
            Assert.IsTrue(HubPanelMath.OptionShown(HubSettingsMath.PushCue, 0, 0));
            // A stepper shows no named option; an out-of-range value is clamped first.
            Assert.IsFalse(HubPanelMath.OptionShown(HubSettingsMath.MusicVolume, 5, 5));
            Assert.IsTrue(HubPanelMath.OptionShown(HubSettingsMath.Language, 99, 2));
        }

        [Test]
        public void MeterRunsFromTheLowestToTheHighestStep()
        {
            Assert.AreEqual(0f, HubPanelMath.MeterFraction(HubSettingsMath.MusicVolume, 0), 1e-6f);
            Assert.AreEqual(0.8f, HubPanelMath.MeterFraction(HubSettingsMath.MusicVolume, 8), 1e-6f);
            Assert.AreEqual(1f, HubPanelMath.MeterFraction(HubSettingsMath.VoiceVolume, 10), 1e-6f);
            // Deadzone 1..10: the lowest step is an empty meter.
            Assert.AreEqual(0f, HubPanelMath.MeterFraction(HubSettingsMath.Deadzone, 1), 1e-6f);
            Assert.AreEqual(1f, HubPanelMath.MeterFraction(HubSettingsMath.Deadzone, 10), 1e-6f);
            Assert.AreEqual(3f / 9f, HubPanelMath.DefaultMeterFraction(HubSettingsMath.Deadzone), 1e-6f);
            // Turn sensitivity 5..15, default x1.0 is the middle.
            Assert.AreEqual(0.5f, HubPanelMath.DefaultMeterFraction(HubSettingsMath.TurnSensitivity), 1e-6f);
            // Values outside the range are clamped, never a meter wider than the track.
            Assert.AreEqual(1f, HubPanelMath.MeterFraction(HubSettingsMath.MusicVolume, 99), 1e-6f);
            Assert.AreEqual(0f, HubPanelMath.MeterFraction(HubSettingsMath.MusicVolume, -4), 1e-6f);
        }

        [Test]
        public void SettingsWithoutAMeterReportMinusOne()
        {
            Assert.AreEqual(-1f, HubPanelMath.MeterFraction(HubSettingsMath.BallSkin, 3), 1e-6f);
            Assert.AreEqual(-1f, HubPanelMath.MeterFraction(HubSettingsMath.PushCue, 1), 1e-6f);
            Assert.AreEqual(-1f, HubPanelMath.DefaultMeterFraction(HubSettingsMath.Language), 1e-6f);
        }

        [Test]
        public void FlashPlaysOnlyOnARealChange()
        {
            Assert.IsFalse(HubPanelMath.ShouldFlash(true, 0, 5));
            Assert.IsFalse(HubPanelMath.ShouldFlash(false, 5, 5));
            Assert.IsTrue(HubPanelMath.ShouldFlash(false, 5, 7));
        }

        [Test]
        public void ThePageFollowsThePlayersHistoryUntilThePlayerChooses()
        {
            Assert.AreEqual(HubPanelMath.PageHow, HubPanelMath.InitialPage(false));
            Assert.AreEqual(HubPanelMath.PageSettings, HubPanelMath.InitialPage(true));
            // Records arrive late: an untouched panel follows them...
            Assert.AreEqual(HubPanelMath.PageSettings,
                HubPanelMath.PageAfterRecords(false, HubPanelMath.PageHow, true));
            // ...a panel the player already turned stays where the player left it.
            Assert.AreEqual(HubPanelMath.PageHow,
                HubPanelMath.PageAfterRecords(true, HubPanelMath.PageHow, true));
            Assert.AreEqual(HubPanelMath.PageSettings,
                HubPanelMath.PageAfterRecords(true, HubPanelMath.PageSettings, false));
        }

        [Test]
        public void PageAndPlatformIndicesAreClamped()
        {
            Assert.AreEqual(HubPanelMath.PageHow, HubPanelMath.ClampPage(-3));
            Assert.AreEqual(HubPanelMath.PageSettings, HubPanelMath.ClampPage(9));
            Assert.AreEqual(HubPanelMath.PlatformVr, HubPanelMath.InitialPlatform(true));
            Assert.AreEqual(HubPanelMath.PlatformDesktop, HubPanelMath.InitialPlatform(false));
            Assert.AreEqual(HubPanelMath.PlatformVr, HubPanelMath.ClampPlatform(7));
        }

        [Test]
        public void TheSecondResetPressCountsOnlyInsideTheWindow()
        {
            // Not pressed yet (no timestamp): the first press arms, it does not reset.
            Assert.IsFalse(HubPanelMath.ResetArmed(10f, -1f));
            Assert.IsFalse(HubPanelMath.ResetNow(10f, -1f));
            // Pressed at t=10: armed for 3 seconds, the second press inside it resets.
            Assert.IsTrue(HubPanelMath.ResetArmed(12.9f, 10f));
            Assert.IsTrue(HubPanelMath.ResetNow(13f, 10f));
            // Later than that the button went back to normal and a press only arms it again.
            Assert.IsFalse(HubPanelMath.ResetArmed(13.1f, 10f));
            Assert.IsFalse(HubPanelMath.ResetNow(20f, 10f));
        }

        [Test]
        public void ResetRestoresAllButLanguageAndBallSkin()
        {
            int resettable = 0;
            for (int id = 0; id < HubSettingsMath.Count; id++)
                if (HubSettingsMath.IsResettable(id)) resettable++;
            Assert.AreEqual(HubSettingsMath.Count - 2, resettable);
            Assert.IsFalse(HubSettingsMath.IsResettable(HubSettingsMath.Language));
            Assert.IsFalse(HubSettingsMath.IsResettable(HubSettingsMath.BallSkin));
            Assert.IsTrue(HubSettingsMath.IsResettable(HubSettingsMath.CollisionWireframe));
            Assert.IsFalse(HubSettingsMath.IsResettable(-1));
            Assert.IsFalse(HubSettingsMath.IsResettable(HubSettingsMath.Count));
        }
    }
}
