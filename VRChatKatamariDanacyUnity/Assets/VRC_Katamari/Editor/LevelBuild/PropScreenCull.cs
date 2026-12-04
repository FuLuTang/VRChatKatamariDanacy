using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace VRCKatamari.Editor.LevelBuild
{
    /// <summary>
    /// Gives each scene prop a one-level <c>LODGroup</c> so Unity stops drawing it when it covers
    /// too little of the screen (<see cref="PropScreenCullMath"/>). Nothing runs at play time: the
    /// engine does the culling, so there is no Udon cost, and nothing in the absorb path reads a
    /// renderer (the pickup host works from the baked size columns and transforms), so a culled
    /// prop is still absorbed, blocks and supports exactly as before.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Which props. Under the managed props folder, every object that carries a Renderer and is
    /// not inside another such object (the rule <c>PickupFieldSync</c> and the importer's walk
    /// use). Only enabled mesh and skinned renderers join the group: the static model of an
    /// animated prop is switched off and its <c>Skin</c> child is the one drawn. A prop whose
    /// largest edge exceeds <see cref="PropScreenCullMath.MaxCullableSizeM"/> gets none, and a
    /// group left over from a time it was smaller is removed. A group with more than one level
    /// was authored by hand and is left alone.
    /// </para>
    /// <para>
    /// Not static batched: static batching is applied to fixed structure geometry only
    /// (<c>OccluderRule</c>), never to props, which move and vanish; and the group does not touch
    /// materials, so GPU instancing (<c>MaterialInstancing</c>) is unaffected, it just has fewer
    /// renderers to draw. Re-running is idempotent: a group that already matches is not written.
    /// </para>
    /// </remarks>
    public static class PropScreenCull
    {
        public const string UndoLabel = "Prop screen culling";

        public sealed class Result
        {
            public int Added;
            public int Updated;
            public int Removed;
            public int Unchanged;
            public int SkippedLarge;
            public int SkippedHandMade;
            public int SkippedNoRenderer;

            /// <summary>Scene changes made; 0 on a second run.</summary>
            public int Writes { get { return Added + Updated + Removed; } }

            public string Summary()
            {
                return "[lod] +" + Added + " ~" + Updated + " -" + Removed + " unchanged=" + Unchanged
                    + " skipped large=" + SkippedLarge + " handmade=" + SkippedHandMade
                    + " norenderer=" + SkippedNoRenderer;
            }
        }

        public static Result Apply(Transform propsRoot)
        {
            var result = new Result();
            if (propsRoot == null) return result;
            Walk(propsRoot, result);
            return result;
        }

        private static void Walk(Transform parent, Result result)
        {
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child.GetComponent<Renderer>() != null) ApplyToProp(child, result);
                else Walk(child, result);
            }
        }

        private static void ApplyToProp(Transform prop, Result result)
        {
            LODGroup existing = prop.GetComponent<LODGroup>();
            if (existing != null && !PropScreenCullMath.IsOwnGroup(existing.lodCount))
            {
                result.SkippedHandMade++;
                return;
            }

            var drawn = new List<Renderer>();
            Renderer[] all = prop.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Renderer renderer = all[i];
                if (!renderer.enabled) continue;
                if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                drawn.Add(renderer);
            }
            if (drawn.Count == 0)
            {
                result.SkippedNoRenderer++;
                return;
            }

            Bounds bounds = drawn[0].bounds;
            for (int i = 1; i < drawn.Count; i++) bounds.Encapsulate(drawn[i].bounds);
            Vector3 size = bounds.size;
            float largestEdge = Mathf.Max(size.x, Mathf.Max(size.y, size.z));

            float height;
            if (!PropScreenCullMath.TryCullHeight(largestEdge, out height))
            {
                result.SkippedLarge++;
                if (existing != null)
                {
                    Undo.DestroyObjectImmediate(existing);
                    result.Removed++;
                }
                return;
            }

            if (existing != null)
            {
                LOD[] current = existing.GetLODs();
                float currentHeight = current.Length == 1 ? current[0].screenRelativeTransitionHeight : -1f;
                bool same = current.Length == 1 && SameRenderers(current[0].renderers, drawn);
                if (PropScreenCullMath.IsUpToDate(current.Length, currentHeight, height, same)
                    && existing.fadeMode == LODFadeMode.None)
                {
                    result.Unchanged++;
                    return;
                }
                Undo.RecordObject(existing, UndoLabel);
                Write(existing, drawn, height);
                result.Updated++;
                return;
            }

            LODGroup group = Undo.AddComponent<LODGroup>(prop.gameObject);
            Write(group, drawn, height);
            result.Added++;
        }

        private static void Write(LODGroup group, List<Renderer> drawn, float height)
        {
            // One level, nothing after it: below `height` the whole prop is culled.
            var level = new LOD(height, drawn.ToArray());
            group.SetLODs(new[] { level });
            group.fadeMode = LODFadeMode.None;
            group.animateCrossFading = false;
            group.RecalculateBounds();
            EditorUtility.SetDirty(group);
        }

        private static bool SameRenderers(Renderer[] held, List<Renderer> wanted)
        {
            if (held == null || held.Length != wanted.Count) return false;
            for (int i = 0; i < held.Length; i++)
            {
                if (!wanted.Contains(held[i])) return false;
            }
            return true;
        }
    }
}
