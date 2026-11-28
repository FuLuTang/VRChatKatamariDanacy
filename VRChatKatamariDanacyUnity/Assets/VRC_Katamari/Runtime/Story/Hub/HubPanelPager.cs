using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRCKatamari.Hub;

namespace VRCKatamari.Story.Hub
{
    /// <summary>
    /// Which page of the south panel is showing (how to play / settings) and which controls
    /// picture (VR / desktop). The rules are <see cref="HubPanelMath"/>'s.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The panel opens on the settings page once any level has been played
    /// (<see cref="HubRecordBook.GetPlays"/> &gt; 0), otherwise on how to play; the controls
    /// picture starts as the player's device (<c>IsUserInVR</c>). A tab or platform button the
    /// player presses sticks for the rest of the visit: the page is never changed for the
    /// player afterwards, also not when the saved records arrive late
    /// (<see cref="OnRecordsChanged"/>, forwarded by <see cref="HubPanelDisplay"/>).
    /// </para>
    /// <para>
    /// Pages are sub-objects with a CanvasGroup that are switched with SetActive, never the
    /// canvas's VRC_UiShape, so a page that is not shown cannot catch pointer rays.
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HubPanelPager : UdonSharpBehaviour
    {
        [Tooltip("Record book; its plays decide the opening page. Null = always how to play.")]
        [SerializeField] private HubRecordBook records;

        [Tooltip("Page motion; optional.")]
        [SerializeField] private HubPanelFx fx;

        [Tooltip("The two pages' groups, HubPanelMath page order (how to play, settings).")]
        [SerializeField] private CanvasGroup[] pageGroups;

        [Tooltip("The tabs' selected look, one per page; shown while that page is open.")]
        [SerializeField] private GameObject[] tabSelected;

        [Tooltip("The two controls pictures (VR, desktop) on the how-to-play page.")]
        [SerializeField] private GameObject[] platformGroups;

        [Tooltip("The platform buttons' selected look, VR then desktop.")]
        [SerializeField] private GameObject[] platformSelected;

        private int page;
        private int platform;
        private bool playerChose;
        private bool started;

        private void Start()
        {
            VRCPlayerApi local = Networking.LocalPlayer;
            platform = HubPanelMath.InitialPlatform(local != null && local.IsUserInVR());
            page = HubPanelMath.InitialPage(AnyLevelPlayed());
            started = true;
            Apply(false);
        }

        /// <summary>Page tab pressed: show that page and keep it from now on.</summary>
        public void ShowPage(int target)
        {
            playerChose = true;
            SetPage(HubPanelMath.ClampPage(target));
        }

        /// <summary>Platform button pressed: show that controls picture.</summary>
        public void ShowPlatform(int target)
        {
            platform = HubPanelMath.ClampPlatform(target);
            Apply(false);
        }

        /// <summary>The saved records changed or arrived: an untouched panel may open on the settings page.</summary>
        public void OnRecordsChanged()
        {
            if (!started) return;
            SetPage(HubPanelMath.PageAfterRecords(playerChose, page, AnyLevelPlayed()));
        }

        public int GetPage() { return page; }

        public int GetPlatform() { return platform; }

        private bool AnyLevelPlayed()
        {
            if (records == null) return false;
            int n = records.GetLevelCount();
            for (int i = 0; i < n; i++)
            {
                if (records.GetPlays(i) > 0) return true;
            }
            return false;
        }

        private void SetPage(int target)
        {
            if (target == page) return;
            page = target;
            Apply(true);
        }

        private void Apply(bool animate)
        {
            if (pageGroups != null)
            {
                for (int i = 0; i < pageGroups.Length; i++)
                {
                    if (pageGroups[i] == null) continue;
                    bool on = i == page;
                    if (pageGroups[i].gameObject.activeSelf != on) pageGroups[i].gameObject.SetActive(on);
                    if (on && animate && fx != null) fx.FadeIn(pageGroups[i]);
                }
            }
            SetOnly(tabSelected, page);
            SetOnly(platformGroups, platform);
            SetOnly(platformSelected, platform);
        }

        private static void SetOnly(GameObject[] objects, int index)
        {
            if (objects == null) return;
            for (int i = 0; i < objects.Length; i++)
            {
                if (objects[i] == null) continue;
                bool on = i == index;
                if (objects[i].activeSelf != on) objects[i].SetActive(on);
            }
        }
    }
}
