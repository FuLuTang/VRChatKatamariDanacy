using UdonSharp;
using UnityEngine;
using VRCKatamari.Hub;

namespace VRCKatamari.Story.Hub
{
    /// <summary>
    /// A tab or platform button of the south panel: a uGUI Button whose persistent onClick is
    /// <c>SendCustomEvent("Press")</c> on this behaviour (set by the hub assembler, which also
    /// reads it back). It owns no state; <see cref="HubPanelPager"/> does.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HubPanelPageButton : UdonSharpBehaviour
    {
        public const int KindPage = 0;
        public const int KindPlatform = 1;

        [SerializeField] private HubPanelPager pager;

        [Tooltip("0 = a page tab (value is the page), 1 = a platform button (value is VR or desktop).")]
        [SerializeField] private int kind;

        [SerializeField] private int value;

        [Tooltip("Press feedback (bounce); optional.")]
        [SerializeField] private HubPanelFx fx;

        /// <summary>Button.onClick target: <c>SendCustomEvent("Press")</c>.</summary>
        public void Press()
        {
            if (pager == null)
            {
                Debug.LogWarning("[hub-panel] page button has no pager wired");
                return;
            }
            if (fx != null) fx.Bounce(transform);
            if (kind == KindPlatform) pager.ShowPlatform(value);
            else pager.ShowPage(value);
        }
    }
}
