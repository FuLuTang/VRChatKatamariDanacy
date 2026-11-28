using UdonSharp;
using UnityEngine;
using VRCKatamari.Story.Hub;

namespace VRCKatamari.Hub
{
    /// <summary>
    /// One control of one setting on the hub panel: a click steps that setting by <c>delta</c>
    /// in <see cref="HubSettingsHost"/> (an arrow, or a switch row that flips on each click), or
    /// sets it straight to <c>setValue</c> (a segment of a choice such as the language).
    /// </summary>
    /// <remarks>
    /// Same pattern as <see cref="HubStartButton"/>: the arrow is a uGUI <c>Button</c> whose
    /// persistent <c>onClick</c> calls <c>UdonBehaviour.SendCustomEvent("Press")</c> on this
    /// behaviour (set by the hub assembler, which also reads it back). It owns no state.
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HubSettingButton : UdonSharpBehaviour
    {
        [SerializeField] private HubSettingsHost settings;

        [Tooltip("HubSettingsMath id of the row this arrow belongs to.")]
        [SerializeField] private int settingId;

        [Tooltip("+1 for the right arrow, -1 for the left arrow.")]
        [SerializeField] private int delta = 1;

        [Tooltip("0 or more: the click sets the setting to this step (segment buttons). -1: it steps by delta.")]
        [SerializeField] private int setValue = -1;

        [Tooltip("Press feedback (bounce); optional.")]
        [SerializeField] private HubPanelFx fx;

        /// <summary>Button.onClick target: <c>SendCustomEvent("Press")</c>.</summary>
        public void Press()
        {
            if (settings == null)
            {
                Debug.LogWarning("[hub-settings] setting button has no settings host wired");
                return;
            }
            if (fx != null) fx.Bounce(transform);
            if (setValue >= 0) settings.SetSetting(settingId, setValue);
            else settings.StepSetting(settingId, delta);
        }
    }
}
