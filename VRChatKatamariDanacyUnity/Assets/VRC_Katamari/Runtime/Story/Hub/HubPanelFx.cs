using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRCKatamari.Hub;

namespace VRCKatamari.Story.Hub
{
    /// <summary>
    /// The south panel's three short motions, all through VRCTween: a button bounce (scale to
    /// 0.96 and back, 0.15 s), a page fade-in (0.2 s) and the gold "just changed" highlight
    /// fading out (0.4 s). With the "reduced effects" setting on, every call returns at once and
    /// the target keeps its final look.
    /// </summary>
    /// <remarks>
    /// One place for the VRCTween calls so the panel's other behaviours stay plain, and so the
    /// panel still works (without motion) if this one component is removed from the wiring:
    /// every caller null-checks its <c>fx</c> reference. Local only, nothing synced.
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HubPanelFx : UdonSharpBehaviour
    {
        [Tooltip("Settings store; its reduced-effects flag turns every motion off. Null = motion always on.")]
        [SerializeField] private HubSettingsHost settings;

        private bool MotionOn()
        {
            return settings == null || !settings.IsLowEffects();
        }

        /// <summary>Press feedback for a button: 0.96 and back.</summary>
        public void Bounce(Transform target)
        {
            if (target == null || !MotionOn()) return;
            GameObject go = target.gameObject;
            go.KillAllTweens();
            target.localScale = Vector3.one;
            go.TweenScale(Vector3.one * HubPanelMath.BounceScale, HubPanelMath.BounceLegSeconds,
                VRCTweenEase.OutQuad).SetLoops(2, VRCTweenLoopType.Yoyo);
        }

        /// <summary>A page that just became active fades from 0 to 1.</summary>
        public void FadeIn(CanvasGroup group)
        {
            if (group == null) return;
            group.gameObject.KillAllTweens();
            if (!MotionOn())
            {
                group.alpha = 1f;
                return;
            }
            group.alpha = 0f;
            group.TweenFade(1f, HubPanelMath.PageFadeSeconds, VRCTweenEase.OutQuad);
        }

        /// <summary>The gold block behind a value that just changed: starts visible, fades out.</summary>
        public void Flash(Image highlight)
        {
            if (highlight == null || !MotionOn()) return;
            highlight.gameObject.KillAllTweens();
            Color c = highlight.color;
            c.a = HubPanelMath.FlashAlpha;
            highlight.color = c;
            highlight.TweenFade(0f, HubPanelMath.FlashSeconds, VRCTweenEase.OutQuad);
        }
    }
}
