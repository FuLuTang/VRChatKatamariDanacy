using VRCKatamari.Hub;

namespace VRCKatamari.Story.Hub
{
    /// <summary>
    /// The rules of the south-wall "two-page book" panel that need no engine: which page and
    /// which controls picture to show, how a setting is drawn, and the two-click reset.
    /// </summary>
    /// <remarks>
    /// Pure functions, NUnit-tested. <see cref="HubPanelPager"/>, <see cref="HubPanelDisplay"/>
    /// and <see cref="HubSettingsResetButton"/> are thin Udon wrappers around them, and the hub
    /// assembler reads <see cref="Kind"/> to decide which control a setting row gets.
    /// </remarks>
    public static class HubPanelMath
    {
        public const int PageHow = 0;
        public const int PageSettings = 1;
        public const int PageCount = 2;

        public const int PlatformVr = 0;
        public const int PlatformDesktop = 1;

        /// <summary>Seconds the reset button stays in its "press again" state.</summary>
        public const float ResetConfirmSeconds = 3f;

        /// <summary>Press bounce: scale to this factor and back (two legs, 0.15 s in all).</summary>
        public const float BounceScale = 0.96f;
        public const float BounceLegSeconds = 0.075f;
        public const float PageFadeSeconds = 0.2f;
        public const float FlashSeconds = 0.4f;
        public const float FlashAlpha = 0.45f;

        /// <summary>Most options one setting control has (the language and the vibration segments).</summary>
        public const int MaxOptions = 3;

        // How a setting is drawn.
        public const int KindSegment = 0;
        public const int KindSwitch = 1;
        public const int KindStepper = 2;

        /// <summary>Segments: pick one of 2-3 named values. Switches: a whole row that flips. Steppers: arrows around a value.</summary>
        public static int Kind(int id)
        {
            if (id == HubSettingsMath.ControlMode || id == HubSettingsMath.Haptics
                || id == HubSettingsMath.Language) return KindSegment;
            if (id == HubSettingsMath.SwapHands || id == HubSettingsMath.LowEffects
                || id == HubSettingsMath.ReduceAutoRotate || id == HubSettingsMath.PushCue
                || id == HubSettingsMath.CatchName || id == HubSettingsMath.CollisionWireframe)
                return KindSwitch;
            return KindStepper;
        }

        /// <summary>Number of named options of a segment (2 or 3) or a switch (2); 0 for a stepper.</summary>
        public static int OptionCount(int id)
        {
            if (Kind(id) == KindStepper) return 0;
            return HubSettingsMath.Max(id) - HubSettingsMath.Min(id) + 1;
        }

        /// <summary>
        /// True when the option's picture is the one to show: segment option k is selected, a
        /// switch's off picture is option 0 and its on picture option 1. Only for the named kinds.
        /// </summary>
        public static bool OptionShown(int id, int value, int option)
        {
            if (Kind(id) == KindStepper) return false;
            return HubSettingsMath.Clamp(id, value) == option;
        }

        /// <summary>
        /// How full a stepper's meter is, 0..1 from the setting's lowest step to its highest (deadzone 0.05..0.50, volume 0..100 %); -1 when the stepper has no meter (the ball
        /// skin, which is a number picked from a list) or the setting is not a stepper.
        /// </summary>
        public static float MeterFraction(int id, int value)
        {
            if (Kind(id) != KindStepper || id == HubSettingsMath.BallSkin) return -1f;
            int v = HubSettingsMath.Clamp(id, value);
            int min = HubSettingsMath.Min(id);
            int span = HubSettingsMath.Max(id) - min;
            return span <= 0 ? 0f : (v - min) / (float)span;
        }

        /// <summary>Where the default-step marker sits on the meter (the default's own fraction); -1 without a meter.</summary>
        public static float DefaultMeterFraction(int id)
        {
            return MeterFraction(id, HubSettingsMath.Default(id));
        }

        /// <summary>The gold "just changed" highlight plays on a real change, never on the first draw.</summary>
        public static bool ShouldFlash(bool firstDraw, int previous, int current)
        {
            return !firstDraw && previous != current;
        }

        // ---- pages -----------------------------------------------------------------------

        /// <summary>The page the panel opens on: settings once the player has played any level, else how-to-play.</summary>
        public static int InitialPage(bool anyLevelPlayed)
        {
            return anyLevelPlayed ? PageSettings : PageHow;
        }

        /// <summary>
        /// The page after the saved records arrive (they can come after the player already
        /// looked at the panel): a player who already pressed a tab keeps that page; otherwise
        /// the initial page for what the records say.
        /// </summary>
        public static int PageAfterRecords(bool playerChose, int currentPage, bool anyLevelPlayed)
        {
            return playerChose ? currentPage : InitialPage(anyLevelPlayed);
        }

        public static int ClampPage(int page)
        {
            if (page < 0) return PageHow;
            if (page >= PageCount) return PageSettings;
            return page;
        }

        public static int InitialPlatform(bool inVr)
        {
            return inVr ? PlatformVr : PlatformDesktop;
        }

        public static int ClampPlatform(int platform)
        {
            return platform == PlatformDesktop ? PlatformDesktop : PlatformVr;
        }

        // ---- two-click reset -----------------------------------------------------------------

        /// <summary>
        /// True while the reset button asks "press again": it was pressed once at
        /// <paramref name="armedAt"/> (a negative time = not pressed) and
        /// <see cref="ResetConfirmSeconds"/> have not yet passed at <paramref name="now"/>.
        /// </summary>
        public static bool ResetArmed(float now, float armedAt)
        {
            if (armedAt < 0f) return false;
            return now - armedAt <= ResetConfirmSeconds;
        }

        /// <summary>
        /// What a press of the reset button does: true = restore the settings now (the button
        /// was already armed), false = arm it and wait for the second press.
        /// </summary>
        public static bool ResetNow(float now, float armedAt)
        {
            return ResetArmed(now, armedAt);
        }
    }
}
