using UdonSharp;
using UnityEngine;
using VRCKatamari.Story.Hub;

namespace VRCKatamari.Hub
{
    /// <summary>
    /// "Reset settings": the first press turns the button into "press again to reset"
    /// (the gold look in <c>armedView</c>), a second press within
    /// <see cref="HubPanelMath.ResetConfirmSeconds"/> restores every setting but the language
    /// and the ball skin (<see cref="HubSettingsHost.ResetAll"/>); after the window the button
    /// goes back to normal.
    /// </summary>
    /// <remarks>
    /// A uGUI Button whose persistent onClick is <c>SendCustomEvent("Press")</c> on this
    /// behaviour (set and read back by the hub assembler). The timing rule is
    /// <see cref="HubPanelMath.ResetNow"/>; only the armed timestamp lives here.
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HubSettingsResetButton : UdonSharpBehaviour
    {
        [SerializeField] private HubSettingsHost settings;

        [Tooltip("Child shown while the button waits for the second press (gold look, 'press again').")]
        [SerializeField] private GameObject armedView;

        [Tooltip("Press feedback (bounce); optional.")]
        [SerializeField] private HubPanelFx fx;

        private float armedAt = -1f;

        /// <summary>Button.onClick target: <c>SendCustomEvent("Press")</c>.</summary>
        public void Press()
        {
            if (settings == null)
            {
                Debug.LogWarning("[hub-settings] reset button has no settings host wired");
                return;
            }
            if (fx != null) fx.Bounce(transform);
            if (HubPanelMath.ResetNow(Time.time, armedAt))
            {
                armedAt = -1f;
                ShowArmed(false);
                settings.ResetAll();
                return;
            }
            armedAt = Time.time;
            ShowArmed(true);
            SendCustomEventDelayedSeconds(nameof(Disarm), HubPanelMath.ResetConfirmSeconds + 0.05f);
        }

        /// <summary>Delayed event: the window passed, back to the normal button.</summary>
        public void Disarm()
        {
            if (HubPanelMath.ResetArmed(Time.time, armedAt)) return;
            armedAt = -1f;
            ShowArmed(false);
        }

        private void ShowArmed(bool on)
        {
            if (armedView != null && armedView.activeSelf != on) armedView.SetActive(on);
        }
    }
}
